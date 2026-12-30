import { Component, EventEmitter, HostListener, Input, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, Settings2 } from 'lucide-angular';
import { AnalyticsApiService, AnalyticsGroup, AnalyticsViewDto, apiMessage, viewFilters } from './analytics-api.service';

/**
 * The saved views of one analytics page (GET / POST / PUT / DELETE api/{group}/views):
 * the built-in view first, then the signed-in user's own views.
 */
export class SavedViews {
  views: AnalyticsViewDto[] = [];
  /** viewId of the view picked in the View dropdown ('' = none) */
  current = '';
  private busy = false;

  constructor(
    private readonly api: AnalyticsApiService,
    readonly group: AnalyticsGroup,
    private readonly notify: (message: string) => void
  ) {}

  /** The user's own views (the built-in one cannot be renamed or deleted). */
  get own(): AnalyticsViewDto[] {
    return this.views.filter((v) => !v.isBuiltIn);
  }

  get names(): string[] {
    return this.views.map((v) => v.viewName);
  }

  load(): void {
    this.api.views(this.group).subscribe({
      next: (list) => (this.views = list ?? []),
      error: (err) => console.warn(`[${this.group}] views failed`, err)
    });
  }

  /** A view just saved (POST response): listed and shown as the current one. */
  add(view: AnalyticsViewDto): void {
    this.views = [...this.views.filter((v) => v.viewId !== view.viewId), view];
    this.current = view.viewId;
  }

  /** POST api/{group}/views; `done` gets the stored view. */
  create(name: string, filters: Record<string, string | null | undefined>, done: (view: AnalyticsViewDto) => void): void {
    if (this.busy) return;
    this.busy = true;
    this.api.createView(this.group, name, filters).subscribe({
      next: (view) => {
        this.busy = false;
        this.add(view);
        done(view);
      },
      error: (err) => {
        this.busy = false;
        this.notify(apiMessage(err, 'Could not save the view.'));
      }
    });
  }

  rename(view: AnalyticsViewDto, name: string, done: (error: string | null) => void): void {
    this.api.updateView(this.group, view, name).subscribe({
      next: (saved) => {
        this.views = this.views.map((v) => (v.viewId === view.viewId ? saved : v));
        this.notify(`View renamed to “${saved.viewName}”.`);
        done(null);
      },
      error: (err) => done(apiMessage(err, 'Could not rename the view.'))
    });
  }

  remove(view: AnalyticsViewDto, done: (error: string | null) => void): void {
    this.api.deleteView(this.group, view.viewId).subscribe({
      next: () => {
        this.views = this.views.filter((v) => v.viewId !== view.viewId);
        if (this.current === view.viewId) this.current = '';
        this.notify(`View “${view.viewName}” deleted.`);
        done(null);
      },
      error: (err) => done(apiMessage(err, 'Could not delete the view.'))
    });
  }
}

/**
 * Sets a page's filter fields from a saved view: `period` plus each filter the view stores.
 * `aliases` maps an API filter name to the page field when they differ (e.g. inspectionType → type).
 */
export function applyViewFilters(host: object, filters: Record<string, string>, aliases: Record<string, string> = {}): void {
  const target = host as Record<string, unknown>;
  for (const [key, value] of Object.entries(filters)) {
    const field = aliases[key] ?? key;
    if (field in target && typeof target[field] === 'string') target[field] = value;
  }
}

/** View dropdown of the filter bar, plus a dialog to rename or delete the user's own views. */
@Component({
  selector: 'ra-saved-views',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['./analytics-page.css'],
  styles: [
    `
      :host { display: contents; }
      .ra-views__manage { align-self: stretch; padding: 0 12px; }
      .ra-views__list { list-style: none; margin: 12px 0 0; padding: 0; display: grid; gap: 8px; }
      .ra-views__list li { display: flex; align-items: center; gap: 8px; padding: 8px 10px; border: 1px solid var(--ra-border); border-radius: 10px; }
      .ra-views__list li > span { flex: 1; font-weight: 600; overflow-wrap: anywhere; }
      .ra-views__list input { flex: 1; min-width: 0; padding: 6px 8px; border: 1px solid var(--ra-border); border-radius: 8px; font: inherit; }
      .ra-views__danger { color: #b91c1c; }
      .ra-views__error { display: block; margin-top: 10px; color: #b91c1c; }
    `
  ],
  template: `
    <label class="filter">
      <span>View</span>
      <select [ngModel]="store.current" (ngModelChange)="pick($event)">
        <option value="">Select Current View</option>
        @for (v of store.views; track v.viewId) { <option [value]="v.viewId">{{ v.viewName }}</option> }
      </select>
    </label>
    @if (store.own.length) {
      <button type="button" class="btn ra-views__manage" (click)="open()" title="Rename or delete saved views" aria-label="Manage saved views">
        <lucide-icon [img]="icon" [size]="16" />
      </button>
    }
    @if (managing) {
      <div class="overlay" (click)="close()">
        <div class="dialog" role="dialog" aria-modal="true" aria-label="Saved views" (click)="$event.stopPropagation()">
          <h2>Saved views</h2>
          <p>Rename or delete the views you saved on this page.</p>
          <ul class="ra-views__list">
            @for (v of store.own; track v.viewId) {
              <li>
                @if (editing === v.viewId) {
                  <input [(ngModel)]="name" maxlength="100" aria-label="View name" (keydown.enter)="saveName(v)" />
                  <button type="button" class="btn btn--sm btn--primary" [disabled]="working" (click)="saveName(v)">Save</button>
                  <button type="button" class="btn btn--sm" (click)="reset()">Cancel</button>
                } @else if (deleting === v.viewId) {
                  <span>Delete “{{ v.viewName }}”?</span>
                  <button type="button" class="btn btn--sm ra-views__danger" [disabled]="working" (click)="confirmDelete(v)">Delete</button>
                  <button type="button" class="btn btn--sm" (click)="reset()">Cancel</button>
                } @else {
                  <span>{{ v.viewName }}</span>
                  <button type="button" class="btn btn--sm" (click)="startRename(v)">Rename</button>
                  <button type="button" class="btn btn--sm ra-views__danger" (click)="startDelete(v)">Delete</button>
                }
              </li>
            }
          </ul>
          @if (error) { <small class="ra-views__error" role="alert">{{ error }}</small> }
          <div class="dialog__actions">
            <button type="button" class="btn" (click)="close()">Close</button>
          </div>
        </div>
      </div>
    }
  `
})
export class RaSavedViews {
  @Input({ required: true }) store!: SavedViews;
  /** The picked view's filters as page values: `period` plus each filter field ('' = not set). */
  @Output() readonly apply = new EventEmitter<Record<string, string>>();

  readonly icon = Settings2;
  managing = false;
  editing: string | null = null;
  deleting: string | null = null;
  name = '';
  error: string | null = null;
  working = false;

  pick(viewId: string): void {
    this.store.current = viewId;
    const view = this.store.views.find((v) => v.viewId === viewId);
    if (view) this.apply.emit(viewFilters(view));
  }

  open(): void {
    this.reset();
    this.managing = true;
  }

  close(): void {
    this.managing = false;
    this.reset();
  }

  reset(): void {
    this.editing = null;
    this.deleting = null;
    this.error = null;
  }

  startRename(view: AnalyticsViewDto): void {
    this.reset();
    this.editing = view.viewId;
    this.name = view.viewName;
  }

  startDelete(view: AnalyticsViewDto): void {
    this.reset();
    this.deleting = view.viewId;
  }

  saveName(view: AnalyticsViewDto): void {
    const name = this.name.trim();
    if (!name) {
      this.error = 'Enter a view name.';
      return;
    }
    if (name === view.viewName) {
      this.reset();
      return;
    }
    if (this.store.views.some((v) => v.viewId !== view.viewId && v.viewName.toLowerCase() === name.toLowerCase())) {
      this.error = 'You already have a view with this name.';
      return;
    }
    this.run((done) => this.store.rename(view, name, done));
  }

  confirmDelete(view: AnalyticsViewDto): void {
    this.run((done) => this.store.remove(view, done));
  }

  private run(call: (done: (error: string | null) => void) => void): void {
    if (this.working) return;
    this.working = true;
    call((error) => {
      this.working = false;
      if (error) this.error = error;
      else {
        this.reset();
        if (!this.store.own.length) this.managing = false;
      }
    });
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.managing) this.close();
  }
}
