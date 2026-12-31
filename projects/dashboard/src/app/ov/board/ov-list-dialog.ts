import { Component, HostListener, effect, inject, signal } from '@angular/core';
import { ChevronLeft, ChevronRight, LucideAngularModule, X } from 'lucide-angular';
import { Subscription } from 'rxjs';
import { TableWidget } from './board.model';
import { OvApi, OvLists, OvListSpec, apiError } from './ov-api';
import { OvWidget } from './ov-widget';

const PAGE_SIZE = 20;

/** "View All" of an overview board: one page of a /api/dashboards/{group}/{list} at a time. */
@Component({
  selector: 'ov-list-dialog',
  standalone: true,
  imports: [LucideAngularModule, OvWidget],
  template: `
    @if (lists.current(); as spec) {
      <div class="backdrop" (click)="lists.close()">
        <section class="dialog" role="dialog" aria-modal="true" [attr.aria-label]="spec.title" (click)="$event.stopPropagation()">
          <header>
            <h2>{{ spec.title }}</h2>
            <button type="button" class="x" aria-label="Close" (click)="lists.close()"><lucide-icon [img]="X" [size]="18" /></button>
          </header>
          <div class="body">
            @if (error()) {
              <p class="note">{{ error() }}</p>
            } @else if (table(); as t) {
              @if (t.rows.length) { <ov-widget [w]="t" /> }
              @else if (!loading()) { <p class="note">Nothing to show for these filters.</p> }
            }
            @if (loading()) { <p class="note">Loading…</p> }
          </div>
          <footer>
            <span>{{ total() ? from() + '–' + to() + ' of ' + total() : '' }}</span>
            <button type="button" aria-label="Previous page" [disabled]="page() <= 1 || loading()" (click)="go(page() - 1)"><lucide-icon [img]="ChevronLeft" [size]="16" /></button>
            <button type="button" aria-label="Next page" [disabled]="to() >= total() || loading()" (click)="go(page() + 1)"><lucide-icon [img]="ChevronRight" [size]="16" /></button>
          </footer>
        </section>
      </div>
    }
  `,
  styles: [`
    .backdrop { position: fixed; inset: 0; z-index: 3000; display: flex; align-items: center; justify-content: center; padding: 24px; background: rgba(28, 20, 66, 0.35); }
    .dialog { display: flex; flex-direction: column; width: min(1000px, 100%); max-height: 86vh; border-radius: 12px; background: #fff; box-shadow: 0 16px 48px rgba(28, 20, 66, 0.25); font-family: var(--piq-font, 'Red Hat Display', sans-serif); color: #1c1442; }
    header { display: flex; align-items: center; gap: 12px; padding: 14px 18px; border-bottom: 1px solid #ece8f6; }
    h2 { flex: 1 1 auto; margin: 0; font-size: 17px; font-weight: 800; color: #4318ff; }
    .x { display: inline-flex; padding: 4px; border: 0; background: none; color: #374151; cursor: pointer; }
    .body { flex: 1 1 auto; min-height: 120px; overflow: auto; padding: 12px 18px; }
    .note { margin: 24px 0; text-align: center; color: #64748b; font-size: 14px; }
    footer { display: flex; align-items: center; justify-content: flex-end; gap: 8px; padding: 10px 18px; border-top: 1px solid #ece8f6; font-size: 13px; color: #374151; }
    footer button { display: inline-flex; padding: 6px; border: 1px solid #d6d3e0; border-radius: 8px; background: #fff; color: #4318ff; cursor: pointer; }
    footer button:disabled { opacity: 0.4; cursor: default; }
    :host-context([data-theme='dark']) .dialog { background: #1a1a26; color: #e5e7eb; }
    :host-context([data-theme='dark']) header, :host-context([data-theme='dark']) footer { border-color: #2c2c3c; }
    :host-context([data-theme='dark']) footer button { background: #1a1a26; border-color: #3a3a4c; }
  `],
})
export class OvListDialog {
  protected readonly lists = inject(OvLists);
  private readonly api = inject(OvApi);
  protected readonly X = X;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;

  protected readonly table = signal<TableWidget | null>(null);
  protected readonly page = signal(1);
  protected readonly total = signal(0);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  private sub: Subscription | null = null;

  constructor() {
    effect(() => {
      const spec = this.lists.current();
      this.sub?.unsubscribe();
      this.table.set(null);
      this.total.set(0);
      this.error.set(null);
      if (spec) this.load(spec, 1);
    });
  }

  protected from(): number {
    return (this.page() - 1) * PAGE_SIZE + 1;
  }

  protected to(): number {
    return Math.min(this.total(), this.page() * PAGE_SIZE);
  }

  protected go(page: number): void {
    const spec = this.lists.current();
    if (spec) this.load(spec, page);
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    if (this.lists.current()) this.lists.close();
  }

  private load(spec: OvListSpec, page: number): void {
    this.sub?.unsubscribe();
    this.loading.set(true);
    this.error.set(null);
    this.sub = this.api.list<unknown>(spec.group, spec.path, { ...spec.query, page, pageSize: PAGE_SIZE }).subscribe({
      next: (res) => {
        this.loading.set(false);
        this.page.set(res?.page ?? page);
        this.total.set(res?.total ?? 0);
        this.table.set({ kind: 'table', columns: spec.columns, rows: (res?.items ?? []).map((it) => spec.row(it)) });
      },
      error: (err) => {
        this.loading.set(false);
        this.error.set(apiError(err, `Could not load ${spec.title.toLowerCase()}.`));
      },
    });
  }
}
