/**
 * Shared building blocks for the stock document screens (Stock Receipt, Stock Issue, Stock Transfer):
 * warehouse/store/bin locations, workflow steps, and small components (qty stepper, lookup field,
 * Add Items drawer, barcode scan bar, attachments card).
 */
import { Component, ElementRef, HostListener, computed, inject, input, model, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ChevronDown, ChevronUp, CloudUpload, Download, FileText, LucideAngularModule, Paperclip, Plus, ScanBarcode, Search, X } from 'lucide-angular';
import { CatalogItem, ITEM_CATALOG, TimelineStep, Toast, inr, dateLabel, itemIcon, num } from '../../../kit';
import { BINS, STORES, WAREHOUSES } from '../../warehouse-store-bin/warehouse-store-bin.data';

// ===== Locations =====

export interface StoreLoc { name: string; bins: string[] }
export interface WarehouseLoc { name: string; stores: StoreLoc[] }

/** Warehouses, stores and bins of the shared sample register (see Warehouse / Store / Bin). */
export const LOCATIONS: WarehouseLoc[] = WAREHOUSES.map((w) => ({
  name: `${w.code} – ${w.name}`,
  stores: STORES.filter((st) => st.warehouse === w.code).map((st) => ({
    name: `${st.code} – ${st.name}`,
    bins: BINS.filter((b) => b.store === st.code).map((b) => `${b.code} – ${b.name}`),
  })),
}));

export const WAREHOUSE_NAMES = LOCATIONS.map((w) => w.name);

export function storesOf(warehouse: string): string[] {
  return LOCATIONS.find((w) => w.name === warehouse)?.stores.map((s) => s.name) ?? [];
}

export function binsOf(warehouse: string, store: string): string[] {
  return LOCATIONS.find((w) => w.name === warehouse)?.stores.find((s) => s.name === store)?.bins ?? [];
}

/** Stable pseudo quantity for a key (stock levels not in the seed data) */
export function hashQty(key: string, min: number, max: number): number {
  let h = 0;
  for (const ch of key) h = (h * 31 + ch.charCodeAt(0)) % 100003;
  return min + (h % (max - min + 1));
}

// ===== Dates, files, workflow =====

/** "2026-11-27" for a date (local time) */
export function isoDate(d = new Date()): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

/** "2026-11-27" → "27 Nov 2026" */
export function isoLabel(iso: string): string {
  return iso ? dateLabel(new Date(`${iso}T00:00:00`)) : '–';
}

export function fileSize(kb: number): string {
  return kb >= 1024 ? `${(kb / 1024).toFixed(1)} MB` : `${kb} KB`;
}

export interface WorkflowStage { label: string; role: string }

/** Timeline steps: stages before `reached` are done, `reached` is current, later ones to do */
export function workflowSteps(stages: WorkflowStage[], reached: number): TimelineStep[] {
  return stages.map((s, i) => ({ label: s.label, time: `(${s.role})`, state: i < reached ? 'done' : i === reached ? 'current' : 'todo' }));
}

export const money = (v: number) => num(v, 2);
export { inr };

// ===== Qty stepper =====

@Component({
  selector: 'sd-qty',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styles: [`
    :host { display: inline-block; }
    .qty { display: inline-flex; align-items: stretch; height: 36px; border: 1px solid #d6d3e0; border-radius: 8px; background: #fff; overflow: hidden; }
    .qty.invalid { border-color: #dc2626; background: #fff5f5; }
    .qty.warn { border-color: #d97706; }
    input { width: 54px; border: 0; background: transparent; font: inherit; font-size: 13.5px; font-weight: 600; text-align: center; -moz-appearance: textfield; }
    input::-webkit-outer-spin-button, input::-webkit-inner-spin-button { -webkit-appearance: none; margin: 0; }
    input:focus { outline: none; }
    .btns { display: flex; flex-direction: column; border-left: 1px solid #ece9f5; }
    button { flex: 1; display: inline-flex; align-items: center; justify-content: center; width: 22px; padding: 0; border: 0; background: none; color: #1c1442; cursor: pointer; }
    button:hover:not(:disabled) { background: #f1edff; color: #4318ff; }
    button:disabled, input:disabled { opacity: 0.5; cursor: not-allowed; }
  `],
  template: `
    <div class="qty" [class.invalid]="invalid()" [class.warn]="warn() && !invalid()">
      <input type="number" [min]="min()" [ngModel]="value()" (ngModelChange)="set($event)" [disabled]="disabled()" [attr.aria-label]="label()" />
      <span class="btns">
        <button type="button" (click)="set(value() + 1)" [disabled]="disabled()" aria-label="Increase"><lucide-icon [img]="ChevronUp" [size]="13" /></button>
        <button type="button" (click)="set(value() - 1)" [disabled]="disabled() || value() <= min()" aria-label="Decrease"><lucide-icon [img]="ChevronDown" [size]="13" /></button>
      </span>
    </div>
  `
})
export class QtyStepper {
  readonly value = model(0);
  readonly min = input(0);
  readonly invalid = input(false);
  readonly warn = input(false);
  readonly disabled = input(false);
  readonly label = input('Quantity');
  protected readonly ChevronUp = ChevronUp;
  protected readonly ChevronDown = ChevronDown;

  set(v: number | string | null): void {
    this.value.set(Math.max(this.min(), Math.floor(Number(v) || 0)));
  }
}

// ===== Lookup field (input + search button + results menu) =====

export interface LookupOption { value: string; label: string }

@Component({
  selector: 'sd-lookup',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css'],
  styles: [`
    :host { display: block; position: relative; }
    .lk { display: flex; }
    .lk .control { border-top-right-radius: 0; border-bottom-right-radius: 0; }
    .lk-btn { display: inline-flex; align-items: center; justify-content: center; width: 44px; flex: 0 0 auto; border: 1px solid var(--mp-control); border-left: 0; border-radius: 0 8px 8px 0; background: #fff; color: var(--mp-accent); cursor: pointer; }
    .lk-btn:disabled { opacity: 0.55; cursor: not-allowed; }
    .menu { left: 0; right: 0; top: 44px; max-height: 260px; overflow-y: auto; }
    .menu button.on { background: var(--mp-accent-soft); }
    .menu strong { display: block; font-size: 13px; }
  `],
  template: `
    <div class="lk">
      <input class="control" [class.invalid]="invalid()" [ngModel]="value()" (ngModelChange)="value.set($event); open.set(true)" (keydown.enter)="enter()"
        (keydown.escape)="open.set(false)" [placeholder]="placeholder()" [disabled]="disabled()" [attr.aria-label]="label()" />
      <button type="button" class="lk-btn" (click)="open.set(!open())" [disabled]="disabled()" [attr.aria-label]="'Search ' + label()"><lucide-icon [img]="Search" [size]="18" /></button>
    </div>
    @if (open() && !disabled()) {
      <div class="menu" role="listbox">
        @for (o of matches(); track o.value) {
          <button type="button" [class.on]="o.value === value()" (click)="choose(o)"><strong>{{ o.value }}</strong><span class="cell-sub">{{ o.label }}</span></button>
        } @empty { <div class="empty">No matches for "{{ value() }}"</div> }
      </div>
    }
  `
})
export class Lookup {
  readonly value = model('');
  readonly options = input<LookupOption[]>([]);
  readonly placeholder = input('');
  readonly label = input('');
  readonly invalid = input(false);
  readonly disabled = input(false);
  readonly picked = output<LookupOption>();
  protected readonly open = signal(false);
  protected readonly Search = Search;
  private readonly host = inject(ElementRef<HTMLElement>);

  // An exact value lists every option so the user can switch; otherwise filter by the typed text
  protected readonly matches = computed(() => {
    const q = this.value().trim().toLowerCase();
    const all = this.options();
    if (!q || all.some((o) => o.value.toLowerCase() === q)) return all;
    return all.filter((o) => `${o.value} ${o.label}`.toLowerCase().includes(q));
  });

  @HostListener('document:click', ['$event'])
  protected outside(e: MouseEvent): void {
    if (!this.host.nativeElement.contains(e.target as Node)) this.open.set(false);
  }

  protected enter(): void {
    const q = this.value().trim().toLowerCase();
    const exact = this.options().find((o) => o.value.toLowerCase() === q);
    if (exact) this.choose(exact);
    else this.open.set(true);
  }

  protected choose(o: LookupOption): void {
    this.value.set(o.value);
    this.open.set(false);
    this.picked.emit(o);
  }
}

// ===== Add Items drawer =====

@Component({
  selector: 'sd-item-picker',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css'],
  styles: [`.item-cell { display: flex; align-items: center; gap: 10px; } tr.off td { opacity: 0.55; }`],
  template: `
    <div class="backdrop" (click)="closed.emit()"></div>
    <aside class="drawer" role="dialog" aria-label="Add items">
      <div class="drawer-head">
        <h2 class="grow">Add Items</h2>
        <button type="button" class="icon-btn" (click)="closed.emit()" aria-label="Close"><lucide-icon [img]="X" [size]="20" /></button>
      </div>
      <div class="drawer-body">
        <div class="search">
          <lucide-icon [img]="Search" [size]="16" />
          <input [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Search item code, name or category" aria-label="Search items" />
        </div>
        <div class="table-scroll">
          <table class="tbl">
            <thead><tr><th></th><th>Item</th><th>Category</th><th>UoM</th><th class="num">Unit Cost (INR)</th></tr></thead>
            <tbody>
              @for (i of rows(); track i.code) {
                <tr class="clickable" [class.selected]="chosen().has(i.code)" [class.off]="exclude().includes(i.code)" (click)="toggle(i.code)">
                  <td><input type="checkbox" [checked]="chosen().has(i.code)" [disabled]="exclude().includes(i.code)" (click)="$event.stopPropagation(); toggle(i.code)" [attr.aria-label]="'Select ' + i.name" /></td>
                  <td>
                    <div class="item-cell">
                      <span class="thumb thumb--sm"><lucide-icon [img]="icon(i.code)" [size]="18" /></span>
                      <div><strong>{{ i.code }}</strong> · {{ i.name }}<span class="cell-sub">{{ i.spec }}</span></div>
                    </div>
                  </td>
                  <td>{{ i.category }}</td>
                  <td>{{ i.uom }}</td>
                  <td class="num">@if (exclude().includes(i.code)) { <span class="pill">Added</span> } @else { {{ cost(i.unitCost) }} }</td>
                </tr>
              } @empty { <tr><td colspan="5" class="empty">No items match "{{ q() }}"</td></tr> }
            </tbody>
          </table>
        </div>
      </div>
      <div class="drawer-foot">
        <span class="muted grow" style="align-self:center">{{ chosen().size }} selected</span>
        <button type="button" class="btn btn-outline" (click)="closed.emit()">Cancel</button>
        <button type="button" class="btn btn-primary" [disabled]="!chosen().size" (click)="add()"><lucide-icon [img]="Plus" [size]="16" />Add Selected</button>
      </div>
    </aside>
  `
})
export class ItemPicker {
  /** Codes already on the document (shown as Added, not selectable) */
  readonly exclude = input<string[]>([]);
  readonly picked = output<CatalogItem[]>();
  readonly closed = output<void>();
  protected readonly q = signal('');
  protected readonly chosen = signal(new Set<string>());
  protected readonly rows = computed(() => {
    const q = this.q().trim().toLowerCase();
    return ITEM_CATALOG.filter((i) => !q || `${i.code} ${i.name} ${i.category} ${i.spec}`.toLowerCase().includes(q));
  });
  protected readonly X = X;
  protected readonly Search = Search;
  protected readonly Plus = Plus;
  protected readonly icon = itemIcon;
  protected readonly cost = money;

  protected toggle(code: string): void {
    if (this.exclude().includes(code)) return;
    const next = new Set(this.chosen());
    if (next.has(code)) next.delete(code);
    else next.add(code);
    this.chosen.set(next);
  }

  protected add(): void {
    this.picked.emit(ITEM_CATALOG.filter((i) => this.chosen().has(i.code)));
  }
}

// ===== Scan barcode bar =====

@Component({
  selector: 'sd-scan',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css'],
  styles: [`
    .scan { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; padding: 10px 12px; margin-bottom: 10px; border: 1px dashed var(--mp-accent-border); border-radius: 10px; background: var(--mp-accent-soft); }
    .scan lucide-icon { color: var(--mp-accent); }
    .scan .control { flex: 1 1 220px; width: auto; height: 36px; }
  `],
  template: `
    <div class="scan">
      <lucide-icon [img]="ScanBarcode" [size]="22" />
      <input class="control" [class.invalid]="!!error()" [ngModel]="text()" (ngModelChange)="text.set($event); error.set('')" (keydown.enter)="scan()"
        placeholder="Scan or type an item code, e.g. SP-000188" aria-label="Item code" autofocus />
      <button type="button" class="btn btn-primary btn-sm" (click)="scan()">Add</button>
      <button type="button" class="icon-btn" (click)="closed.emit()" aria-label="Close scanner"><lucide-icon [img]="X" [size]="18" /></button>
      @if (error()) { <span class="field-error" style="flex-basis:100%">{{ error() }}</span> }
    </div>
  `
})
export class ScanBar {
  readonly scanned = output<CatalogItem>();
  readonly closed = output<void>();
  protected readonly text = signal('');
  protected readonly error = signal('');
  protected readonly ScanBarcode = ScanBarcode;
  protected readonly X = X;

  protected scan(): void {
    const code = this.text().trim().toLowerCase();
    if (!code) return this.error.set('Enter an item code.');
    const item = ITEM_CATALOG.find((i) => i.code.toLowerCase() === code);
    if (!item) return this.error.set(`No item found with code "${this.text().trim()}".`);
    this.scanned.emit(item);
    this.text.set('');
  }
}

// ===== Attachments card =====

export interface DocFile { name: string; sizeKb: number; file?: File; /** Stored with the document (api mode) */ id?: string; url?: string }

@Component({
  selector: 'sd-attachments',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css'],
  styles: [`
    :host { display: block; }
    .files { display: flex; flex-direction: column; gap: 4px; margin: 0; padding: 0; list-style: none; }
    .files li { display: flex; align-items: center; gap: 10px; padding: 6px 2px; font-size: 13px; }
    .files .name { flex: 1; min-width: 0; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .file-icon { color: #dc2626; flex: 0 0 auto; }
    .drop { display: flex; flex-direction: column; align-items: center; gap: 4px; width: 100%; padding: 16px 10px; margin-bottom: 6px; border: 2px dashed var(--mp-control); border-radius: 10px; background: #fff; font: inherit; font-size: 12.5px; color: var(--mp-ink); cursor: pointer; text-align: center; }
    .drop lucide-icon { color: var(--mp-accent); }
    .drop.over { border-color: var(--mp-accent); background: var(--mp-accent-soft); }
    .drop:disabled { opacity: 0.55; cursor: not-allowed; }
  `],
  template: `
    <section class="card">
      <div class="card-head">
        <h2 class="card-title"><lucide-icon [img]="Paperclip" [size]="20" />Attachments ({{ files().length }})</h2>
        <button type="button" class="btn btn-accent-outline btn-sm" (click)="picker.click()" [disabled]="disabled()"><lucide-icon [img]="Plus" [size]="15" />Add</button>
      </div>
      <input #picker type="file" multiple hidden (change)="add(picker.files); picker.value = ''" />
      @if (dropZone()) {
        <button type="button" class="drop" [class.over]="over()" [disabled]="disabled()" (click)="picker.click()"
          (dragover)="$event.preventDefault(); over.set(true)" (dragleave)="over.set(false)" (drop)="drop($event)">
          <lucide-icon [img]="CloudUpload" [size]="26" />Drag and drop files here<br />or click to upload
        </button>
      }
      <ul class="files">
        @for (f of files(); track f.name) {
          <li>
            <lucide-icon class="file-icon" [img]="FileText" [size]="20" />
            <span class="name" [title]="f.name">{{ f.name }}</span>
            <span class="muted">{{ size(f.sizeKb) }}</span>
            <button type="button" class="icon-btn c-accent" (click)="download(f)" [attr.aria-label]="'Download ' + f.name"><lucide-icon [img]="Download" [size]="17" /></button>
            @if (!disabled()) { <button type="button" class="icon-btn" (click)="remove(f)" [attr.aria-label]="'Remove ' + f.name"><lucide-icon [img]="X" [size]="16" /></button> }
          </li>
        } @empty { @if (!dropZone()) { <li class="muted">No attachments yet.</li> } }
      </ul>
    </section>
  `
})
export class Attachments {
  readonly files = model<DocFile[]>([]);
  readonly dropZone = input(false);
  readonly disabled = input(false);
  protected readonly over = signal(false);
  private readonly toast = inject(Toast);
  protected readonly size = fileSize;
  protected readonly Paperclip = Paperclip;
  protected readonly Plus = Plus;
  protected readonly CloudUpload = CloudUpload;
  protected readonly FileText = FileText;
  protected readonly Download = Download;
  protected readonly X = X;

  protected add(list: FileList | null): void {
    if (!list?.length) return;
    const names = new Set(this.files().map((f) => f.name));
    const added = Array.from(list).filter((f) => !names.has(f.name)).map((f) => ({ name: f.name, sizeKb: Math.max(1, Math.round(f.size / 1024)), file: f }));
    this.files.update((fs) => [...fs, ...added]);
    this.toast.show(`${added.length} file${added.length === 1 ? '' : 's'} attached`);
  }

  protected drop(e: DragEvent): void {
    e.preventDefault();
    this.over.set(false);
    if (!this.disabled()) this.add(e.dataTransfer?.files ?? null);
  }

  protected download(f: DocFile): void {
    if (!f.file && f.url) return void window.open(f.url, '_blank', 'noopener');
    if (!f.file) return this.toast.show(`Downloading ${f.name}…`);
    const url = URL.createObjectURL(f.file);
    const a = document.createElement('a');
    a.href = url;
    a.download = f.name;
    a.click();
    URL.revokeObjectURL(url);
  }

  protected remove(f: DocFile): void {
    this.files.update((fs) => fs.filter((x) => x !== f));
    this.toast.show(`${f.name} removed`);
  }
}
