import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Bell, CalendarDays, ChartLine, ChevronLeft, ChevronRight, CircleCheck, Clock, Copy, Database, EllipsisVertical, FileText, Funnel, Info,
  LucideAngularModule, Pencil, Plus, Search, Settings, ShoppingCart, Trash2, TriangleAlert, Upload, X
} from 'lucide-angular';
import { CartesianChart, MkPageHead, MkToast, RA_COLORS, Toast, inr, dateLabel, downloadCsv, nextId, num } from '../../kit';
import { csvRecords, pageNumbers, readFileInput } from '../item-master/table-utils';
import { InventoryApi, LIVE, detailOf, pickedFile, refusedNote } from '../../api/inventory-api';
import { attachItemDoc } from '../item-master/item-master.api';
import { LIVE_PARTS, LIVE_PRS, NEXT_CODE, loadSpareParts, partDetail, savePart } from './spare-parts-consumables.api';
import {
  CONSUMABLE_CATEGORIES, LOCATIONS, MONTHS, MONTH_YEARS, PAGE_TEXT, Part, PartType, PurchaseRequest, SEED_PRS, SPARE_CATEGORIES, SUPPLIERS, UOMS,
  buildParts, movementsFor, partIcon
} from './spare-parts-consumables.data';

type TypeTab = 'all' | PartType;
type DetailTab = 'details' | 'movement' | 'consumption' | 'reorder' | 'documents';
type PartStatus = 'In Stock' | 'Below Level' | 'Out of Stock' | 'Inactive';

interface PartForm {
  code: string; name: string; partNo: string; type: PartType; category: string; uom: string; stock: number | null;
  reorderLevel: number | null; reorderQty: number | null; leadDays: number | null; supplier: string; unitCost: number | null; description: string;
}

@Component({
  selector: 'inv-spare-parts-consumables',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, CartesianChart],
  templateUrl: './spare-parts-consumables.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './spare-parts-consumables.css']
})
export class SparePartsConsumablesPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  private readonly prefs = this.api.settings?.spareParts;
  protected readonly text = PAGE_TEXT;
  protected readonly crumbs = [{ label: 'Inventory', link: '/inventory' }, { label: PAGE_TEXT.crumb }];
  protected readonly icons = {
    Bell, CalendarDays, ChartLine, ChevronLeft, ChevronRight, CircleCheck, Clock, Copy, Database, EllipsisVertical, FileText, Funnel, Info,
    Pencil, Plus, Search, Settings, ShoppingCart, Trash2, TriangleAlert, Upload, X
  };
  protected readonly num = num;
  protected readonly inr = inr;
  protected readonly partIcon = partIcon;
  protected readonly months = MONTHS;
  protected readonly monthYears = MONTH_YEARS;
  protected readonly uoms = UOMS;
  protected readonly suppliers = SUPPLIERS;
  protected readonly locations = LOCATIONS;
  protected readonly chartFormat = (v: number) => num(v);

  // ===== State =====
  readonly parts = signal<Part[]>(LIVE ? [...LIVE_PARTS] : buildParts());
  readonly prs = signal<PurchaseRequest[]>(LIVE ? [...LIVE_PRS] : SEED_PRS);
  readonly typeTab = signal<TypeTab>('all');
  readonly detailTab = signal<DetailTab>('details');
  readonly selectedCode = signal(LIVE ? LIVE_PARTS[0]?.code ?? '' : 'SP-000184');
  readonly checked = signal<Set<string>>(new Set());
  readonly search = signal('');
  readonly typeFilter = signal('');
  readonly statusFilter = signal('');
  readonly showMoreFilters = signal(false);
  readonly categoryFilter = signal('');
  readonly page = signal(1);
  readonly pageSize = signal(this.prefs?.rowsPerPage ?? 8);
  readonly pageSizes = [8, 10, 25, 50];

  readonly menuOpen = signal(false);
  readonly confirmDelete = signal(false);
  readonly drawerOpen = signal(false);
  readonly editingCode = signal<string | null>(null);
  readonly submitted = signal(false);
  form: PartForm = this.blankForm('Spare Part');

  readonly settingsOpen = signal(false);
  readonly prQtyMode = signal<'reorder' | 'gap'>(this.prefs?.prQtyMode === 'gap' ? 'gap' : 'reorder');
  settingsDraft = { pageSize: 8, prQtyMode: 'reorder' as 'reorder' | 'gap' };

  readonly detailTabs: { key: DetailTab; label: string; icon: typeof Info }[] = [
    { key: 'details', label: 'Details', icon: Info },
    { key: 'movement', label: 'Stock & Movement', icon: Database },
    { key: 'consumption', label: 'Consumption', icon: Clock },
    { key: 'reorder', label: 'Reorder', icon: Bell },
    { key: 'documents', label: 'Documents', icon: FileText }
  ];

  // ===== Derived =====
  readonly counts = computed(() => {
    const list = this.parts();
    const spares = list.filter((p) => p.type === 'Spare Part').length;
    return { all: list.length, spares, consumables: list.length - spares };
  });
  readonly categories = computed(() => {
    const t = this.typeTab();
    return t === 'Spare Part' ? SPARE_CATEGORIES : t === 'Consumable' ? CONSUMABLE_CATEGORIES : [...new Set([...SPARE_CATEGORIES, ...CONSUMABLE_CATEGORIES])];
  });
  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const tab = this.typeTab();
    const type = this.typeFilter();
    const st = this.statusFilter();
    const cat = this.categoryFilter();
    return this.parts().filter((p) =>
      (tab === 'all' || p.type === tab) && (!type || p.type === type) && (!st || this.statusOf(p) === st) && (!cat || p.category === cat) &&
      (!q || p.code.toLowerCase().includes(q) || p.name.toLowerCase().includes(q) || p.partNo.toLowerCase().includes(q))
    );
  });
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly currentPage = computed(() => Math.min(this.page(), this.pageCount()));
  readonly pageRows = computed(() => this.filtered().slice((this.currentPage() - 1) * this.pageSize(), this.currentPage() * this.pageSize()));
  readonly pages = computed(() => pageNumbers(this.currentPage(), this.pageCount()));
  readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'No records';
    const from = (this.currentPage() - 1) * this.pageSize() + 1;
    return `Showing ${num(from)} – ${num(Math.min(total, this.currentPage() * this.pageSize()))} of ${num(total)} records`;
  });
  readonly allPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.code)));
  private readonly selectedRow = computed(() => this.parts().find((p) => p.code === this.selectedCode()) ?? null);
  private readonly detail = detailOf(this.api, this.selectedRow, (id) => partDetail(this.api, id), { consumption: [0, 0, 0, 0, 0, 0], movements: [] });
  readonly selected = computed(() => {
    const row = this.selectedRow();
    return LIVE && row ? { ...row, consumption: this.detail().consumption } : row;
  });
  readonly chartSeries = computed(() => {
    const s = this.selected();
    return s ? [{ name: 'Consumption', values: s.consumption, color: RA_COLORS.lavender, type: 'bar' as const }] : [];
  });
  readonly consumptionStats = computed(() => {
    const s = this.selected();
    if (!s) return { total: 0, avg: 0, cover: 0, peak: '' };
    const total = s.consumption.reduce((a, b) => a + b, 0);
    const avg = total / s.consumption.length;
    const peak = MONTHS[s.consumption.indexOf(Math.max(...s.consumption))];
    return { total, avg, cover: avg ? Math.floor(this.available(s) / (avg / 30)) : 0, peak };
  });
  readonly movements = computed(() => { if (LIVE) return this.detail().movements; const s = this.selected(); return s ? movementsFor(s) : []; });
  readonly selectedPrs = computed(() => this.prs().filter((r) => r.code === this.selectedCode()));

  // ===== Helpers =====
  statusOf(p: Part): PartStatus {
    if (!p.active) return 'Inactive';
    if (p.stock <= 0) return 'Out of Stock';
    return p.stock < p.reorderLevel ? 'Below Level' : 'In Stock';
  }
  stockStatus(p: Part): 'In Stock' | 'Below Level' | 'Out of Stock' {
    return p.stock <= 0 ? 'Out of Stock' : p.stock < p.reorderLevel ? 'Below Level' : 'In Stock';
  }
  tone(s: string): string { return s === 'In Stock' ? 'green' : s === 'Inactive' ? 'grey' : 'red'; }
  available(p: Part): number { return Math.max(0, p.stock - p.reserved); }
  /** Bar width for a month: the peak month fills the bar */
  trendPct(v: number): number {
    const max = Math.max(1, ...(this.selected()?.consumption ?? []));
    return (v / max) * 100;
  }
  isNum(p: number | '…'): p is number { return p !== '…'; }
  prQty(p: Part): number {
    return this.prQtyMode() === 'gap' ? Math.max(p.reorderQty, p.reorderLevel * 2 - p.stock - p.onOrder) : p.reorderQty;
  }

  /** Reads the parts and purchase requests again after a change, keeping (or moving) the selection */
  private async reload(code = this.selectedCode()): Promise<void> {
    await loadSpareParts(this.api);
    this.parts.set([...LIVE_PARTS]);
    this.prs.set([...LIVE_PRS]);
    this.selectedCode.set(LIVE_PARTS.some((p) => p.code === code) ? code : this.filtered()[0]?.code ?? '');
  }

  // ===== Table =====
  setTab(t: TypeTab): void { this.typeTab.set(t); this.categoryFilter.set(''); this.page.set(1); }
  setFilter(which: 'search' | 'type' | 'status' | 'category', value: string): void {
    ({ search: this.search, type: this.typeFilter, status: this.statusFilter, category: this.categoryFilter })[which].set(value);
    this.page.set(1);
  }
  clearFilters(): void {
    this.search.set(''); this.typeFilter.set(''); this.statusFilter.set(''); this.categoryFilter.set(''); this.typeTab.set('all'); this.page.set(1);
  }
  goTo(p: number): void { this.page.set(Math.min(Math.max(1, p), this.pageCount())); }
  setPageSize(size: number): void { this.pageSize.set(Number(size)); this.page.set(1); }
  select(p: Part): void { this.selectedCode.set(p.code); this.menuOpen.set(false); this.confirmDelete.set(false); }
  toggleCheck(code: string): void {
    const s = new Set(this.checked());
    if (s.has(code)) s.delete(code); else s.add(code);
    this.checked.set(s);
  }
  toggleAllOnPage(): void {
    const s = new Set(this.checked());
    const all = this.allPageChecked();
    this.pageRows().forEach((r) => (all ? s.delete(r.code) : s.add(r.code)));
    this.checked.set(s);
  }
  clearChecked(): void { this.checked.set(new Set()); }
  /** Raises purchase requests for every checked item that is below its reorder level */
  requestForChecked(): void {
    const targets = this.parts().filter((p) => this.checked().has(p.code) && this.stockStatus(p) !== 'In Stock');
    if (LIVE && targets.length) {
      void this.api.run(async () => {
        await this.requestParts(targets);
        this.clearChecked();
        return `${targets.length} purchase request(s) created`;
      });
      return;
    }
    targets.forEach((p) => this.addPr(p));
    this.toast.show(targets.length ? `${targets.length} purchase request(s) created` : 'None of the selected items are below level');
    this.clearChecked();
  }

  // ===== Selected item =====
  private patch(code: string, changes: Partial<Part>): void {
    this.parts.update((list) => list.map((p) => (p.code === code ? { ...p, ...changes } : p)));
  }
  toggleActive(): void {
    const s = this.selected();
    if (!s) return;
    if (LIVE) {
      this.menuOpen.set(false);
      void this.api.run(async () => {
        await this.api.put('spare-parts/status', { itemIds: [s.id], status: s.active ? 'Inactive' : 'Active' });
        await this.reload();
        return `${s.code} ${s.active ? 'deactivated' : 'activated'}`;
      });
      return;
    }
    this.patch(s.code, { active: !s.active });
    this.menuOpen.set(false);
    this.toast.show(`${s.code} ${s.active ? 'deactivated' : 'activated'}`);
  }
  deleteSelected(): void {
    const s = this.selected();
    if (!s) return;
    if (LIVE) {
      this.confirmDelete.set(false);
      void this.api.run(async () => {
        await this.api.delete(`spare-parts/${s.id}`);
        await this.reload();
        return `${s.code} deleted`;
      });
      return;
    }
    this.parts.update((list) => list.filter((p) => p.code !== s.code));
    this.selectedCode.set(this.filtered()[0]?.code ?? '');
    this.confirmDelete.set(false);
    this.toast.show(`${s.code} deleted`);
  }
  private async requestParts(parts: Part[]): Promise<{ requestNumber: string; quantity: number }[]> {
    const made = await this.api.post<{ requestNumber: string; quantity: number }[]>('spare-parts/purchase-requests', { itemIds: parts.map((p) => p.id) });
    await this.reload();
    return made;
  }
  private setPrStatus(id: string, status: 'Approved' | 'Cancelled'): void {
    const pr = this.prs().find((r) => r.id === id);
    void this.api.run(async () => {
      await this.api.put(`spare-parts/purchase-requests/${pr?.requestId}/status`, { status });
      await this.reload();
      return `${id} ${status.toLowerCase()}`;
    });
  }
  private addPr(p: Part): PurchaseRequest {
    const pr: PurchaseRequest = {
      id: nextId(this.prs().map((r) => r.id), 'PR-2026-', 4), code: p.code, name: p.name, qty: this.prQty(p), uom: p.uom,
      supplier: p.supplier, date: dateLabel(), status: 'Pending'
    };
    this.prs.update((l) => [pr, ...l]);
    this.patch(p.code, { onOrder: p.onOrder + pr.qty });
    return pr;
  }
  createPr(): void {
    const s = this.selected();
    if (!s) return;
    if (LIVE) {
      void this.api.run(async () => {
        const [pr] = await this.requestParts([s]);
        return pr ? `${pr.requestNumber} created for ${num(pr.quantity)} ${s.uom} of ${s.name}` : undefined;
      });
      return;
    }
    const pr = this.addPr(s);
    this.toast.show(`${pr.id} created for ${num(pr.qty)} ${pr.uom} of ${s.name}`);
  }
  approvePr(id: string): void {
    if (LIVE) return this.setPrStatus(id, 'Approved');
    this.prs.update((l) => l.map((r) => (r.id === id ? { ...r, status: 'Approved' } : r)));
    this.toast.show(`${id} approved`);
  }
  cancelPr(id: string): void {
    if (LIVE) return this.setPrStatus(id, 'Cancelled');
    const pr = this.prs().find((r) => r.id === id);
    const p = pr && this.parts().find((x) => x.code === pr.code);
    if (pr && p) this.patch(p.code, { onOrder: Math.max(0, p.onOrder - pr.qty) });
    this.prs.update((l) => l.filter((r) => r.id !== id));
    this.toast.show(`${id} cancelled`);
  }
  attachDoc(event: Event): void {
    const s = this.selected();
    if (LIVE) {
      const file = pickedFile(event);
      if (!s || !file) return;
      void this.api.run(async () => {
        await attachItemDoc(this.api, s.id!, file);
        await this.reload();
        return `${file.name} attached`;
      });
      return;
    }
    readFileInput(event, (_t, name) => {
      if (!s) return;
      this.patch(s.code, { docs: [...s.docs, { name, type: 'Attachment', added: dateLabel() }] });
      this.toast.show(`${name} attached`);
    });
  }
  removeDoc(name: string): void {
    const s = this.selected();
    if (LIVE) {
      const doc = s?.docs.find((d) => d.name === name);
      if (!s || !doc) return;
      void this.api.run(async () => {
        await this.api.delete(`spare-parts/${s.id}/documents/${doc.id}`);
        await this.reload();
      });
      return;
    }
    if (s) this.patch(s.code, { docs: s.docs.filter((d) => d.name !== name) });
  }

  // ===== Add / edit =====
  private blankForm(type: PartType): PartForm {
    return {
      code: '', name: '', partNo: '', type, category: '', uom: 'Nos', stock: 0, reorderLevel: null, reorderQty: null, leadDays: 7,
      supplier: SUPPLIERS[0] ?? '', unitCost: null, description: ''
    };
  }
  private codeFor(type: PartType): string {
    if (LIVE) return NEXT_CODE[type];
    const prefix = type === 'Spare Part' ? 'SP-' : 'CS-';
    return nextId(this.parts().filter((p) => p.code.startsWith(prefix)).map((p) => p.code), prefix, 6);
  }
  formCategories(): string[] { return this.form.type === 'Spare Part' ? SPARE_CATEGORIES : CONSUMABLE_CATEGORIES; }
  openAdd(): void {
    const type: PartType = this.typeTab() === 'Consumable' ? 'Consumable' : 'Spare Part';
    this.form = { ...this.blankForm(type), code: this.codeFor(type) };
    this.editingCode.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }
  changeType(type: PartType): void {
    this.form.type = type;
    this.form.category = '';
    if (!this.editingCode()) this.form.code = this.codeFor(type);
  }
  openEdit(): void {
    const s = this.selected();
    if (!s) return;
    this.form = {
      code: s.code, name: s.name, partNo: s.partNo, type: s.type, category: s.category, uom: s.uom, stock: s.stock, reorderLevel: s.reorderLevel,
      reorderQty: s.reorderQty, leadDays: s.leadDays, supplier: s.supplier, unitCost: s.unitCost, description: s.description
    };
    this.editingCode.set(s.code);
    this.submitted.set(false);
    this.menuOpen.set(false);
    this.drawerOpen.set(true);
  }
  formErrors(): Partial<Record<keyof PartForm, string>> {
    const f = this.form;
    const e: Partial<Record<keyof PartForm, string>> = {};
    if (!f.name.trim()) e.name = 'Item name is required';
    if (!f.category) e.category = 'Select a category';
    if (f.stock === null || f.stock < 0) e.stock = 'Enter a stock quantity of 0 or more';
    if (f.reorderLevel === null || f.reorderLevel < 0) e.reorderLevel = 'Reorder level is required';
    if (f.reorderQty !== null && f.reorderQty <= 0) e.reorderQty = 'Reorder quantity must be above 0';
    return e;
  }
  save(): void {
    this.submitted.set(true);
    if (Object.keys(this.formErrors()).length) return;
    const f = this.form;
    const editing = this.editingCode();
    const existing = editing ? this.parts().find((p) => p.code === editing) : undefined;
    const data: Part = {
      reserved: 0, onOrder: 0, active: true, consumption: [0, 0, 0, 0, 0, 0], docs: [], ...existing,
      code: f.code, name: f.name.trim(), partNo: f.partNo.trim(), type: f.type, category: f.category, uom: f.uom, stock: f.stock ?? 0,
      reorderLevel: f.reorderLevel ?? 0, reorderQty: f.reorderQty ?? (f.reorderLevel ?? 0) * 2, leadDays: f.leadDays ?? 0,
      supplier: f.supplier, unitCost: f.unitCost ?? 0, description: f.description.trim()
    };
    if (LIVE) {
      void this.api.run(async () => {
        const { itemCode } = await savePart(this.api, data, existing);
        if (!existing) this.clearFilters();
        await this.reload(itemCode);
        this.drawerOpen.set(false);
        return existing ? `${itemCode} updated` : `${itemCode} – ${data.name} added`;
      });
      return;
    }
    if (existing) this.patch(existing.code, data);
    else { this.parts.update((l) => [data, ...l]); this.clearFilters(); }
    this.selectedCode.set(data.code);
    this.drawerOpen.set(false);
    this.toast.show(existing ? `${data.code} updated` : `${data.code} – ${data.name} added`);
  }

  // ===== Settings =====
  openSettings(): void {
    this.settingsDraft = { pageSize: this.pageSize(), prQtyMode: this.prQtyMode() };
    this.settingsOpen.set(true);
  }
  saveSettings(): void {
    this.setPageSize(this.settingsDraft.pageSize);
    this.prQtyMode.set(this.settingsDraft.prQtyMode);
    this.settingsOpen.set(false);
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.saveSettings({ spareParts: { rowsPerPage: this.pageSize(), prQtyMode: this.prQtyMode() } });
        return 'Settings saved';
      });
      return;
    }
    this.toast.show('Settings saved');
  }

  // ===== Import / export =====
  exportCsv(): void {
    const rows = this.filtered().map((p) => [p.code, p.name, p.type, p.category, p.uom, p.stock, p.reorderLevel, p.reorderQty, p.supplier, this.statusOf(p)]);
    downloadCsv('spare-parts-consumables', ['Item Code', 'Item Name', 'Type', 'Category', 'UoM', 'Current Stock', 'Reorder Level', 'Reorder Qty', 'Preferred Supplier', 'Status'], rows);
    this.toast.show(`Exported ${num(rows.length)} items`);
  }
  importCsv(event: Event): void {
    readFileInput(event, (text) => {
      const added: Part[] = [];
      for (const r of csvRecords(text)) {
        const name = r['item name'] || r['name'];
        if (!name) continue;
        const type: PartType = /consum/i.test(r['type'] ?? '') ? 'Consumable' : 'Spare Part';
        const existingCodes = [...this.parts(), ...added].map((p) => p.code);
        const prefix = type === 'Spare Part' ? 'SP-' : 'CS-';
        const code = r['item code'] && !existingCodes.includes(r['item code'])
          ? r['item code'] : nextId(existingCodes.filter((c) => c.startsWith(prefix)), prefix, 6);
        const reorderLevel = Number(r['reorder level']) || 0;
        added.push({
          code, name, partNo: r['part number'] ?? '', type, category: r['category'] || (type === 'Spare Part' ? SPARE_CATEGORIES[0] : CONSUMABLE_CATEGORIES[0]),
          uom: r['uom'] || 'Nos', stock: Number(r['current stock']) || 0, reserved: 0, onOrder: 0, reorderLevel,
          reorderQty: Number(r['reorder qty']) || reorderLevel * 2, leadDays: 7, supplier: r['preferred supplier'] || SUPPLIERS[0] || '', unitCost: 0,
          active: true, description: '', consumption: [0, 0, 0, 0, 0, 0], docs: []
        });
      }
      if (!added.length) { this.toast.show('No rows found – expected columns Item Code, Item Name, Type, Category, Current Stock, Reorder Level'); return; }
      if (LIVE) {
        void this.api.run(async () => {
          const r = await this.api.each(added, (p) => savePart(this.api, p));
          this.clearFilters();
          await this.reload();
          return `Imported ${r.saved} item(s)${refusedNote(r)}`;
        });
        return;
      }
      this.parts.update((l) => [...added, ...l]);
      this.clearFilters();
      this.toast.show(`Imported ${added.length} item(s)`);
    });
  }
}
