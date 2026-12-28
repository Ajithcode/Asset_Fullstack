import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Boxes, Building2, ChartColumn, ChevronDown, ChevronRight, CircleCheck, CircleX, Download, EllipsisVertical, FileInput, Folder,
  FolderOpen, Funnel, Gauge, ImageUp, Info, Layers, LayoutGrid, LucideAngularModule, Network, Package, Plus, Search, Settings, Store,
  TriangleAlert, Warehouse as WarehouseIcon, X
} from 'lucide-angular';
import { CartesianChart, ChartSeries, GaugeChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, nextId, num, sumBy } from '../../kit';
import { BINS, Bin, LocStatus, ROOT_NAME, STORES, STORE_TYPES, Store as StoreRec, WAREHOUSES, WAREHOUSE_TYPES, Warehouse } from './warehouse-store-bin.data';
import { InventoryApi, LIVE, detailOf, refusedNote } from '../../api/inventory-api';
import {
  BinDto, CapacityReportDto, HierarchyNodeDto, NEXT_WAREHOUSE, StoreDto, WarehouseTotals, addBin, addStore, capacityReport, fetchBin, fetchStore, fetchWarehouse,
  loadWarehouses, locationHierarchy, saveWarehouse, warehousePlaces, warehouseSummary
} from './warehouse-store-bin.api';

type TopTab = 'stores' | 'bins' | 'hierarchy' | 'capacity';
type DetailTab = 'details' | 'stores' | 'bins' | 'stock' | 'util';
type DrawerKind = 'warehouse' | 'store' | 'bin' | 'settings';
type NodeKind = 'root' | 'warehouse' | 'store' | 'bin';

interface TreeRow {
  kind: NodeKind;
  code: string;
  label: string;
  depth: number;
  hasChildren: boolean;
  open: boolean;
  warehouse: string;
}

interface StoreSummary {
  store: StoreRec;
  bins: number;
  items: number;
  capacity: number;
  util: number;
}

const ROOT = 'ROOT';

/** Stored warehouse images by code (api mode) */
function imagesOf(): Record<string, string> {
  return Object.fromEntries(WAREHOUSES.filter((w) => w.image).map((w) => [w.code, w.image!]));
}

/** Shown until the first warehouse is added */
const NO_WAREHOUSE: Warehouse = {
  code: '', name: 'No warehouse yet', location: '', type: '', inCharge: '', contact: '', capacityVolume: 0, capacityItems: 0, status: 'Active', belowReorder: 0, outOfStock: 0
};

@Component({
  selector: 'inv-warehouse-store-bin',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, GaugeChart],
  templateUrl: './warehouse-store-bin.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './warehouse-store-bin.css']
})
export class WarehouseStoreBinPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  private readonly prefs = this.api.settings?.warehouse;

  protected readonly I = {
    WarehouseIcon, LayoutGrid, Network, ChartColumn, FolderOpen, Folder, Search, Funnel, ChevronDown, ChevronRight, Store, Info, Boxes,
    Layers, TriangleAlert, CircleX, Gauge, Plus, FileInput, Download, Settings, EllipsisVertical, CircleCheck, X, ImageUp, Package, Building2
  };
  protected readonly crumbs = [{ label: 'Inventory', link: '/inventory' }, { label: 'Warehouse / Store / Bin' }];
  protected readonly rootName = ROOT_NAME;
  protected readonly warehouseTypes = WAREHOUSE_TYPES;
  protected readonly storeTypes = STORE_TYPES;
  protected readonly num = num;

  // ----- Page state -----
  protected readonly warehouses = signal<Warehouse[]>(WAREHOUSES.map((w) => ({ ...w })));
  protected readonly stores = signal<StoreRec[]>(STORES.map((s) => ({ ...s })));
  protected readonly bins = signal<Bin[]>(BINS.map((b) => ({ ...b })));

  protected readonly topTab = signal<TopTab>('stores');
  protected readonly detailTab = signal<DetailTab>('details');
  protected readonly selectedCode = signal(LIVE ? WAREHOUSES[0]?.code ?? '' : 'WH-01');
  protected readonly highlightBin = signal<string | null>(null);
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly images = signal<Record<string, string>>(imagesOf());

  // Utilization colour thresholds (Settings)
  protected readonly nearFull = signal(this.prefs?.nearFullPercent ?? 90);
  protected readonly healthy = signal(this.prefs?.healthyPercent ?? 60);

  // ----- Location hierarchy tree -----
  protected readonly treeSearch = signal('');
  protected readonly treeStatus = signal<'All' | LocStatus>('All');
  protected readonly filterOpen = signal(false);
  protected readonly expanded = signal<Set<string>>(new Set(LIVE ? [ROOT, WAREHOUSES[0]?.code ?? ''] : [ROOT, 'WH-01', 'ST-01', 'ST-02']));

  protected readonly treeRows = computed<TreeRow[]>(() => {
    const q = this.treeSearch().trim().toLowerCase();
    const status = this.treeStatus();
    const open = this.expanded();
    const searching = q.length > 0;
    const hit = (code: string, name: string) => !searching || `${code} ${name}`.toLowerCase().includes(q);
    const okStatus = (s: LocStatus) => status === 'All' || s === status;

    const rows: TreeRow[] = [];
    const whRows: TreeRow[][] = [];
    for (const w of this.warehouses()) {
      const whHit = hit(w.code, w.name);
      const storeBlocks: TreeRow[][] = [];
      for (const s of this.stores().filter((x) => x.warehouse === w.code)) {
        const sHit = whHit || hit(s.code, s.name);
        const binRows = this.bins()
          .filter((b) => b.store === s.code && okStatus(b.status) && (sHit || hit(b.code, b.name)))
          .map<TreeRow>((b) => ({ kind: 'bin', code: b.code, label: `${b.code} – ${b.name}`, depth: 3, hasChildren: false, open: false, warehouse: w.code }));
        if (!sHit && !binRows.length) continue;
        const sOpen = searching || open.has(s.code);
        storeBlocks.push([
          { kind: 'store', code: s.code, label: `${s.code} – ${s.name}`, depth: 2, hasChildren: binRows.length > 0, open: sOpen, warehouse: w.code },
          ...(sOpen ? binRows : [])
        ]);
      }
      if (!okStatus(w.status) || (!whHit && !storeBlocks.length)) continue;
      const wOpen = searching || open.has(w.code);
      whRows.push([
        { kind: 'warehouse', code: w.code, label: `${w.code} – ${w.name}`, depth: 1, hasChildren: storeBlocks.length > 0, open: wOpen, warehouse: w.code },
        ...(wOpen ? storeBlocks.flat() : [])
      ]);
    }
    const rootOpen = searching || open.has(ROOT);
    rows.push({ kind: 'root', code: ROOT, label: ROOT_NAME, depth: 0, hasChildren: whRows.length > 0, open: rootOpen, warehouse: '' });
    if (rootOpen) rows.push(...whRows.flat());
    return rows;
  });

  protected toggleNode(row: TreeRow, event?: Event): void {
    event?.stopPropagation();
    if (this.treeSearch().trim()) return; // everything is expanded while searching
    this.expanded.update((s) => {
      const next = new Set(s);
      if (next.has(row.code)) next.delete(row.code);
      else next.add(row.code);
      return next;
    });
  }

  protected selectNode(row: TreeRow): void {
    if (row.kind === 'root') return this.toggleNode(row);
    this.selectWarehouse(row.warehouse);
    this.highlightBin.set(row.kind === 'bin' ? row.code : null);
    if (row.kind === 'bin') this.detailTab.set('details');
    if (row.kind === 'store') this.detailTab.set('stores');
  }

  protected isSelectedNode(row: TreeRow): boolean {
    if (row.kind === 'warehouse') return row.code === this.selectedCode() && !this.highlightBin();
    if (row.kind === 'bin') return row.code === this.highlightBin();
    return false;
  }

  protected nodeIcon(kind: NodeKind) {
    return kind === 'root' || kind === 'warehouse' ? WarehouseIcon : kind === 'store' ? Store : Folder;
  }

  protected selectWarehouse(code: string): void {
    if (code !== this.selectedCode()) this.checked.set(new Set());
    this.selectedCode.set(code);
    this.expanded.update((s) => new Set(s).add(ROOT).add(code));
  }

  // ----- Selected warehouse -----
  protected readonly wh = computed(() => this.warehouses().find((w) => w.code === this.selectedCode()) ?? this.warehouses()[0] ?? NO_WAREHOUSE);
  protected readonly whStores = computed(() => this.stores().filter((s) => s.warehouse === this.wh().code));
  protected readonly whBins = computed(() => this.bins().filter((b) => b.warehouse === this.wh().code));
  protected readonly inStock = computed(() => sumBy(this.whBins(), (b) => b.itemCount) + (this.wh().unbinned ?? 0));
  protected readonly volumeUtil = computed(() => Math.round((sumBy(this.whBins(), (b) => b.volume) / (this.wh().capacityVolume || 1)) * 100));

  protected readonly kpis = computed<Kpi[]>(() => {
    const w = this.wh();
    return [
      // Total = items in bins plus the lines flagged below reorder / out of stock
      { label: 'Total Items', value: num(this.inStock() + w.belowReorder + w.outOfStock), icon: Package, tone: 'purple' },
      { label: 'In Stock', value: num(this.inStock()), icon: Layers, tone: 'green' },
      { label: 'Below Reorder', value: num(w.belowReorder), icon: TriangleAlert, tone: 'amber' },
      { label: 'Out of Stock', value: num(w.outOfStock), icon: CircleX, tone: 'red' },
      { label: 'Utilization', value: `${this.volumeUtil()}%`, icon: Gauge, tone: 'blue' }
    ];
  });

  protected readonly storeSummary = computed<StoreSummary[]>(() => {
    const live = this.livePlaces();
    if (LIVE && live) {
      return live.stores.map((s) => ({
        store: { id: s.id, code: s.code, name: s.name, warehouse: s.warehouseCode ?? this.wh().code, type: s.storeType ?? '', inCharge: s.inCharge ?? '', status: s.status as LocStatus },
        bins: s.binCount, items: s.stock.totalQuantity, capacity: s.utilization.capacityItems ?? 0, util: this.pct(s.utilization.itemUtilizationPercent)
      }));
    }
    return this.whStores().map((s) => {
      const bins = this.whBins().filter((b) => b.store === s.code);
      const items = sumBy(bins, (b) => b.itemCount);
      const capacity = sumBy(bins, (b) => b.capacity);
      return { store: s, bins: bins.length, items, capacity, util: capacity ? Math.round((items / capacity) * 100) : 0 };
    });
  });

  /** Bins tab of Warehouse Details: the service's list in api mode */
  protected readonly detailBins = computed<Bin[]>(() => {
    const live = this.livePlaces();
    if (!LIVE || !live) return this.whBins();
    return live.bins.map((b) => ({
      id: b.id, code: b.code, name: b.name ?? '', store: b.storeCode ?? '', warehouse: b.warehouseCode ?? this.wh().code, itemCount: b.currentItemCount,
      capacity: b.capacity ?? 0, volume: b.occupiedVolume, status: b.status as LocStatus
    }));
  });

  protected readonly binsByUtil = computed(() => [...this.whBins()].sort((a, b) => this.util(b) - this.util(a)));

  protected storeName(code: string): string {
    const s = this.stores().find((x) => x.code === code);
    return s ? `${s.code} – ${s.name}` : code;
  }

  protected warehouseName(code: string): string {
    const w = this.warehouses().find((x) => x.code === code);
    return w ? `${w.code} – ${w.name}` : code;
  }

  protected util(b: Bin): number {
    return b.capacity ? Math.round((b.itemCount / b.capacity) * 100) : 0;
  }

  protected utilClass(p: number): string {
    return p >= this.nearFull() ? 'u-full' : p >= this.healthy() ? 'u-good' : p >= 25 ? 'u-mid' : 'u-low';
  }

  // ----- Bin selection checkboxes -----
  protected readonly allChecked = computed(() => this.whBins().length > 0 && this.whBins().every((b) => this.checked().has(b.code)));

  protected toggleCheck(code: string): void {
    this.checked.update((s) => {
      const next = new Set(s);
      if (next.has(code)) next.delete(code);
      else next.add(code);
      return next;
    });
  }

  protected toggleAll(): void {
    this.checked.set(this.allChecked() ? new Set() : new Set(this.whBins().map((b) => b.code)));
  }

  // ----- Header kebab -----
  protected readonly whMenu = signal(false);

  /** Reads the warehouses, stores and bins again after a change */
  private async reload(): Promise<void> {
    await loadWarehouses(this.api);
    this.warehouses.set([...WAREHOUSES]);
    this.stores.set([...STORES]);
    this.bins.set([...BINS]);
    this.images.set(imagesOf());
    this.placesVersion.update((v) => v + 1);
    this.storeInfo.set(null);
    this.binInfo.set(null);
    void this.loadServerViews();
  }

  // ----- Service views (api mode): totals, hierarchy, capacity, the open warehouse's stores and bins -----
  /** Totals over every warehouse (GET warehouses/summary) */
  protected readonly totals = signal<WarehouseTotals | null>(null);
  /** Location Hierarchy tab (GET warehouses/hierarchy) */
  private readonly liveTree = signal<HierarchyNodeDto[] | null>(null);
  /** Capacity tab (GET warehouses/capacity) */
  protected readonly liveCapacity = signal<CapacityReportDto | null>(null);
  private readonly placesVersion = signal(0);
  /** Stores and bins of the open warehouse (GET warehouses/{id}/stores, /bins), re-read after a change */
  private readonly livePlaces = detailOf(this.api, () => {
    const id = this.wh().id;
    return { id: id ? `${id}#${this.placesVersion()}` : undefined };
  }, (key) => warehousePlaces(this.api, key.split('#')[0]), null as { stores: StoreDto[]; bins: BinDto[] } | null);
  /** Store / bin opened from the Warehouse Details tabs (GET stores/{id}, GET bins/{id}) */
  protected readonly storeInfo = signal<StoreDto | null>(null);
  protected readonly binInfo = signal<BinDto | null>(null);

  constructor() {
    if (!LIVE) return;
    void this.api.read(async () => this.totals.set(await warehouseSummary(this.api)));
    // Hierarchy and capacity are read when their tab is first opened
    effect(() => {
      const tab = this.topTab();
      untracked(() => {
        if (tab === 'hierarchy' && !this.liveTree()) void this.api.read(async () => this.liveTree.set(await locationHierarchy(this.api)));
        if (tab === 'capacity' && !this.liveCapacity()) void this.api.read(async () => this.liveCapacity.set(await capacityReport(this.api)));
      });
    });
  }

  /** Reads the totals again, and the hierarchy / capacity views that were already open */
  private async loadServerViews(): Promise<void> {
    await this.api.read(async () => {
      this.totals.set(await warehouseSummary(this.api));
      if (this.liveTree()) this.liveTree.set(await locationHierarchy(this.api));
      if (this.liveCapacity()) this.liveCapacity.set(await capacityReport(this.api));
    });
  }

  protected openStore(s: StoreRec): void {
    if (!LIVE || !s.id) return;
    void this.api.read(async () => this.storeInfo.set(await fetchStore(this.api, s.id!)));
  }

  protected showBin(b: Bin): void {
    this.highlightBin.set(b.code);
    if (!LIVE || !b.id) return;
    void this.api.read(async () => this.binInfo.set(await fetchBin(this.api, b.id!)));
  }

  protected pct(v: number | null | undefined): number {
    return Math.round(v ?? 0);
  }

  protected toggleWarehouseStatus(): void {
    if (LIVE) {
      const w = this.wh();
      if (!w.id) return;
      const status: LocStatus = w.status === 'Active' ? 'Inactive' : 'Active';
      this.whMenu.set(false);
      void this.api.run(async () => {
        await this.api.put(`warehouses/${w.id}/status`, { status });
        await this.reload();
        return `${w.code} marked ${status}`;
      });
      return;
    }
    const code = this.wh().code;
    const next: LocStatus = this.wh().status === 'Active' ? 'Inactive' : 'Active';
    this.warehouses.update((list) => list.map((w) => (w.code === code ? { ...w, status: next } : w)));
    this.whMenu.set(false);
    this.toast.show(`${code} marked ${next}`);
  }

  // ----- Change image -----
  protected onImage(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    if (!file.type.startsWith('image/')) {
      this.toast.show('Please choose an image file');
      return;
    }
    if (LIVE) {
      const w = this.wh();
      input.value = '';
      if (!w.id) return;
      void this.api.run(async () => {
        await saveWarehouse(this.api, { ...w, image: await this.api.upload(file) });
        await this.reload();
        return 'Warehouse image updated';
      });
      return;
    }
    const code = this.wh().code;
    const reader = new FileReader();
    reader.onload = () => {
      this.images.update((m) => ({ ...m, [code]: String(reader.result) }));
      this.toast.show('Warehouse image updated');
    };
    reader.readAsDataURL(file);
    input.value = '';
  }

  // ----- Bins tab (all warehouses) -----
  protected readonly binSearch = signal('');
  protected readonly binWh = signal('All');
  protected readonly binStatus = signal('All');
  protected readonly allBinsFiltered = computed(() => {
    const q = this.binSearch().trim().toLowerCase();
    return this.bins().filter(
      (b) =>
        (this.binWh() === 'All' || b.warehouse === this.binWh()) &&
        (this.binStatus() === 'All' || b.status === this.binStatus()) &&
        (!q || `${b.code} ${b.name} ${this.storeName(b.store)}`.toLowerCase().includes(q))
    );
  });

  protected openBin(b: Bin): void {
    this.selectWarehouse(b.warehouse);
    this.highlightBin.set(b.code);
    this.detailTab.set('details');
    this.topTab.set('stores');
  }

  // ----- Hierarchy & capacity tabs -----
  protected readonly hierarchy = computed(() => {
    const rows: { level: string; code: string; name: string; parent: string; depth: number; items: number; capacity: number; status: LocStatus; warehouse: string }[] = [];
    const tree = this.liveTree();
    if (LIVE && tree) {
      // The service's tree: bins can hang off a store or straight off the warehouse
      const walk = (n: HierarchyNodeDto, parent: string, depth: number, warehouse: string) => {
        rows.push({ level: n.type, code: n.code, name: n.name, parent, depth, items: n.itemsStored, capacity: n.utilization.capacityItems ?? 0, status: n.status as LocStatus, warehouse });
        n.children.forEach((c) => walk(c, n.code, n.type === 'Warehouse' && c.type === 'Bin' ? 2 : depth + 1, warehouse));
      };
      tree.forEach((w) => walk(w, ROOT_NAME, 0, w.code));
      return rows;
    }
    for (const w of this.warehouses()) {
      const wb = this.bins().filter((b) => b.warehouse === w.code);
      rows.push({ level: 'Warehouse', code: w.code, name: w.name, parent: ROOT_NAME, depth: 0, items: sumBy(wb, (b) => b.itemCount), capacity: sumBy(wb, (b) => b.capacity), status: w.status, warehouse: w.code });
      for (const s of this.stores().filter((x) => x.warehouse === w.code)) {
        const sb = wb.filter((b) => b.store === s.code);
        rows.push({ level: 'Store', code: s.code, name: s.name, parent: w.code, depth: 1, items: sumBy(sb, (b) => b.itemCount), capacity: sumBy(sb, (b) => b.capacity), status: s.status, warehouse: w.code });
        for (const b of sb) rows.push({ level: 'Bin', code: b.code, name: b.name, parent: s.code, depth: 2, items: b.itemCount, capacity: b.capacity, status: b.status, warehouse: w.code });
      }
    }
    return rows;
  });

  protected readonly capacityRows = computed(() => {
    const report = this.liveCapacity();
    if (LIVE && report) {
      return report.rows.filter((r) => r.level === 'Warehouse').map((r) => {
        const w = this.warehouses().find((x) => x.code === r.code) ?? { ...NO_WAREHOUSE, code: r.code, name: r.name, capacityVolume: r.utilization.capacityVolume ?? 0 };
        return {
          w, bins: this.bins().filter((b) => b.warehouse === r.code).length, items: r.utilization.itemsStored,
          volume: r.utilization.occupiedVolume, itemUtil: this.pct(r.utilization.itemUtilizationPercent), volUtil: this.pct(r.utilization.volumeUtilizationPercent)
        };
      });
    }
    return this.warehouses().map((w) => {
      const wb = this.bins().filter((b) => b.warehouse === w.code);
      const items = sumBy(wb, (b) => b.itemCount);
      const volume = sumBy(wb, (b) => b.volume);
      return { w, bins: wb.length, items, volume, itemUtil: w.capacityItems ? Math.round((items / w.capacityItems) * 100) : 0, volUtil: w.capacityVolume ? Math.round((volume / w.capacityVolume) * 100) : 0 };
    });
  });

  protected readonly capacityLabels = computed(() => this.capacityRows().map((r) => r.w.code));
  protected readonly capacitySeries = computed<ChartSeries[]>(() => [
    { name: 'Items in Bins', values: this.capacityRows().map((r) => r.items), color: RA_COLORS.purple, type: 'bar' },
    { name: 'Bin Capacity', values: this.warehouses().map((w) => sumBy(this.bins().filter((b) => b.warehouse === w.code), (b) => b.capacity)), color: RA_COLORS.lavender, type: 'bar' },
    { name: 'Volume Utilization %', values: this.capacityRows().map((r) => r.volUtil), color: RA_COLORS.green, type: 'line', axis: 'right' }
  ]);

  // ----- Add / edit drawers -----
  protected readonly addMenu = signal(false);
  protected readonly drawer = signal<DrawerKind | null>(null);
  protected readonly errors = signal<Record<string, string>>({});
  protected editingWh: string | null = null;

  protected whForm = this.blankWarehouse();
  protected storeForm = { name: '', warehouse: LIVE ? '' : 'WH-01', type: STORE_TYPES[0]!, inCharge: '' };
  protected binForm = { code: '', name: '', warehouse: LIVE ? '' : 'WH-01', store: '', itemCount: 0, capacity: null as number | null, volume: 0 };
  protected settingsForm = { nearFull: 90, healthy: 60 };

  protected readonly formStores = signal<StoreRec[]>([]);

  private blankWarehouse() {
    return { code: '', name: '', location: '', type: WAREHOUSE_TYPES[0]!, inCharge: '', contact: '', capacityVolume: null as number | null, capacityItems: null as number | null };
  }

  protected openDrawer(kind: DrawerKind): void {
    this.addMenu.set(false);
    this.whMenu.set(false);
    this.errors.set({});
    const wh = this.wh().code;
    if (kind === 'warehouse') {
      this.editingWh = null;
      this.whForm = { ...this.blankWarehouse(), code: LIVE ? NEXT_WAREHOUSE.code : nextId(this.warehouses().map((w) => w.code), 'WH-', 2) };
    } else if (kind === 'store') {
      this.storeForm = { name: '', warehouse: wh, type: STORE_TYPES[0]!, inCharge: '' };
    } else if (kind === 'bin') {
      this.binForm = { code: '', name: '', warehouse: wh, store: '', itemCount: 0, capacity: null, volume: 0 };
      this.onBinWarehouse();
    } else {
      this.settingsForm = { nearFull: this.nearFull(), healthy: this.healthy() };
    }
    this.drawer.set(kind);
  }

  /** Edit starts from the warehouse as saved now (GET warehouses/{id}). */
  protected editWarehouse(): void {
    const w = this.wh();
    if (LIVE && w.id) {
      void this.api.read(async () => {
        const d = await fetchWarehouse(this.api, w.id!);
        const fresh: Warehouse = {
          ...w, name: d.name, location: d.location ?? '', type: d.warehouseType ?? '', inCharge: d.inCharge ?? '', contact: d.contact ?? '',
          capacityVolume: d.capacityVolume ?? 0, capacityItems: d.capacityItems ?? 0, status: d.status as LocStatus
        };
        this.warehouses.update((list) => list.map((x) => (x.code === w.code ? fresh : x)));
        this.fillWarehouseForm(fresh);
      });
      return;
    }
    this.fillWarehouseForm(w);
  }

  private fillWarehouseForm(w: Warehouse): void {
    this.openDrawer('warehouse');
    this.editingWh = w.code;
    this.whForm = { code: w.code, name: w.name, location: w.location, type: w.type, inCharge: w.inCharge, contact: w.contact, capacityVolume: w.capacityVolume, capacityItems: w.capacityItems };
  }

  protected closeDrawer(): void {
    this.drawer.set(null);
  }

  protected onBinWarehouse(): void {
    const list = this.stores().filter((s) => s.warehouse === this.binForm.warehouse);
    this.formStores.set(list);
    if (!list.some((s) => s.code === this.binForm.store)) this.binForm.store = list[0]?.code ?? '';
    this.binForm.code = this.suggestBinCode(this.binForm.store);
  }

  /** Bins in a store share a letter (BIN-A01, BIN-A02…); a store without bins takes the next free letter */
  private suggestBinCode(store: string): string {
    if (!store) return '';
    const inStore = this.bins().filter((b) => b.store === store);
    if (inStore.length) {
      const prefix = inStore[0]!.code.replace(/\d+$/, '');
      return nextId(inStore.map((b) => b.code), prefix, 2);
    }
    const letters = this.bins().map((b) => b.code.charCodeAt(4)).filter((c) => c >= 65 && c <= 90);
    return `BIN-${String.fromCharCode(Math.min(90, Math.max(64, ...letters) + 1))}01`;
  }

  protected onBinStore(): void {
    this.binForm.code = this.suggestBinCode(this.binForm.store);
  }

  protected saveWarehouse(): void {
    const f = this.whForm;
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Warehouse name is required';
    if (!f.location.trim()) e['location'] = 'Location is required';
    if (!f.inCharge.trim()) e['inCharge'] = 'In-charge is required';
    if (!f.capacityVolume || f.capacityVolume <= 0) e['capacityVolume'] = 'Enter a capacity above 0';
    if (!f.capacityItems || f.capacityItems <= 0) e['capacityItems'] = 'Enter a capacity above 0';
    this.errors.set(e);
    if (Object.keys(e).length) return;

    const data = { name: f.name.trim(), location: f.location.trim(), type: f.type, inCharge: f.inCharge.trim(), contact: f.contact.trim(), capacityVolume: f.capacityVolume!, capacityItems: f.capacityItems! };
    if (LIVE) {
      const before = this.warehouses().find((w) => w.code === this.editingWh);
      void this.api.run(async () => {
        const { code } = await saveWarehouse(this.api, { ...before, code: f.code, ...data });
        await this.reload();
        this.selectWarehouse(code);
        this.closeDrawer();
        return before ? `${code} updated` : `Warehouse ${code} added`;
      });
      return;
    }
    if (this.editingWh) {
      const code = this.editingWh;
      this.warehouses.update((list) => list.map((w) => (w.code === code ? { ...w, ...data } : w)));
      this.toast.show(`${code} updated`);
    } else {
      this.warehouses.update((list) => [...list, { code: f.code, ...data, status: 'Active', belowReorder: 0, outOfStock: 0 }]);
      this.selectWarehouse(f.code);
      this.toast.show(`Warehouse ${f.code} added`);
    }
    this.closeDrawer();
  }

  protected saveStore(): void {
    const f = this.storeForm;
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Store name is required';
    if (!f.warehouse) e['warehouse'] = 'Select a warehouse';
    this.errors.set(e);
    if (Object.keys(e).length) return;
    if (LIVE) {
      const warehouse = this.warehouses().find((w) => w.code === f.warehouse);
      void this.api.run(async () => {
        const { code } = await addStore(this.api, warehouse?.id ?? '', { name: f.name.trim(), type: f.type, inCharge: f.inCharge.trim() });
        await this.reload();
        this.selectWarehouse(f.warehouse);
        this.expanded.update((s) => new Set(s).add(code));
        this.closeDrawer();
        return `Store ${code} added to ${f.warehouse}`;
      });
      return;
    }
    const code = nextId(this.stores().map((s) => s.code), 'ST-', 2);
    this.stores.update((list) => [...list, { code, name: f.name.trim(), warehouse: f.warehouse, type: f.type, inCharge: f.inCharge.trim() || '—', status: 'Active' }]);
    this.selectWarehouse(f.warehouse);
    this.expanded.update((s) => new Set(s).add(code));
    this.toast.show(`Store ${code} added to ${f.warehouse}`);
    this.closeDrawer();
  }

  protected saveBin(): void {
    const f = this.binForm;
    const e: Record<string, string> = {};
    const code = f.code.trim().toUpperCase();
    if (!code) e['code'] = 'Bin code is required';
    else if (this.bins().some((b) => b.code === code)) e['code'] = 'This bin code already exists';
    if (!f.name.trim()) e['name'] = 'Bin name is required';
    if (!f.store) e['store'] = 'Select a store (add one first if the warehouse has none)';
    if (!f.capacity || f.capacity <= 0) e['capacity'] = 'Enter a capacity above 0';
    else if ((f.itemCount ?? 0) > f.capacity) e['itemCount'] = 'Item count cannot exceed capacity';
    this.errors.set(e);
    if (Object.keys(e).length) return;
    if (LIVE) {
      const store = this.stores().find((s) => s.code === f.store);
      const warehouse = this.warehouses().find((w) => w.code === f.warehouse);
      void this.api.run(async () => {
        await addBin(this.api, warehouse?.id ?? '', store?.id ?? '', {
          code, name: f.name.trim(), store: f.store, warehouse: f.warehouse, itemCount: f.itemCount || 0, capacity: f.capacity!, volume: f.volume || 0, status: 'Active'
        });
        await this.reload();
        this.selectWarehouse(f.warehouse);
        this.expanded.update((s) => new Set(s).add(f.store));
        this.highlightBin.set(code);
        this.closeDrawer();
        return `Bin ${code} added`;
      });
      return;
    }
    this.bins.update((list) => [...list, { code, name: f.name.trim(), store: f.store, warehouse: f.warehouse, itemCount: f.itemCount || 0, capacity: f.capacity!, volume: f.volume || 0, status: 'Active' }]);
    this.selectWarehouse(f.warehouse);
    this.expanded.update((s) => new Set(s).add(f.store));
    this.highlightBin.set(code);
    this.toast.show(`Bin ${code} added`);
    this.closeDrawer();
  }

  protected saveSettings(): void {
    const f = this.settingsForm;
    const e: Record<string, string> = {};
    if (!(f.healthy > 0 && f.healthy < 100)) e['healthy'] = 'Enter a value between 1 and 99';
    if (!(f.nearFull > f.healthy && f.nearFull <= 100)) e['nearFull'] = 'Must be above the healthy threshold and at most 100';
    this.errors.set(e);
    if (Object.keys(e).length) return;
    this.healthy.set(f.healthy);
    this.nearFull.set(f.nearFull);
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.saveSettings({ warehouse: { healthyPercent: f.healthy, nearFullPercent: f.nearFull } });
        this.closeDrawer();
        return 'Settings saved';
      });
      return;
    }
    this.toast.show('Settings saved');
    this.closeDrawer();
  }

  // ----- Import / export (bins) -----
  private readonly csvHeaders = ['Bin Code', 'Bin Name', 'Store', 'Warehouse', 'Item Count', 'Capacity', 'Utilization %', 'Status'];

  protected exportCsv(): void {
    const rows = this.topTab() === 'bins' ? this.allBinsFiltered() : this.topTab() === 'stores' ? this.whBins() : this.bins();
    downloadCsv('warehouse-bins', this.csvHeaders, rows.map((b) => [b.code, b.name, b.store, b.warehouse, b.itemCount, b.capacity, this.util(b), b.status]));
  }

  protected importCsv(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      const lines = text.split(/\r?\n/).filter((l) => l.trim());
      const added: Bin[] = [];
      const known = new Set(this.bins().map((b) => b.code));
      for (const line of lines.slice(1)) {
        const [code, name, store, warehouse, items, capacity, , status] = line.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        const st = this.stores().find((s) => s.code === store);
        if (!code || !name || !st || known.has(code.toUpperCase())) continue;
        known.add(code.toUpperCase());
        added.push({ code: code.toUpperCase(), name, store: st.code, warehouse: warehouse || st.warehouse, itemCount: Number(items) || 0, capacity: Number(capacity) || 0, volume: 0, status: status === 'Inactive' ? 'Inactive' : 'Active' });
      }
      if (LIVE && added.length) {
        void this.api.run(async () => {
          const r = await this.api.each(added, (b) => {
            const store = this.stores().find((s) => s.code === b.store);
            return addBin(this.api, this.warehouses().find((w) => w.code === store?.warehouse)?.id ?? '', store?.id ?? '', b);
          });
          await this.reload();
          return `Imported ${r.saved} bin(s)${refusedNote(r)}`;
        });
        return;
      }
      this.bins.update((list) => [...list, ...added]);
      this.toast.show(added.length ? `Imported ${added.length} bin(s)` : 'No new bins found (columns: Bin Code, Bin Name, Store, Warehouse, Item Count, Capacity)');
    });
    input.value = '';
  }
}
