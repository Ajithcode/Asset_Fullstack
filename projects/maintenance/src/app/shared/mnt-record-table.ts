import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, LucideIconData, Pencil, Plus, Search, Trash2, X } from 'lucide-angular';
import { MkCard, Toast } from '../kit';
import { apiErrorMessage, ResourceStore } from './maintenance-api';
import { MaintenanceAudit } from './maintenance.models';
import { MntRecordsApi } from './mnt-records-api';

/** One editable field of a Maintenance record (besides the asset id / name every record has). */
export interface RecordField {
  key: string;
  label: string;
  kind: 'text' | 'number' | 'date' | 'datetime' | 'select';
  options?: string[];
  required?: boolean;
  /** Shown in the table (default true) */
  column?: boolean;
  /** Number shown as money (INR) */
  money?: boolean;
  /** Value worked out from the other fields when they change (e.g. a total); the field stays editable */
  derive?: (row: Record<string, unknown>) => unknown;
  hint?: string;
}

type Row = MaintenanceAudit & Record<string, unknown> & { assetId?: string; assetName?: string };

const pad = (n: number) => String(n).padStart(2, '0');
/** "YYYY-MM-DDTHH:mm" in local time for a datetime-local input */
function toLocalInput(value: unknown): string {
  if (!value) return '';
  const d = new Date(String(value));
  return isNaN(d.getTime()) ? '' : `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/**
 * List + add / edit / delete of one Maintenance service resource (GET list, GET /{id} before editing,
 * GET /asset/{assetId} for the asset filter, POST, PUT /{id}, DELETE /{id}). Used by the pages in api mode.
 */
@Component({
  selector: 'mnt-record-table',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCard],
  styleUrls: ['./mnt-base.css', '../kit/kit.css'],
  styles: [
    `.rt-tools { display: flex; gap: 8px; align-items: center; margin-bottom: 10px; flex-wrap: wrap; }
     .rt-tools .control { width: 220px; height: 34px; }
     .rt-empty { padding: 18px; text-align: center; }
     .rt-actions { white-space: nowrap; text-align: right; }`
  ],
  template: `
    <mk-card [title]="title()" [icon]="icon()" [note]="'(' + rows().length + ')'">
      <div card-actions class="inline">
        <button type="button" class="btn btn-primary btn-sm" (click)="openNew()"><lucide-icon [img]="I.Plus" [size]="15" />{{ addLabel() }}</button>
      </div>
      <div class="rt-tools">
        <input class="control" placeholder="Filter by Asset ID (server)" [(ngModel)]="assetFilter" (keyup.enter)="applyAsset()" aria-label="Asset ID filter" />
        <button type="button" class="btn btn-outline btn-sm" (click)="applyAsset()"><lucide-icon [img]="I.Search" [size]="14" />Find</button>
        @if (assetRows() !== null) { <button type="button" class="btn btn-ghost btn-sm" (click)="clearAsset()">Show all</button> }
        @if (store().loading()) { <span class="muted">Loading…</span> }
      </div>
      <div class="table-scroll">
        <table class="tbl tbl-compact">
          <thead>
            <tr>
              <th>Asset ID</th><th>Asset Name</th>
              @for (f of columns(); track f.key) { <th [class.num]="f.kind === 'number'">{{ f.label }}</th> }
              <th>Status</th><th></th>
            </tr>
          </thead>
          <tbody>
            @for (r of rows(); track r.id) {
              <tr>
                <td class="nowrap">{{ r.assetId }}</td>
                <td class="nowrap">{{ r.assetName }}</td>
                @for (f of columns(); track f.key) { <td [class.num]="f.kind === 'number'" class="nowrap">{{ show(r, f) }}</td> }
                <td class="nowrap">{{ r.status || '–' }}</td>
                <td class="rt-actions">
                  <button type="button" class="icon-btn" (click)="openEdit(r)" [attr.aria-label]="'Edit ' + r.assetId"><lucide-icon [img]="I.Pencil" [size]="15" /></button>
                  <button type="button" class="icon-btn" (click)="remove(r)" [attr.aria-label]="'Delete ' + r.assetId"><lucide-icon [img]="I.Trash2" [size]="15" /></button>
                </td>
              </tr>
            } @empty {
              <tr><td class="rt-empty muted" [attr.colspan]="columns().length + 4">{{ store().error() || 'No records yet.' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    </mk-card>

    @if (draft(); as d) {
      <div class="backdrop" (click)="draft.set(null)"></div>
      <aside class="drawer drawer--sm" role="dialog" [attr.aria-label]="title()">
        <div class="drawer-head">
          <h2 class="grow">{{ d['id'] ? 'Edit' : 'Add' }} – {{ title() }}</h2>
          <button type="button" class="icon-btn" (click)="draft.set(null)" aria-label="Close"><lucide-icon [img]="I.X" [size]="18" /></button>
        </div>
        <div class="drawer-body">
          <div class="form-grid">
            <label class="field">
              <span class="field-label">Asset ID <span class="req">*</span></span>
              <input class="control" [ngModel]="d['assetId']" (ngModelChange)="set('assetId', $event)" placeholder="e.g. AST-0001" />
            </label>
            <label class="field">
              <span class="field-label">Asset Name</span>
              <input class="control" [ngModel]="d['assetName']" (ngModelChange)="set('assetName', $event)" />
            </label>
            @for (f of fields(); track f.key) {
              <label class="field">
                <span class="field-label">{{ f.label }} @if (f.required) { <span class="req">*</span> }</span>
                @switch (f.kind) {
                  @case ('select') {
                    <select class="control" [ngModel]="d[f.key] ?? ''" (ngModelChange)="set(f.key, $event)">
                      <option value="">Select</option>
                      @for (o of f.options ?? []; track o) { <option [value]="o">{{ o }}</option> }
                    </select>
                  }
                  @case ('number') { <input class="control" type="number" step="any" [ngModel]="d[f.key]" (ngModelChange)="set(f.key, $event)" /> }
                  @case ('date') { <input class="control" type="date" [ngModel]="d[f.key]" (ngModelChange)="set(f.key, $event)" /> }
                  @case ('datetime') { <input class="control" type="datetime-local" [ngModel]="d[f.key]" (ngModelChange)="set(f.key, $event)" /> }
                  @default { <input class="control" [ngModel]="d[f.key]" (ngModelChange)="set(f.key, $event)" /> }
                }
                @if (f.hint) { <span class="field-hint">{{ f.hint }}</span> }
              </label>
            }
            <label class="field">
              <span class="field-label">Status</span>
              <input class="control" [ngModel]="d['status']" (ngModelChange)="set('status', $event)" placeholder="e.g. Active" />
            </label>
          </div>
          @if (error()) { <span class="field-error">{{ error() }}</span> }
        </div>
        <div class="drawer-foot">
          <button type="button" class="btn btn-outline" (click)="draft.set(null)">Cancel</button>
          <button type="button" class="btn btn-primary" [disabled]="saving()" (click)="save()">Save</button>
        </div>
      </aside>
    }
  `
})
export class MntRecordTable {
  private readonly api = inject(MntRecordsApi);
  private readonly toast = inject(Toast);

  readonly title = input.required<string>();
  readonly icon = input<LucideIconData | null>(null);
  readonly addLabel = input('Add Record');
  readonly store = input.required<ResourceStore<any>>();
  readonly fields = input.required<RecordField[]>();
  /** Values a new record starts with */
  readonly defaults = input<Record<string, unknown>>({});
  /** Shows only this asset's records (GET /asset/{assetId}) when set */
  readonly assetId = input('');

  protected readonly I = { Plus, Pencil, Trash2, X, Search };
  protected readonly columns = computed(() => this.fields().filter((f) => f.column !== false));
  protected assetFilter = '';
  /** Rows of GET /asset/{assetId}, or null for the full list */
  protected readonly assetRows = signal<Row[] | null>(null);
  protected readonly rows = computed<Row[]>(() => this.assetRows() ?? (this.store().items() as Row[]));
  protected readonly draft = signal<Record<string, unknown> | null>(null);
  protected readonly saving = signal(false);
  protected readonly error = signal('');

  constructor() {
    effect(() => {
      const id = this.assetId();
      untracked(() => {
        if (id) {
          this.assetFilter = id;
          this.applyAsset();
        } else this.store().load();
      });
    });
  }

  show(r: Row, f: RecordField): string {
    const v = r[f.key];
    if (v === null || v === undefined || v === '') return '–';
    if (f.kind === 'number') return Number(v).toLocaleString('en-IN', { maximumFractionDigits: 2, ...(f.money ? { style: 'currency', currency: 'INR' } : {}) });
    if (f.kind === 'date') return new Date(String(v)).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
    if (f.kind === 'datetime') return new Date(String(v)).toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
    return String(v);
  }

  applyAsset(): void {
    const id = this.assetFilter.trim();
    if (!id) return this.clearAsset();
    this.api.byAsset<Row>(this.store().resource, id).subscribe({
      next: (rows) => this.assetRows.set(rows.filter((r) => !r.isDeleted)),
      error: (e) => this.toast.show(apiErrorMessage(e))
    });
  }

  clearAsset(): void {
    this.assetFilter = '';
    this.assetRows.set(null);
  }

  openNew(): void {
    this.error.set('');
    const blank: Record<string, unknown> = { assetId: '', assetName: '', status: 'Active' };
    for (const f of this.fields()) blank[f.key] = f.kind === 'number' ? 0 : '';
    this.draft.set({ ...blank, ...this.defaults() });
  }

  /** Reads the stored copy (GET /{id}) before editing */
  openEdit(r: Row): void {
    this.error.set('');
    this.api.get<Row>(this.store().resource, r.id).subscribe({
      next: (fresh) => this.draft.set(this.toDraft(fresh)),
      error: (e) => this.toast.show(apiErrorMessage(e))
    });
  }

  private toDraft(r: Row): Record<string, unknown> {
    const d: Record<string, unknown> = { ...r };
    for (const f of this.fields()) {
      if (f.kind === 'date') d[f.key] = r[f.key] ? String(r[f.key]).slice(0, 10) : '';
      if (f.kind === 'datetime') d[f.key] = toLocalInput(r[f.key]);
    }
    return d;
  }

  set(key: string, value: unknown): void {
    const d = { ...(this.draft() ?? {}), [key]: value };
    for (const f of this.fields()) if (f.derive && f.key !== key) d[f.key] = f.derive(d);
    this.draft.set(d);
  }

  save(): void {
    const d = this.draft();
    if (!d || this.saving()) return;
    const missing = [{ key: 'assetId', label: 'Asset ID' }, ...this.fields().filter((f) => f.required)].find((f) => {
      const v = d[f.key];
      return v === null || v === undefined || String(v).trim() === '';
    });
    if (missing) {
      this.error.set(`${missing.label} is required.`);
      return;
    }
    const body: Record<string, unknown> = { ...d, assetId: String(d['assetId']).trim(), assetName: String(d['assetName'] ?? '').trim() || null };
    for (const f of this.fields()) {
      const v = d[f.key];
      if (f.kind === 'number') body[f.key] = Number(v) || 0;
      else if (f.kind === 'date' || f.kind === 'datetime') body[f.key] = v ? new Date(f.kind === 'date' ? `${v}T00:00` : String(v)).toISOString() : null;
      else body[f.key] = v === '' ? null : v;
    }
    this.saving.set(true);
    this.store().save(body).subscribe({
      next: () => {
        this.saving.set(false);
        this.draft.set(null);
        if (this.assetRows() !== null) this.applyAsset();
        this.toast.show(`${this.title()}: record for ${body['assetId']} saved`);
      },
      error: (e) => {
        this.saving.set(false);
        this.error.set(apiErrorMessage(e));
      }
    });
  }

  remove(r: Row): void {
    if (!confirm(`Delete the record for ${r.assetId}?`)) return;
    this.store().remove(r.id).subscribe({
      next: () => {
        this.assetRows.update((rows) => rows?.filter((x) => x.id !== r.id) ?? null);
        this.toast.show(`Record for ${r.assetId} deleted`);
      },
      error: (e) => this.toast.show(apiErrorMessage(e))
    });
  }
}
