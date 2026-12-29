import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { isMockMode } from 'shared-ui';
import { apiErrorMessage } from '../../../shared/maintenance-api';
import { SparePartApi, catalogFromApi, catalogToApi } from './spare-parts-tools.api';
import {
  Barcode, CalendarDays, ChartColumn, ChevronDown, CircleAlert, CircleCheck, ClipboardCheck, Cog, Ellipsis, FileText, Flame, Hammer, History, Info,
  Layers, Link, LucideAngularModule, MapPin, MessageSquare, Minus, Package, Plus, Printer, RotateCcw, Save, ScanBarcode, Search, Share2,
  ShoppingCart, SlidersHorizontal, Timer, Trash2, TriangleAlert, Undo2, UserRound, Wallet, Wrench, X, Zap, ArrowRightLeft, Calculator
} from 'lucide-angular';
import { ChartSlice, DonutChart, MkCrumbs, MkToast, RA_COLORS, Toast, Tone, inr, dateTimeLabel, downloadCsv, num, sumBy, toneOf } from '../../../kit';
import {
  CATALOG, CATEGORIES, CatalogItem, DocItem, HistoryEntry, ItemCategory, PartItem, Reservation, ReturnStatus, SEED_DOCS, SEED_HISTORY, SEED_ITEMS,
  STATUSES, StockStatus, WAREHOUSES, WAREHOUSE_STOCK, WO
} from './spare-parts-tools.data';

type Tab = 'Details' | 'Parts' | 'Documents' | 'Cost' | 'History';

interface ItemForm {
  code: string;
  description: string;
  category: ItemCategory | '';
  qtyPlanned: number;
  unitCost: number;
  warehouse: string;
}

const EMPTY_FORM: ItemForm = { code: '', description: '', category: '', qtyPlanned: 1, unitCost: 0, warehouse: '' };
const CSV_HEADERS = ['Item Number', 'Description', 'Category', 'Stock Availability', 'Qty Planned', 'Qty Issued', 'Unit Cost (INR)', 'Warehouse', 'Reservation Status', 'Return Status', 'Total Cost (INR)'];

/** Splits one CSV line, honouring double-quoted cells */
function csvCells(line: string): string[] {
  const cells: string[] = [];
  let cur = '';
  let quoted = false;
  for (let i = 0; i < line.length; i++) {
    const ch = line[i]!;
    if (quoted) {
      if (ch === '"' && line[i + 1] === '"') { cur += '"'; i++; } else if (ch === '"') quoted = false; else cur += ch;
    } else if (ch === '"') quoted = true;
    else if (ch === ',') { cells.push(cur); cur = ''; } else cur += ch;
  }
  cells.push(cur);
  return cells.map((c) => c.trim());
}

@Component({
  selector: 'mnt-spare-parts-tools',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkCrumbs, MkToast, DonutChart],
  templateUrl: './spare-parts-tools.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './spare-parts-tools.css']
})
export class SparePartsToolsPage {
  private readonly toast = inject(Toast);
  private readonly parts = inject(SparePartApi);
  /**
   * api mode: the catalog (Add Item, scan, stock and unit cost) is the Maintenance service's spare parts (/api/spare-parts);
   * adding or editing an item also saves it to that catalog. The work order's own lines are not stored by the API.
   */
  protected readonly apiMode = !isMockMode();
  readonly saving = signal(false);

  readonly wo = WO;
  readonly crumbs = [
    { label: 'Maintenance', link: '/maintenance' },
    { label: 'Work Order', link: '/maintenance/work-order' },
    { label: WO.no }
  ];
  readonly categories = CATEGORIES;
  readonly warehouses = WAREHOUSES;
  readonly statuses = STATUSES;
  readonly stockStatuses: StockStatus[] = ['In Stock', 'Low Stock', 'Out of Stock'];
  readonly reservations: Reservation[] = ['Reserved', 'Not Reserved'];
  readonly returnStatuses: ReturnStatus[] = ['N/A', 'Pending', 'Returned'];
  readonly catalog = signal<CatalogItem[]>(CATALOG);

  constructor() {
    if (!this.apiMode) return;
    this.parts.store.load();
    effect(() => this.catalog.set(this.parts.store.items().map(catalogFromApi)));
    effect(() => {
      const err = this.parts.store.error();
      if (err) this.toast.show(`Could not load spare parts: ${err}`);
    });
  }

  private catalogItem(code: string): CatalogItem | undefined {
    const c = code.trim().toLowerCase();
    return this.catalog().find((x) => x.code.toLowerCase() === c);
  }

  /** Catalog entry being edited in the drawer (api mode), for Delete from catalog */
  readonly drawerCatalog = computed(() => (this.apiMode ? this.catalogItem(this.form().code) : undefined));

  /** DELETE /api/spare-parts/{id}: removes the part from the catalog (work order lines stay). */
  deleteFromCatalog(c: CatalogItem): void {
    if (!c.apiId || !confirm(`Delete ${c.code} from the spare parts catalog?`)) return;
    this.parts.store.remove(c.apiId).subscribe({
      next: () => { this.drawer.set(false); this.log(`${c.code} deleted from the catalog.`); this.toast.show(`${c.code} deleted from the catalog`); },
      error: (e) => this.toast.show(`Could not delete ${c.code}: ${apiErrorMessage(e)}`)
    });
  }

  // ===== State =====
  readonly tab = signal<Tab>('Parts');
  readonly status = signal(WO.status);
  readonly items = signal<PartItem[]>(SEED_ITEMS.map((i) => ({ ...i })));
  readonly selected = signal<Set<string>>(new Set());
  readonly reorders = signal<Set<string>>(new Set());
  readonly history = signal<HistoryEntry[]>([...SEED_HISTORY]);
  readonly docs = signal<DocItem[]>([...SEED_DOCS]);
  readonly comment = signal('');

  // Filters
  readonly q = signal('');
  readonly fCategory = signal('All');
  readonly fWarehouse = signal('All');
  readonly fStock = signal('All');
  readonly fReservation = signal('All');
  readonly fReturn = signal('All');
  readonly cols = signal({ warehouse: true, reservation: true, returnStatus: true });

  // Menus / panels
  readonly menu = signal<string | null>(null);
  readonly headMenu = signal(false);
  readonly addMenu = signal(false);
  readonly colMenu = signal(false);
  readonly scanOpen = signal(false);
  readonly scanCode = signal('');
  readonly scanError = signal('');
  readonly availOpen = signal(false);

  // Add / edit drawer
  readonly drawer = signal(false);
  readonly editing = signal<string | null>(null);
  readonly form = signal<ItemForm>({ ...EMPTY_FORM });
  readonly formTried = signal(false);

  // ===== Derived =====
  readonly filtered = computed(() => {
    const q = this.q().trim().toLowerCase();
    return this.items().filter((r) =>
      (!q || `${r.code} ${r.description} ${r.category}`.toLowerCase().includes(q)) &&
      (this.fCategory() === 'All' || r.category === this.fCategory()) &&
      (this.fWarehouse() === 'All' || r.warehouse === this.fWarehouse()) &&
      (this.fStock() === 'All' || this.stockOf(r) === this.fStock()) &&
      (this.fReservation() === 'All' || r.reservation === this.fReservation()) &&
      (this.fReturn() === 'All' || r.returnStatus === this.fReturn()));
  });
  readonly filtersOn = computed(() => !!this.q() || [this.fCategory(), this.fWarehouse(), this.fStock(), this.fReservation(), this.fReturn()].some((f) => f !== 'All'));
  readonly counts = computed(() => {
    const rows = this.filtered();
    return {
      out: rows.filter((r) => this.stockOf(r) === 'Out of Stock').length,
      low: rows.filter((r) => this.stockOf(r) === 'Low Stock').length,
      ok: rows.filter((r) => this.stockOf(r) === 'In Stock').length,
      planned: sumBy(rows, (r) => r.qtyPlanned),
      issued: sumBy(rows, (r) => r.qtyIssued),
      cost: sumBy(rows, (r) => r.qtyPlanned * r.unitCost)
    };
  });
  readonly alerts = computed(() => this.items().filter((r) => this.stockOf(r) !== 'In Stock'));
  readonly allChecked = computed(() => this.filtered().length > 0 && this.filtered().every((r) => this.selected().has(r.code)));
  readonly selectedRows = computed(() => this.items().filter((r) => this.selected().has(r.code)));
  readonly colCount = computed(() => 9 + Number(this.cols().warehouse) + Number(this.cols().reservation) + Number(this.cols().returnStatus));

  readonly readiness = computed(() => {
    const rows = this.items();
    const reserved = rows.filter((r) => r.reservation === 'Reserved').length;
    const issued = rows.filter((r) => r.qtyIssued >= r.qtyPlanned).length;
    return { reserved, issued, pct: rows.length ? Math.round((issued / rows.length) * 100) : 0 };
  });

  // Cost & Consumption
  readonly partsCost = computed(() => sumBy(this.items().filter((r) => r.category === 'Spare Part'), (r) => r.qtyPlanned * r.unitCost));
  readonly toolsCost = computed(() => sumBy(this.items().filter((r) => r.category === 'Tool'), (r) => r.qtyPlanned * r.unitCost));
  readonly laborCost = WO.laborHours * WO.laborRate;
  readonly woCost = computed(() => this.partsCost() + this.toolsCost() + this.laborCost + WO.otherCost);
  readonly costSlices = computed<ChartSlice[]>(() => [
    { name: 'Spare Parts', value: this.partsCost(), color: RA_COLORS.purple },
    { name: 'Tools', value: this.toolsCost(), color: RA_COLORS.blue },
    { name: 'Labor', value: this.laborCost, color: RA_COLORS.green },
    { name: 'Other', value: WO.otherCost, color: RA_COLORS.orange }
  ]);

  readonly inr = inr;
  readonly num = num;
  readonly fmtAed = (v: number) => inr(v);

  stockOf(r: { stock: number; min: number }): StockStatus {
    return r.stock <= 0 ? 'Out of Stock' : r.stock < r.min ? 'Low Stock' : 'In Stock';
  }
  tone(s: string): Tone { return s === 'Not Reserved' ? 'amber' : toneOf(s); }
  stockElsewhere(code: string): { wh: string; qty: number }[] {
    return Object.entries(WAREHOUSE_STOCK[code] ?? {}).map(([wh, qty]) => ({ wh, qty }));
  }

  // ===== Row editing =====
  private patch(code: string, patch: Partial<PartItem>): void {
    this.items.update((rows) => rows.map((r) => (r.code === code ? { ...r, ...patch } : r)));
  }
  setQty(r: PartItem, value: number | string): void {
    this.patch(r.code, { qtyPlanned: Math.max(1, Math.round(Number(value) || 1)) });
  }
  stepQty(r: PartItem, d: 1 | -1): void {
    this.setQty(r, r.qtyPlanned + d);
  }
  setWarehouse(r: PartItem, wh: string): void {
    const stock = WAREHOUSE_STOCK[r.code]?.[wh];
    // Moving to another warehouse drops the reservation held in the old one
    this.patch(r.code, { warehouse: wh, stock: stock ?? r.stock, reservation: 'Not Reserved' });
    this.log(`${r.code} warehouse changed to ${wh}; reservation released.`);
  }
  toggle(code: string): void {
    this.selected.update((s) => {
      const n = new Set(s);
      if (n.has(code)) n.delete(code); else n.add(code);
      return n;
    });
  }
  toggleAll(): void {
    const all = this.allChecked();
    this.selected.set(all ? new Set() : new Set(this.filtered().map((r) => r.code)));
  }
  remove(r: PartItem): void {
    this.items.update((rows) => rows.filter((x) => x.code !== r.code));
    this.selected.update((s) => { const n = new Set(s); n.delete(r.code); return n; });
    this.menu.set(null);
    this.log(`${r.code} removed from the work order.`);
    this.toast.show(`${r.code} removed`);
  }
  release(r: PartItem): void {
    this.patch(r.code, { reservation: 'Not Reserved' });
    this.menu.set(null);
    this.log(`Reservation of ${r.code} released.`);
    this.toast.show(`Reservation of ${r.code} released`);
  }
  clearFilters(): void {
    this.q.set('');
    this.fCategory.set('All');
    this.fWarehouse.set('All');
    this.fStock.set('All');
    this.fReservation.set('All');
    this.fReturn.set('All');
  }
  toggleCol(key: 'warehouse' | 'reservation' | 'returnStatus'): void {
    this.cols.update((c) => ({ ...c, [key]: !c[key] }));
  }

  // ===== Bulk actions on selected rows =====
  private withSelection(): PartItem[] | null {
    const rows = this.selectedRows();
    if (!rows.length) { this.toast.show('Select one or more items first'); return null; }
    return rows;
  }
  reserve(): void {
    const rows = this.withSelection();
    if (!rows) return;
    const ok = rows.filter((r) => r.reservation !== 'Reserved' && r.stock >= r.qtyPlanned);
    const short = rows.filter((r) => r.reservation !== 'Reserved' && r.stock < r.qtyPlanned);
    ok.forEach((r) => this.patch(r.code, { reservation: 'Reserved' }));
    if (ok.length) this.log(`Reserved ${ok.length} item(s): ${ok.map((r) => r.code).join(', ')}.`);
    this.toast.show(`${ok.length} item(s) reserved${short.length ? `, ${short.length} short of stock` : ''}${rows.length - ok.length - short.length ? ', others already reserved' : ''}`);
    this.selected.set(new Set());
  }
  issue(): void {
    const rows = this.withSelection();
    if (!rows) return;
    const ok = rows.filter((r) => r.reservation === 'Reserved' && r.qtyIssued < r.qtyPlanned);
    ok.forEach((r) => this.patch(r.code, { qtyIssued: r.qtyPlanned, returnStatus: r.category === 'Tool' ? 'Pending' : r.returnStatus }));
    if (ok.length) this.log(`Issued ${ok.length} item(s): ${ok.map((r) => r.code).join(', ')}.`);
    const skipped = rows.length - ok.length;
    this.toast.show(`${ok.length} item(s) issued${skipped ? ` – ${skipped} skipped (not reserved or already issued)` : ''}`);
    this.selected.set(new Set());
  }
  returnItems(): void {
    const rows = this.withSelection();
    if (!rows) return;
    const ok = rows.filter((r) => r.qtyIssued > 0 && r.returnStatus !== 'Returned');
    // Tools come back after use; unused spare parts go back to stock
    ok.forEach((r) => this.patch(r.code, r.category === 'Tool'
      ? { returnStatus: 'Returned' }
      : { returnStatus: 'Returned', stock: r.stock + r.qtyIssued, qtyIssued: 0 }));
    if (ok.length) this.log(`Returned ${ok.length} item(s): ${ok.map((r) => r.code).join(', ')}.`);
    this.toast.show(ok.length ? `${ok.length} item(s) returned` : 'Nothing to return in the selection');
    this.selected.set(new Set());
  }

  // ===== Add / edit drawer =====
  openAdd(fromCatalog?: CatalogItem): void {
    this.addMenu.set(false);
    this.editing.set(null);
    this.form.set(fromCatalog
      ? { code: fromCatalog.code, description: fromCatalog.description, category: fromCatalog.category, qtyPlanned: 1, unitCost: fromCatalog.unitCost, warehouse: fromCatalog.warehouse }
      : { ...EMPTY_FORM });
    this.formTried.set(false);
    this.drawer.set(true);
  }
  openEdit(r: PartItem): void {
    this.menu.set(null);
    this.editing.set(r.code);
    this.form.set({ code: r.code, description: r.description, category: r.category, qtyPlanned: r.qtyPlanned, unitCost: r.unitCost, warehouse: r.warehouse });
    this.formTried.set(false);
    this.drawer.set(true);
  }
  patchForm(p: Partial<ItemForm>): void {
    this.form.update((f) => ({ ...f, ...p }));
  }
  pickCatalog(code: string): void {
    const c = this.catalogItem(code);
    if (c) this.patchForm({ code: c.code, description: c.description, category: c.category, unitCost: c.unitCost, warehouse: c.warehouse });
  }
  readonly formErrors = computed(() => {
    const f = this.form();
    const e: Record<string, string> = {};
    if (!f.code.trim()) e['code'] = 'Item number is required';
    else if (!this.editing() && this.items().some((r) => r.code.toLowerCase() === f.code.trim().toLowerCase())) e['code'] = 'Item is already on this work order';
    if (!f.description.trim()) e['description'] = 'Description is required';
    if (!f.category) e['category'] = 'Category is required';
    if (!(Number(f.qtyPlanned) >= 1)) e['qtyPlanned'] = 'Qty must be at least 1';
    if (!(Number(f.unitCost) >= 0) || String(f.unitCost) === '') e['unitCost'] = 'Enter a unit cost';
    // The API catalog has no warehouse, so it is only required in mock mode
    if (!f.warehouse && !this.apiMode) e['warehouse'] = 'Warehouse is required';
    return e;
  });
  fe(k: string): string { return this.formTried() ? this.formErrors()[k] ?? '' : ''; }
  saveItem(): void {
    this.formTried.set(true);
    if (Object.keys(this.formErrors()).length) return;
    const f = this.form();
    const code = f.code.trim().toUpperCase();
    const base = { description: f.description.trim(), category: f.category as ItemCategory, qtyPlanned: Math.round(Number(f.qtyPlanned)), unitCost: Number(f.unitCost), warehouse: f.warehouse };
    const editing = this.editing();
    if (this.apiMode) {
      // Save the part to the catalog first (POST new, PUT changed description / category / unit cost), then the line
      const known = this.catalogItem(code);
      const next: CatalogItem = known
        ? { ...known, description: base.description, category: base.category, unitCost: base.unitCost }
        : { code, description: base.description, category: base.category, stock: 0, min: 0, unit: 'pcs', unitCost: base.unitCost, warehouse: '', assetId: WO.asset || undefined, assetName: WO.assetName || undefined };
      const changed = !known || known.description !== next.description || known.category !== next.category || known.unitCost !== next.unitCost;
      const applyLine = (c: CatalogItem) => {
        if (editing) this.patch(editing, { ...base, stock: c.stock, min: c.min });
        else this.items.update((rows) => [...rows, this.newRow(code, base.qtyPlanned, base)]);
        this.log(editing ? `${editing} updated.` : `${code} added to the work order.`);
        this.toast.show(editing ? `${editing} updated` : `${code} added`);
        this.drawer.set(false);
      };
      if (!changed) { applyLine(known!); return; }
      this.saving.set(true);
      this.parts.store.save(catalogToApi(next)).subscribe({
        next: (dto) => { this.saving.set(false); applyLine(catalogFromApi(dto)); },
        error: (e) => { this.saving.set(false); this.toast.show(`Could not save ${code} to the catalog: ${apiErrorMessage(e)}`); }
      });
      return;
    }
    if (editing) {
      this.patch(editing, base);
      this.log(`${editing} updated.`);
      this.toast.show(`${editing} updated`);
    } else {
      this.items.update((rows) => [...rows, this.newRow(code, base.qtyPlanned, base)]);
      this.log(`${code} added to the work order.`);
      this.toast.show(`${code} added`);
    }
    this.drawer.set(false);
  }
  private newRow(code: string, qty: number, over: Partial<PartItem> = {}): PartItem {
    const c = this.catalogItem(code);
    return {
      code, description: c?.description ?? '', category: c?.category ?? 'Spare Part', stock: c?.stock ?? 0, min: c?.min ?? 1, unit: c?.unit ?? 'pcs',
      qtyPlanned: qty, qtyIssued: 0, unitCost: c?.unitCost ?? 0, warehouse: c?.warehouse || (this.apiMode ? '' : WAREHOUSES[0]!), reservation: 'Not Reserved',
      returnStatus: 'N/A', ...over
    };
  }

  // ===== Scan barcode (inline) =====
  scan(): void {
    const code = this.scanCode().trim().toUpperCase();
    if (!code) { this.scanError.set('Scan or type an item code'); return; }
    const existing = this.items().find((r) => r.code === code);
    if (existing) {
      this.patch(code, { qtyPlanned: existing.qtyPlanned + 1 });
      this.toast.show(`${code}: planned qty increased to ${existing.qtyPlanned + 1}`);
    } else if (this.catalogItem(code)) {
      this.items.update((rows) => [...rows, this.newRow(code, 1)]);
      this.log(`${code} added by barcode scan.`);
      this.toast.show(`${code} added`);
    } else {
      this.scanError.set(`No catalog item with code ${code}`);
      return;
    }
    this.scanCode.set('');
    this.scanError.set('');
  }

  // ===== Stock alerts / quick actions =====
  reorder(r: PartItem): void {
    this.reorders.update((s) => new Set(s).add(r.code));
    this.log(`Reorder raised for ${r.code} (${r.stock} ${r.unit} in stock, min ${r.min}).`);
    this.toast.show(`Reorder request raised for ${r.code}`);
  }
  createPr(): void {
    const pending = this.alerts().filter((r) => !this.reorders().has(r.code));
    if (!pending.length) { this.toast.show('No low-stock items without a purchase request'); return; }
    pending.forEach((r) => this.reorders.update((s) => new Set(s).add(r.code)));
    this.log(`Purchase request created for ${pending.map((r) => r.code).join(', ')}.`);
    this.toast.show(`Purchase request created for ${pending.length} low-stock item(s)`);
  }
  viewSuggestions(): void {
    this.tab.set('Parts');
    this.clearFilters();
    this.fStock.set('Low Stock');
  }

  // ===== Header =====
  print(): void { window.print(); }
  share(): void {
    navigator.clipboard?.writeText(window.location.href).catch(() => undefined);
    this.toast.show('Link to this work order copied');
  }
  setStatus(s: string): void {
    this.status.set(s);
    this.headMenu.set(false);
    this.log(`Status changed to ${s}.`);
    this.toast.show(`Status changed to ${s}`);
  }
  save(): void {
    const unreserved = this.items().filter((r) => r.reservation !== 'Reserved').length;
    this.log('Work order saved.');
    this.toast.show(`${WO.no} saved${unreserved ? ` – ${unreserved} item(s) not reserved yet` : ''}`);
  }

  // ===== Import / export =====
  exportCsv(): void {
    this.headMenu.set(false);
    downloadCsv(`${WO.no}-spare-parts`, CSV_HEADERS, this.filtered().map((r) => [
      r.code, r.description, r.category, `${r.stock} ${r.unit}`, r.qtyPlanned, r.qtyIssued, r.unitCost, r.warehouse, r.reservation, r.returnStatus, r.qtyPlanned * r.unitCost
    ]));
  }
  importCsv(input: HTMLInputElement): void {
    this.headMenu.set(false);
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    file.text().then((text) => {
      const lines = text.split(/\r?\n/).filter((l) => l.trim());
      const rows: PartItem[] = [];
      for (const line of lines.slice(1)) {
        const c = csvCells(line);
        const code = (c[0] ?? '').toUpperCase();
        if (!code || this.items().some((r) => r.code === code) || rows.some((r) => r.code === code)) continue;
        const stock = parseInt(c[3] ?? '', 10);
        const res = c[8] === 'Reserved' ? 'Reserved' : 'Not Reserved';
        const ret = (['N/A', 'Pending', 'Returned'] as ReturnStatus[]).find((s) => s === c[9]) ?? 'N/A';
        rows.push(this.newRow(code, Math.max(1, Number(c[4]) || 1), {
          ...(c[1] ? { description: c[1] } : {}),
          ...(c[2] === 'Tool' || c[2] === 'Spare Part' ? { category: c[2] } : {}),
          ...(Number.isFinite(stock) ? { stock } : {}),
          qtyIssued: Math.max(0, Number(c[5]) || 0),
          ...(c[6] && Number.isFinite(Number(c[6])) ? { unitCost: Number(c[6]) } : {}),
          ...(c[7] ? { warehouse: c[7] } : {}),
          reservation: res, returnStatus: ret
        }));
      }
      this.items.update((list) => [...list, ...rows]);
      if (rows.length) this.log(`Imported ${rows.length} item(s) from ${file.name}.`);
      this.toast.show(rows.length ? `Imported ${rows.length} item(s)` : 'No new items found in the file');
    });
  }

  // ===== Documents / history =====
  addDoc(input: HTMLInputElement): void {
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    const size = f.size > 1_048_576 ? `${(f.size / 1_048_576).toFixed(1)} MB` : `${Math.max(1, Math.round(f.size / 1024))} KB`;
    this.docs.update((d) => [{ name: f.name, type: f.name.split('.').pop()?.toUpperCase() ?? 'File', size, by: 'Demo Admin', at: dateTimeLabel() }, ...d]);
    this.log(`Document ${f.name} uploaded.`);
    this.toast.show(`${f.name} uploaded`);
  }
  removeDoc(d: DocItem): void {
    this.docs.update((list) => list.filter((x) => x !== d));
    this.toast.show(`${d.name} removed`);
  }
  addComment(): void {
    const text = this.comment().trim();
    if (!text) { this.toast.show('Write a comment first'); return; }
    this.history.update((h) => [{ at: dateTimeLabel(), by: 'Demo Admin', text: `Comment: ${text}` }, ...h]);
    this.comment.set('');
  }
  private log(text: string): void {
    this.history.update((h) => [{ at: dateTimeLabel(), by: 'Demo Admin', text }, ...h]);
  }

  // Icons
  protected readonly Barcode = Barcode;
  protected readonly CalendarDays = CalendarDays;
  protected readonly ChartColumn = ChartColumn;
  protected readonly ChevronDown = ChevronDown;
  protected readonly CircleAlert = CircleAlert;
  protected readonly CircleCheck = CircleCheck;
  protected readonly ClipboardCheck = ClipboardCheck;
  protected readonly Cog = Cog;
  protected readonly Ellipsis = Ellipsis;
  protected readonly FileText = FileText;
  protected readonly Flame = Flame;
  protected readonly Hammer = Hammer;
  protected readonly History = History;
  protected readonly Info = Info;
  protected readonly Layers = Layers;
  protected readonly Link = Link;
  protected readonly MapPin = MapPin;
  protected readonly MessageSquare = MessageSquare;
  protected readonly Minus = Minus;
  protected readonly Package = Package;
  protected readonly Plus = Plus;
  protected readonly Printer = Printer;
  protected readonly RotateCcw = RotateCcw;
  protected readonly Save = Save;
  protected readonly ScanBarcode = ScanBarcode;
  protected readonly Search = Search;
  protected readonly Share2 = Share2;
  protected readonly ShoppingCart = ShoppingCart;
  protected readonly SlidersHorizontal = SlidersHorizontal;
  protected readonly Timer = Timer;
  protected readonly Trash2 = Trash2;
  protected readonly TriangleAlert = TriangleAlert;
  protected readonly Undo2 = Undo2;
  protected readonly UserRound = UserRound;
  protected readonly Wallet = Wallet;
  protected readonly Wrench = Wrench;
  protected readonly X = X;
  protected readonly Zap = Zap;
  protected readonly ArrowRightLeft = ArrowRightLeft;
  protected readonly Calculator = Calculator;
}
