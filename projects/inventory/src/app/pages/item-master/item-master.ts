import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowLeftRight, Boxes, CalendarDays, ChevronLeft, ChevronRight, CircleCheck, CircleAlert, Copy, Database, Download, EllipsisVertical, FileText, Funnel,
  History, IndianRupee, Info, List, LucideAngularModule, PackageX, PencilRuler, Pencil, Plus, Search, Settings, SlidersHorizontal, Tag, Trash2, TriangleAlert,
  Undo2, Upload, Warehouse, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, inr, dateLabel, downloadCsv, nextId, num } from '../../kit';
import { InventoryApi, LIVE, detailOf, pickedFile, refusedNote, whenLabelOf } from '../../api/inventory-api';
import {
  LIVE_ITEMS, LIVE_MASTERS, NEXT_ITEM, addMasterEntry, attachItemDoc, itemDetail, loadItemMaster, removeMasterEntry, saveItemMaster
} from './item-master.api';
import {
  CATEGORY_ICON, CATEGORY_TONE, FALLBACK_ICON, Item, LedgerRow, LowStockRule, MasterEntry, MasterKey, PAGE_TEXT, SEED_ATTRIBUTES,
  SEED_CATEGORIES, SEED_GROUPS, SEED_UOMS, WAREHOUSES, buildItems, ledgerFor, locationsFor
} from './item-master.data';
import { csvRecords, pageNumbers, readFileInput } from './table-utils';
import {
  CategoriesSummary, CategoryAttr, CategoryItem, CategoryOptions, DashboardDto, EntryForm, ListOptions, TxDto, TxOptions, TxPage, TxSummary, categoriesSummary,
  categoryAttributes, categoryItems, categoryOptions, dashboard, itemByCode, listOptions, readEntry, saveEntry, setCategoryAttributes, txGet, txList, txOptions,
  txReverse, txSummary
} from './item-master-extras.api';

type MainTab = 'items' | MasterKey;
type DetailTab = 'details' | 'stock' | 'pricing' | 'history' | 'movements' | 'documents';
type ItemStatus = 'Active' | 'Low Stock' | 'Inactive';

interface ItemForm {
  code: string; name: string; category: string; group: string; uom: string; stock: number | null; reorderLevel: number | null;
  reorderQty: number | null; leadDays: number | null; unitPrice: number | null; brand: string; model: string;
  description: string; attributes: string; remarks: string; active: boolean;
}

@Component({
  selector: 'inv-item-master',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkKpis, MkPageHead, MkToast],
  templateUrl: './item-master.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './item-master.css']
})
export class ItemMasterPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  private readonly prefs = this.api.settings?.itemMaster;
  protected readonly text = PAGE_TEXT;
  protected readonly crumbs = [{ label: 'Inventory', link: '/inventory' }, { label: PAGE_TEXT.crumb }];
  protected readonly icons = {
    ArrowLeftRight, Boxes, CalendarDays, ChevronLeft, ChevronRight, CircleCheck, CircleAlert, Copy, Database, Download, EllipsisVertical, FileText, Funnel,
    History, Info, List, PencilRuler, Pencil, Plus, Search, Settings, SlidersHorizontal, Tag, Trash2, TriangleAlert, Undo2, Upload, X
  };
  protected readonly live = LIVE;
  protected readonly whenLabelOf = whenLabelOf;
  protected readonly num = num;
  protected readonly inr = inr;
  protected readonly warehouses = WAREHOUSES;

  // ===== State =====
  readonly items = signal<Item[]>(LIVE ? [...LIVE_ITEMS] : buildItems());
  readonly masters = {
    categories: signal<MasterEntry[]>(LIVE ? [...LIVE_MASTERS.categories] : SEED_CATEGORIES),
    uoms: signal<MasterEntry[]>(LIVE ? [...LIVE_MASTERS.uoms] : SEED_UOMS),
    attributes: signal<MasterEntry[]>(LIVE ? [...LIVE_MASTERS.attributes] : SEED_ATTRIBUTES),
    groups: signal<MasterEntry[]>(LIVE ? [...LIVE_MASTERS.groups] : SEED_GROUPS)
  };
  readonly tab = signal<MainTab>('items');
  readonly detailTab = signal<DetailTab>('details');
  readonly selectedCode = signal(LIVE ? LIVE_ITEMS[0]?.code ?? '' : 'ITM-100467');
  readonly checked = signal<Set<string>>(new Set());

  // Filters / paging
  readonly search = signal('');
  readonly category = signal('');
  readonly status = signal('');
  readonly showMoreFilters = signal(false);
  readonly uomFilter = signal('');
  readonly page = signal(1);
  readonly pageSize = signal(this.prefs?.rowsPerPage ?? 9);
  readonly pageSizes = [9, 10, 25, 50];

  // Settings
  readonly lowStockRule = signal<LowStockRule>(this.prefs?.lowStockRule === 'below' ? 'below' : 'at-or-below');
  readonly settingsOpen = signal(false);
  settingsDraft = { pageSize: 9, lowStockRule: 'at-or-below' as LowStockRule };

  // Menus / drawers
  readonly menuOpen = signal(false);
  readonly confirmDelete = signal(false);
  readonly ledgerOpen = signal(false);
  readonly drawerOpen = signal(false);
  readonly editingCode = signal<string | null>(null);
  form: ItemForm = this.blankForm();
  readonly submitted = signal(false);

  // Master tab inline add
  masterDraft: MasterEntry = { name: '', description: '' };
  readonly masterError = signal('');
  readonly masterTabs: { key: MasterKey; label: string; singular: string; icon: typeof Tag }[] = [
    { key: 'categories', label: 'Categories', singular: 'Category', icon: Tag },
    { key: 'uoms', label: 'Units of Measure', singular: 'Unit of Measure', icon: PencilRuler },
    { key: 'attributes', label: 'Attributes', singular: 'Attribute', icon: SlidersHorizontal },
    { key: 'groups', label: 'Item Groups', singular: 'Item Group', icon: Boxes }
  ];

  readonly detailTabs: { key: DetailTab; label: string; icon: typeof Info }[] = [
    { key: 'details', label: 'Details', icon: Info },
    { key: 'stock', label: 'Stock & Location', icon: Database },
    { key: 'pricing', label: 'Pricing', icon: Tag },
    { key: 'history', label: 'History', icon: History },
    // Every posted movement of the item (GET /transactions?itemId=…), with reversal
    ...(LIVE ? [{ key: 'movements' as DetailTab, label: 'Stock Movements', icon: ArrowLeftRight }] : []),
    { key: 'documents', label: 'Documents', icon: FileText }
  ];

  // ===== Derived =====
  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const cat = this.category();
    const st = this.status();
    const uom = this.uomFilter();
    return this.items().filter((i) =>
      (!q || i.code.toLowerCase().includes(q) || i.name.toLowerCase().includes(q) || i.model.toLowerCase().includes(q)) &&
      (!cat || i.category === cat) && (!st || this.statusOf(i) === st) && (!uom || i.uom === uom)
    );
  });
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  readonly pages = computed(() => pageNumbers(Math.min(this.page(), this.pageCount()), this.pageCount()));
  readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'No records';
    const p = Math.min(this.page(), this.pageCount());
    const from = (p - 1) * this.pageSize() + 1;
    return `Showing ${num(from)} – ${num(Math.min(total, p * this.pageSize()))} of ${num(total)} records`;
  });
  readonly selected = computed(() => this.items().find((i) => i.code === this.selectedCode()) ?? null);
  private readonly detail = detailOf(this.api, this.selected, (id) => itemDetail(this.api, id), { ledger: [], locations: [] });
  readonly ledger = computed<LedgerRow[]>(() => { if (LIVE) return this.detail().ledger; const s = this.selected(); return s ? ledgerFor(s) : []; });
  readonly locations = computed(() => { if (LIVE) return this.detail().locations; const s = this.selected(); return s ? locationsFor(s) : []; });
  readonly allPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.code)));

  /** Row counts per master entry, e.g. items per category */
  readonly masterCounts = computed(() => {
    const counts: Record<MasterKey, Map<string, { items: number; low: number }>> = {
      categories: new Map(), uoms: new Map(), attributes: new Map(), groups: new Map()
    };
    const bump = (key: MasterKey, name: string, low: boolean) => {
      const c = counts[key].get(name) ?? { items: 0, low: 0 };
      c.items++; if (low) c.low++;
      counts[key].set(name, c);
    };
    for (const i of this.items()) {
      const low = this.statusOf(i) === 'Low Stock';
      bump('categories', i.category, low); bump('uoms', i.uom, low); bump('groups', i.group, low);
      i.attributes.forEach((a) => bump('attributes', a, low));
    }
    return counts;
  });

  // ===== Status helpers =====
  statusOf(i: Item): ItemStatus {
    if (!i.active) return 'Inactive';
    return this.isLow(i) ? 'Low Stock' : 'Active';
  }
  private isLow(i: Item): boolean {
    return this.lowStockRule() === 'below' ? i.stock < i.reorderLevel : i.stock <= i.reorderLevel;
  }
  stockStatus(i: Item): 'In Stock' | 'Low Stock' | 'Out of Stock' {
    if (i.stock <= 0) return 'Out of Stock';
    return this.isLow(i) ? 'Low Stock' : 'In Stock';
  }
  available(i: Item): number { return Math.max(0, i.stock - i.reserved); }
  statusTone(s: string): string { return s === 'Active' || s === 'In Stock' ? 'green' : s === 'Inactive' ? 'grey' : s === 'Out of Stock' ? 'red' : 'amber'; }
  catTone(c: string): string { return CATEGORY_TONE[c] ?? 'grey'; }
  iconOf(i: Item) { return i.icon ?? CATEGORY_ICON[i.category] ?? FALLBACK_ICON; }
  isNum(p: number | '…'): p is number { return p !== '…'; }

  /** Reads the items and lists again after a change, keeping (or moving) the selection */
  private async reload(code = this.selectedCode()): Promise<void> {
    await loadItemMaster(this.api);
    this.items.set([...LIVE_ITEMS]);
    (Object.keys(LIVE_MASTERS) as MasterKey[]).forEach((k) => this.masters[k].set([...LIVE_MASTERS[k]]));
    this.selectedCode.set(LIVE_ITEMS.some((i) => i.code === code) ? code : this.filtered()[0]?.code ?? '');
    void this.loadOverview();
  }

  constructor() {
    if (LIVE) void this.loadOverview();
  }

  // ===== Table interactions =====
  setFilter(which: 'search' | 'category' | 'status' | 'uom', value: string): void {
    ({ search: this.search, category: this.category, status: this.status, uom: this.uomFilter })[which].set(value);
    this.page.set(1);
  }
  goTo(p: number): void { this.page.set(Math.min(Math.max(1, p), this.pageCount())); }
  setPageSize(size: number): void { this.pageSize.set(Number(size)); this.page.set(1); }
  select(i: Item): void { this.selectedCode.set(i.code); this.menuOpen.set(false); this.confirmDelete.set(false); this.txPageNo.set(1); }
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
  setActiveForChecked(active: boolean): void {
    const codes = this.checked();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.put('item-master/status', { itemIds: this.items().filter((i) => codes.has(i.code)).map((i) => i.id), status: active ? 'Active' : 'Inactive' });
        await this.reload();
        this.checked.set(new Set());
        return `${codes.size} item(s) ${active ? 'activated' : 'deactivated'}`;
      });
      return;
    }
    this.items.update((list) => list.map((i) => (codes.has(i.code) ? { ...i, active } : i)));
    this.toast.show(`${codes.size} item(s) ${active ? 'activated' : 'deactivated'}`);
    this.checked.set(new Set());
  }
  clearChecked(): void { this.checked.set(new Set()); }
  clearFilters(): void {
    this.search.set(''); this.category.set(''); this.status.set(''); this.uomFilter.set(''); this.page.set(1);
  }

  // ===== Selected item actions =====
  toggleActive(): void {
    const s = this.selected();
    if (!s) return;
    if (LIVE) {
      this.menuOpen.set(false);
      void this.api.run(async () => {
        await this.api.put('item-master/status', { itemIds: [s.id], status: s.active ? 'Inactive' : 'Active' });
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
      this.menuOpen.set(false);
      void this.api.run(async () => {
        await this.api.delete(`item-master/${s.id}`);
        await this.reload();
        return `${s.code} deleted`;
      });
      return;
    }
    this.items.update((list) => list.filter((i) => i.code !== s.code));
    this.selectedCode.set(this.filtered()[0]?.code ?? '');
    this.confirmDelete.set(false);
    this.menuOpen.set(false);
    this.toast.show(`${s.code} deleted`);
  }
  private patch(code: string, changes: Partial<Item>): void {
    this.items.update((list) => list.map((i) => (i.code === code ? { ...i, ...changes } : i)));
  }
  attachDoc(event: Event): void {
    const s = this.selected();
    if (LIVE) {
      const file = pickedFile(event);
      if (!s || !file) return;
      void this.api.run(async () => {
        await attachItemDoc(this.api, s.id!, file);
        await this.reload();
        return `${file.name} attached to ${s.code}`;
      });
      return;
    }
    readFileInput(event, (_text, name) => {
      if (!s) return;
      this.patch(s.code, { docs: [...s.docs, { name, type: 'Attachment', added: dateLabel() }] });
      this.toast.show(`${name} attached to ${s.code}`);
    });
  }
  removeDoc(name: string): void {
    const s = this.selected();
    if (LIVE) {
      const doc = s?.docs.find((d) => d.name === name);
      if (!s || !doc) return;
      void this.api.run(async () => {
        await this.api.delete(`item-master/${s.id}/documents/${doc.id}`);
        await this.reload();
      });
      return;
    }
    if (s) this.patch(s.code, { docs: s.docs.filter((d) => d.name !== name) });
  }

  // ===== Add / edit drawer =====
  private blankForm(): ItemForm {
    return {
      code: '', name: '', category: '', group: '', uom: 'Nos', stock: 0, reorderLevel: null, reorderQty: null, leadDays: 7,
      unitPrice: null, brand: '', model: '', description: '', attributes: '', remarks: '', active: true
    };
  }
  openAdd(): void {
    this.form = { ...this.blankForm(), code: LIVE ? NEXT_ITEM.code : nextId(this.items().map((i) => i.code), 'ITM-', 6) };
    this.editingCode.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }
  openEdit(): void {
    const s = this.selected();
    if (!s) return;
    this.form = {
      code: s.code, name: s.name, category: s.category, group: s.group, uom: s.uom, stock: s.stock, reorderLevel: s.reorderLevel,
      reorderQty: s.reorderQty, leadDays: s.leadDays, unitPrice: s.unitPrice, brand: s.brand, model: s.model,
      description: s.description, attributes: s.attributes.join(', '), remarks: s.remarks, active: s.active
    };
    this.editingCode.set(s.code);
    this.submitted.set(false);
    this.menuOpen.set(false);
    this.drawerOpen.set(true);
  }
  formErrors(): Partial<Record<keyof ItemForm, string>> {
    const f = this.form;
    const e: Partial<Record<keyof ItemForm, string>> = {};
    if (!f.name.trim()) e.name = 'Item name is required';
    if (!f.category) e.category = 'Select a category';
    if (!f.uom) e.uom = 'Select a unit of measure';
    if (f.stock === null || f.stock < 0) e.stock = 'Enter a stock quantity of 0 or more';
    if (f.reorderLevel === null || f.reorderLevel < 0) e.reorderLevel = 'Reorder level is required';
    if (f.unitPrice !== null && f.unitPrice < 0) e.unitPrice = 'Price cannot be negative';
    return e;
  }
  saveItem(): void {
    this.submitted.set(true);
    if (Object.keys(this.formErrors()).length) return;
    const f = this.form;
    const editing = this.editingCode();
    const existing = editing ? this.items().find((i) => i.code === editing) : undefined;
    const item: Item = {
      reserved: 0, onOrder: 0, specs: [], docs: [], ...existing,
      code: f.code, name: f.name.trim(), category: f.category, group: f.group, uom: f.uom, stock: f.stock ?? 0,
      reorderLevel: f.reorderLevel ?? 0, reorderQty: f.reorderQty ?? (f.reorderLevel ?? 0) * 2, leadDays: f.leadDays ?? 0,
      unitPrice: f.unitPrice ?? 0, icon: existing?.category === f.category ? existing.icon : undefined, brand: f.brand.trim(), model: f.model.trim(), description: f.description.trim(),
      attributes: f.attributes.split(',').map((a) => a.trim()).filter(Boolean), remarks: f.remarks.trim(), active: f.active
    };
    if (!existing) {
      item.specs = [f.brand && { label: 'Brand', value: f.brand }, f.model && { label: 'Model', value: f.model }]
        .filter((s): s is { label: string; value: string } => !!s);
    }
    if (LIVE) {
      void this.api.run(async () => {
        const saved = await saveItemMaster(this.api, item, existing);
        const code = saved.itemCode ?? saved.item?.itemCode ?? item.code;
        if (!existing) this.clearFilters();
        await this.reload(code);
        this.drawerOpen.set(false);
        return existing ? `${code} updated` : `${code} – ${item.name} added`;
      });
      return;
    }
    if (!existing) {
      this.items.update((list) => [item, ...list]);
      this.clearFilters();
    } else {
      this.patch(existing.code, item);
    }
    this.selectedCode.set(item.code);
    this.drawerOpen.set(false);
    this.toast.show(existing ? `${item.code} updated` : `${item.code} – ${item.name} added`);
  }

  // ===== Settings =====
  openSettings(): void {
    this.settingsDraft = { pageSize: this.pageSize(), lowStockRule: this.lowStockRule() };
    this.settingsOpen.set(true);
  }
  saveSettings(): void {
    this.setPageSize(this.settingsDraft.pageSize);
    this.lowStockRule.set(this.settingsDraft.lowStockRule);
    this.settingsOpen.set(false);
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.saveSettings({ itemMaster: { rowsPerPage: this.pageSize(), lowStockRule: this.lowStockRule() } });
        return 'Item master settings saved';
      });
      return;
    }
    this.toast.show('Item master settings saved');
  }

  // ===== Master tabs =====
  masterList(key: MasterKey): MasterEntry[] { return this.masters[key](); }
  masterCount(key: MasterKey, name: string): { items: number; low: number } {
    return this.masterCounts()[key].get(name) ?? { items: 0, low: 0 };
  }
  switchTab(t: MainTab): void { this.tab.set(t); this.masterDraft = { name: '', description: '' }; this.masterError.set(''); }
  addMaster(key: MasterKey): void {
    const name = this.masterDraft.name.trim();
    if (!name) { this.masterError.set('Name is required'); return; }
    if (this.masters[key]().some((m) => m.name.toLowerCase() === name.toLowerCase())) { this.masterError.set(`"${name}" already exists`); return; }
    if (LIVE) {
      const entry: MasterEntry = { name, description: this.masterDraft.description.trim() };
      void this.api.run(async () => {
        await addMasterEntry(this.api, key, entry);
        await this.reload();
        this.masterDraft = { name: '', description: '' };
        this.masterError.set('');
        return `${name} added`;
      });
      return;
    }
    this.masters[key].update((l) => [...l, { name, description: this.masterDraft.description.trim() }]);
    this.masterDraft = { name: '', description: '' };
    this.masterError.set('');
    this.toast.show(`${name} added`);
  }
  removeMaster(key: MasterKey, name: string): void {
    if (this.masterCount(key, name).items) { this.toast.show(`${name} is used by items and cannot be removed`); return; }
    if (LIVE) {
      const id = this.masters[key]().find((m) => m.name === name)?.id;
      if (id) void this.api.run(async () => {
        await removeMasterEntry(this.api, key, id);
        await this.reload();
        return `${name} removed`;
      });
      return;
    }
    this.masters[key].update((l) => l.filter((m) => m.name !== name));
    this.toast.show(`${name} removed`);
  }
  showCategory(name: string): void { this.switchTab('items'); this.setFilter('category', name); }

  // ===== Inventory figures (GET /dashboard) and the Categories tab summary (GET /item-master/categories/summary) =====
  readonly dash = signal<DashboardDto | null>(null);
  readonly catSummary = signal<CategoriesSummary | null>(null);
  readonly kpis = computed<Kpi[]>(() => {
    const d = this.dash();
    if (!d) return [];
    return [
      { label: 'Total Items', value: num(d.totalItems), icon: Boxes, tone: 'purple' },
      { label: 'Stock Value', value: inr(d.totalStockValue), icon: IndianRupee, tone: 'green' },
      { label: 'Low Stock', value: num(d.lowStockItems), icon: TriangleAlert, tone: 'amber' },
      { label: 'Out of Stock', value: num(d.outOfStockItems), icon: PackageX, tone: 'red' },
      { label: 'Open Reservations', value: num(d.openReservations), icon: Tag, tone: 'blue' },
      { label: 'Movements Today', value: num(d.transactionsToday), icon: ArrowLeftRight, tone: 'white' },
      { label: 'Warehouses', value: num(d.warehouses), icon: Warehouse, tone: 'purple' }
    ];
  });
  private loadOverview(): Promise<void> {
    return this.api.read(async () => {
      const [d, c] = await Promise.all([dashboard(this.api), categoriesSummary(this.api)]);
      this.dash.set(d);
      this.catSummary.set(c);
    });
  }

  /** Enter in the search box: opens the item with exactly that code (GET /item-master/by-code/{code}). */
  findByCode(): void {
    const code = this.search().trim();
    if (!LIVE || !code) return;
    void this.api.run(async () => {
      const found = (await itemByCode(this.api, code)).item;
      if (!this.items().some((i) => i.id === found.id)) await this.reload(found.itemCode);
      this.clearFilters();
      this.selectedCode.set(found.itemCode);
      const at = this.filtered().findIndex((i) => i.code === found.itemCode);
      if (at >= 0) this.page.set(Math.floor(at / this.pageSize()) + 1);
      return `${found.itemCode} opened`;
    });
  }

  // ===== Stock Movements tab (GET /transactions?itemId=…, /transactions/{id}, POST /transactions/{id}/reverse) =====
  readonly txOpts = signal<TxOptions | null>(null);
  readonly txSum = signal<TxSummary | null>(null);
  readonly txPage = signal<TxPage | null>(null);
  readonly txType = signal('');
  readonly txStatus = signal('');
  readonly txPageNo = signal(1);
  readonly txPageSize = 15;
  readonly txSel = signal<TxDto | null>(null);
  txReason = '';
  readonly txPageCount = computed(() => Math.max(1, Math.ceil((this.txPage()?.total ?? 0) / this.txPageSize)));
  private txTurn = 0;
  // Read again when the item, the tab, a filter or the page changes
  private readonly txLoader = effect(() => {
    const s = this.selected();
    const open = this.detailTab() === 'movements';
    const type = this.txType();
    const status = this.txStatus();
    const page = this.txPageNo();
    if (!LIVE || !open || !s?.id) return;
    untracked(() => void this.loadMovements(s.id!, type, status, page));
  });
  private async loadMovements(itemId: string, type: string, status: string, page: number): Promise<void> {
    const turn = ++this.txTurn;
    await this.api.read(async () => {
      const [opts, sum, rows] = await Promise.all([
        this.txOpts() ?? txOptions(this.api),
        this.txSum() ?? txSummary(this.api),
        txList(this.api, { itemId, transactionType: type || undefined, status: status || undefined, page, pageSize: this.txPageSize })
      ]);
      if (turn !== this.txTurn) return;
      this.txOpts.set(opts);
      this.txSum.set(sum);
      this.txPage.set(rows);
    });
  }
  setTxFilter(which: 'type' | 'status', value: string): void {
    (which === 'type' ? this.txType : this.txStatus).set(value);
    this.txPageNo.set(1);
  }
  txGoTo(p: number): void { this.txPageNo.set(Math.min(Math.max(1, p), this.txPageCount())); }
  txPlace(t: TxDto): string {
    const from = [t.warehouseCode, t.binCode].filter(Boolean).join(' / ');
    const to = [t.toWarehouseCode, t.toBinCode].filter(Boolean).join(' / ');
    return to ? `${from} → ${to}` : from || '–';
  }
  canReverse(t: TxDto): boolean { return t.status !== 'Reversed' && t.transactionType !== 'Reversal'; }
  openTx(t: TxDto): void {
    this.txReason = '';
    void this.api.read(async () => this.txSel.set(await txGet(this.api, t.id)));
  }
  reverseTx(): void {
    const t = this.txSel();
    const reason = this.txReason.trim();
    if (!t) return;
    if (!reason) { this.toast.show('Enter a reason to reverse this movement'); return; }
    void this.api.run(async () => {
      const r = await txReverse(this.api, t.id, reason);
      this.txSel.set(null);
      this.txSum.set(null);
      await this.reload();
      const s = this.selected();
      if (s?.id) await this.loadMovements(s.id, this.txType(), this.txStatus(), this.txPageNo());
      return `${t.transactionNumber} reversed by ${r.transactionNumber}`;
    });
  }

  // ===== Edit a Categories / Units / Attributes / Item Groups entry (GET + PUT <tab>/{id}) =====
  readonly entryOpen = signal<{ key: MasterKey; id: string; title: string } | null>(null);
  entryForm: EntryForm | null = null;
  readonly entrySubmitted = signal(false);
  readonly entryOpts = signal<ListOptions | null>(null);
  readonly catOpts = signal<CategoryOptions | null>(null);
  readonly catAttrs = signal<CategoryAttr[]>([]);
  readonly catItems = signal<{ items: CategoryItem[]; total: number } | null>(null);
  catAttrChecked = new Set<string>();
  private catAttrStart = '';

  openEntry(key: MasterKey, e: MasterEntry): void {
    if (!LIVE || !e.id) return;
    const id = e.id;
    const singular = this.masterTabs.find((t) => t.key === key)?.singular ?? '';
    void this.api.read(async () => {
      const [form, opts] = await Promise.all([readEntry(this.api, key, id), this.entryOpts() ?? listOptions(this.api)]);
      this.entryOpts.set(opts);
      if (key === 'categories') {
        const [co, attrs, items] = await Promise.all([categoryOptions(this.api, id), categoryAttributes(this.api, id), categoryItems(this.api, id)]);
        this.catOpts.set(co);
        this.catAttrs.set(attrs);
        this.catItems.set(items);
        this.catAttrChecked = new Set(attrs.filter((a) => !a.allCategories).map((a) => a.id));
        this.catAttrStart = [...this.catAttrChecked].sort().join(',');
      }
      this.entryForm = form;
      this.entrySubmitted.set(false);
      this.entryOpen.set({ key, id, title: `Edit ${singular} – ${form.name}` });
    });
  }
  entryError(): string {
    const f = this.entryForm;
    const key = this.entryOpen()?.key;
    if (!f) return '';
    if (!f.name.trim()) return 'Name is required';
    if (key === 'uoms' && !f.code.trim()) return 'Code is required (the short unit shown on items, e.g. Nos)';
    if (key === 'uoms' && f.decimalPlaces !== null && (f.decimalPlaces < 0 || f.decimalPlaces > 6)) return 'Decimal places must be between 0 and 6';
    if (key === 'attributes' && f.dataType === 'Dropdown' && !f.options.trim()) return 'A Dropdown attribute needs at least one option';
    return '';
  }
  saveEntryForm(): void {
    const o = this.entryOpen();
    const f = this.entryForm;
    this.entrySubmitted.set(true);
    if (!o || !f || this.entryError()) return;
    void this.api.run(async () => {
      await saveEntry(this.api, o.key, o.id, f);
      const linked = [...this.catAttrChecked];
      if (o.key === 'categories' && linked.sort().join(',') !== this.catAttrStart) await setCategoryAttributes(this.api, o.id, linked);
      this.entryOpen.set(null);
      await this.reload();
      return `${f.name.trim()} saved`;
    });
  }
  toggleCatAttr(id: string): void {
    const s = new Set(this.catAttrChecked);
    if (s.has(id)) s.delete(id); else s.add(id);
    this.catAttrChecked = s;
  }
  appliesToAll(id: string): boolean { return this.catAttrs().some((a) => a.id === id && a.allCategories); }
  toggleEntryCategory(name: string): void {
    const f = this.entryForm;
    if (f) f.categories = f.categories.includes(name) ? f.categories.filter((c) => c !== name) : [...f.categories, name];
  }

  // ===== Import / export =====
  exportCsv(): void {
    const rows = this.filtered().map((i) => [i.code, i.name, i.category, i.group, i.uom, i.stock, i.reorderLevel, i.unitPrice, this.statusOf(i)]);
    downloadCsv('item-master', ['Item Code', 'Item Name', 'Category', 'Item Group', 'UoM', 'Current Stock', 'Reorder Level', 'Unit Price', 'Status'], rows);
    this.toast.show(`Exported ${num(rows.length)} items`);
  }
  importCsv(event: Event): void {
    readFileInput(event, (text) => {
      const codes = this.items().map((i) => i.code);
      const added: Item[] = [];
      for (const r of csvRecords(text)) {
        const name = r['item name'] || r['name'];
        if (!name) continue;
        const code = r['item code'] && !codes.includes(r['item code']) ? r['item code'] : nextId(codes, 'ITM-', 6);
        codes.push(code);
        const reorderLevel = Number(r['reorder level']) || 0;
        added.push({
          code, name, category: r['category'] || (LIVE ? this.masters.categories()[0]?.name ?? '' : 'Spares'), group: r['item group'] || '', uom: r['uom'] || 'Nos',
          stock: Number(r['current stock']) || 0, reserved: 0, onOrder: 0, reorderLevel, reorderQty: reorderLevel * 2, leadDays: 7,
          unitPrice: Number(r['unit price']) || 0, active: (r['status'] || '').toLowerCase() !== 'inactive', description: '',
          brand: '', model: '', specs: [], attributes: [], remarks: '', docs: []
        });
      }
      if (!added.length) { this.toast.show('No item rows found – expected columns Item Code, Item Name, Category, UoM, Current Stock'); return; }
      if (LIVE) {
        void this.api.run(async () => {
          const r = await this.api.each(added, (i) => saveItemMaster(this.api, i));
          this.clearFilters();
          await this.reload();
          return `Imported ${r.saved} item(s)${refusedNote(r)}`;
        });
        return;
      }
      this.items.update((list) => [...added, ...list]);
      this.clearFilters();
      this.toast.show(`Imported ${added.length} item(s)`);
    });
  }
}
