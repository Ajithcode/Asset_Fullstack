import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Bell, ChartColumn, CircleCheck, Copy, Download, EllipsisVertical, Eye, Layers, LucideAngularModule, Package, Pencil, Plus, Search,
  Settings, ShoppingCart, Trash2, TriangleAlert, X
} from 'lucide-angular';
import {
  CartesianChart, ChartSeries, Crumb, ITEM_CATALOG, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, catalogItem, downloadCsv, itemIcon, num
} from '../../kit';
import { METHODS, ReorderItem, ReorderMethod, ReorderStatus, STATUSES, WAREHOUSES, buildReorderItems, reorderStatus } from './minimum-reorder-level.data';
import { InventoryApi, LIVE } from '../../api/inventory-api';
import {
  LIVE_LEVELS, LIVE_PREFS, PR_STATUSES, PurchaseRequestDto, ReorderChartPointDto, ReorderSummaryDto, deletePurchaseRequest, downloadReorderExport, getLevel,
  getPurchaseRequest, importLevels, listPurchaseRequests, loadReorderLevels, reorderChart, reorderSuggestions, reorderSummary, saveLevel, setPurchaseRequestStatus,
  warehouseIdOf
} from './minimum-reorder-level.api';

type DrawerKind = 'add' | 'view' | 'settings' | 'requests';

interface LevelForm {
  min: number | null;
  reorder: number | null;
  max: number | null;
  reorderQty: number | null;
  leadTime: number | null;
  method: ReorderMethod;
}

interface AddForm extends LevelForm {
  code: string;
  warehouse: string;
  bin: string;
  stock: number | null;
}

const CSV_HEADERS = [
  'Item Code', 'Item Name', 'Specification', 'Category', 'Warehouse', 'Bin', 'Current Stock', 'Min. Level', 'Reorder Level', 'Max. Level',
  'Reorder Qty', 'Lead Time (Days)', 'Reorder Method', 'Status'
];

/** Minimal CSV line parser that understands quoted fields */
function parseCsvLine(line: string): string[] {
  const out: string[] = [];
  let cur = '';
  let quoted = false;
  for (let i = 0; i < line.length; i++) {
    const ch = line[i];
    if (quoted) {
      if (ch === '"' && line[i + 1] === '"') { cur += '"'; i++; }
      else if (ch === '"') quoted = false;
      else cur += ch;
    } else if (ch === '"') quoted = true;
    else if (ch === ',') { out.push(cur); cur = ''; }
    else cur += ch;
  }
  out.push(cur);
  return out.map((s) => s.trim());
}

/** Validates level fields; returns field → message */
function levelErrors(f: LevelForm): Record<string, string> {
  const e: Record<string, string> = {};
  const isNum = (v: number | null): v is number => v !== null && Number.isFinite(v) && v >= 0;
  if (!isNum(f.min)) e['min'] = 'Minimum level is required.';
  if (!isNum(f.reorder)) e['reorder'] = 'Reorder level is required.';
  if (!isNum(f.reorderQty) || f.reorderQty === 0) e['reorderQty'] = 'Reorder quantity must be greater than 0.';
  if (f.max !== null && !isNum(f.max)) e['max'] = 'Enter a valid number.';
  if (f.leadTime !== null && !isNum(f.leadTime)) e['leadTime'] = 'Enter a valid number.';
  if (!e['min'] && !e['reorder'] && f.min! > f.reorder!) e['reorder'] = 'Reorder level must be ≥ minimum level.';
  if (!e['reorder'] && !e['max'] && f.max !== null && f.reorder! > f.max) e['max'] = 'Maximum level must be ≥ reorder level.';
  return e;
}

@Component({
  selector: 'inv-minimum-reorder-level',
  standalone: true,
  imports: [DatePipe, FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart],
  templateUrl: './minimum-reorder-level.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './minimum-reorder-level.css']
})
export class MinimumReorderLevelPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  private readonly settingsCard = viewChild<ElementRef<HTMLElement>>('settingsCard');
  private readonly http = inject(HttpClient);
  protected readonly live = LIVE;

  // ---- api mode: figures the service works out ----
  /** GET minimum-reorder-level/summary */
  private readonly apiSummary = signal<ReorderSummaryDto | null>(null);
  /** GET minimum-reorder-level/suggestions, in the service's order (row ids) */
  private readonly apiSuggestionIds = signal<string[]>([]);
  /** GET minimum-reorder-level/chart for the list's filters and page */
  private readonly chartPoints = signal<ReorderChartPointDto[]>([]);
  /** Purchase Requests drawer (GET / PUT status / DELETE minimum-reorder-level/purchase-requests) */
  protected readonly requests = signal<PurchaseRequestDto[]>([]);
  protected readonly openRequest = signal<PurchaseRequestDto | null>(null);
  protected readonly prStatuses = PR_STATUSES;

  constructor() {
    if (!LIVE) return;
    void this.api.read(() => this.loadFigures());
    // The chart follows the list's filters and page
    effect(() => {
      const f = { search: this.search().trim(), warehouseCode: this.warehouseFilter(), status: this.statusFilter(), category: this.categoryFilter() };
      const page = Math.min(this.page(), this.pageCount());
      const size = this.pageSize();
      untracked(() => void this.api.read(async () => this.chartPoints.set(await reorderChart(this.api, f, page, size))));
    });
  }

  private async loadFigures(): Promise<void> {
    const [summary, suggestions] = await Promise.all([reorderSummary(this.api), reorderSuggestions(this.api)]);
    this.apiSummary.set(summary);
    this.apiSuggestionIds.set(suggestions.map((s) => s.id));
  }

  protected readonly icons = {
    Layers, Plus, Copy, Download, Settings, Package, Search, Eye, Pencil, EllipsisVertical, TriangleAlert, Bell, CircleCheck, ShoppingCart,
    ChartColumn, X, Trash2
  };
  protected readonly crumbs: Crumb[] = [{ label: 'Inventory', link: '/inventory' }, { label: 'Minimum / Reorder Level' }];
  protected readonly catalog = ITEM_CATALOG;
  protected readonly warehouses = WAREHOUSES;
  protected readonly statuses = STATUSES;
  protected readonly methods = METHODS;
  protected readonly itemIcon = itemIcon;
  protected readonly num = num;
  protected readonly statusOf = reorderStatus;

  protected readonly items = signal<ReorderItem[]>(LIVE ? [...LIVE_LEVELS] : buildReorderItems());

  protected readonly search = signal('');
  protected readonly warehouseFilter = signal('');
  protected readonly categoryFilter = signal('');
  protected readonly statusFilter = signal<'' | ReorderStatus>('');
  protected readonly page = signal(1);
  protected readonly pageSize = signal(LIVE ? LIVE_PREFS.rowsPerPage : 5);
  protected readonly checked = signal<Set<number>>(new Set());
  protected readonly menuFor = signal<number | null>(null);
  protected readonly selectedId = signal<number>(LIVE ? LIVE_LEVELS[0]?.id ?? 0 : 1);
  /** Items queued for the next purchase request */
  protected readonly basket = signal<Set<number>>(new Set());

  protected readonly drawer = signal<DrawerKind | null>(null);
  protected readonly viewing = signal<ReorderItem | null>(null);
  protected levelForm: LevelForm = this.toLevelForm(this.items()[0]);
  protected addForm: AddForm = this.emptyAddForm();
  protected prefs = LIVE ? { leadTime: LIVE_PREFS.defaultLeadTimeDays, method: LIVE_PREFS.defaultReorderMethod, pageSize: LIVE_PREFS.rowsPerPage }
    : { leadTime: 7, method: 'By Quantity' as ReorderMethod, pageSize: 5 };
  protected prefsForm = { ...this.prefs };
  protected readonly levelErrors = signal<Record<string, string>>({});
  protected readonly addErrors = signal<Record<string, string>>({});

  protected readonly categories = computed(() => [...new Set(this.items().map((i) => i.category))].sort());

  protected readonly counts = computed(() => {
    const c: Record<ReorderStatus, number> = { 'Below Minimum': 0, 'At Reorder Level': 0, Adequate: 0 };
    for (const r of this.items()) c[reorderStatus(r)]++;
    return c;
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    const s = this.apiSummary();
    // api mode: the service's counts (Overstock rows count as adequate here)
    const c = LIVE && s ? { 'Below Minimum': s.belowMinimum, 'At Reorder Level': s.atReorderLevel, Adequate: s.adequate + s.overstock } : this.counts();
    return [
      { label: 'Below Minimum Level', value: num(c['Below Minimum']), icon: TriangleAlert, tone: 'red' },
      { label: 'At Reorder Level', value: num(c['At Reorder Level']), icon: Bell, tone: 'amber' },
      { label: 'Adequate Stock', value: num(c.Adequate), icon: CircleCheck, tone: 'green' },
      { label: 'Total Items', value: num(LIVE && s ? s.total : this.items().length), icon: Package, tone: 'purple' }
    ];
  });

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const wh = this.warehouseFilter();
    const cat = this.categoryFilter();
    const st = this.statusFilter();
    return this.items().filter(
      (r) =>
        (!q || `${r.code} ${r.name} ${r.spec} ${r.category}`.toLowerCase().includes(q)) &&
        (!wh || r.warehouse === wh) &&
        (!cat || r.category === cat) &&
        (!st || reorderStatus(r) === st)
    );
  });

  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  protected readonly paged = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  protected readonly pageNumbers = computed(() => {
    const n = this.pageCount();
    const start = Math.max(1, Math.min(this.page() - 2, n - 4));
    return Array.from({ length: Math.min(5, n) }, (_, i) => start + i);
  });
  protected readonly allOnPageChecked = computed(() => this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.id)));

  protected readonly selected = computed(() => this.items().find((r) => r.id === this.selectedId()) ?? null);

  /** Items at or below their reorder level, below-minimum first (api mode: GET minimum-reorder-level/suggestions) */
  protected readonly suggestions = computed(() =>
    LIVE ? this.apiSuggestionIds().map((id) => this.items().find((r) => r.levelId === id)).filter((r): r is ReorderItem => !!r) : this.items()
      .filter((r) => reorderStatus(r) !== 'Adequate')
      .sort((a, b) => Number(reorderStatus(b) === 'Below Minimum') - Number(reorderStatus(a) === 'Below Minimum') || a.id - b.id)
  );
  /** Purchase request covers the basket, or every suggestion when the basket is empty */
  protected readonly prCount = computed(() => this.basket().size || this.suggestions().length);

  // Chart: the rows visible on the current page (at most 8)
  protected readonly chartRows = computed(() => this.paged().slice(0, 8));
  protected readonly chartLabels = computed(() => (LIVE ? this.chartPoints().slice(0, 8).map((p) => p.label) : this.chartRows().map((r) => r.code)));
  protected readonly chartSeries = computed<ChartSeries[]>(() => {
    if (LIVE) {
      const points = this.chartPoints().slice(0, 8);
      return [
        { name: 'Current Stock', type: 'bar', color: '#8b5cf6', values: points.map((p) => p.currentStock) },
        { name: 'Reorder Level', type: 'line', dashed: true, color: RA_COLORS.orange, values: points.map((p) => p.reorderLevel) },
        { name: 'Minimum Level', type: 'line', dashed: true, color: RA_COLORS.red, values: points.map((p) => p.minimumLevel) }
      ];
    }
    const rows = this.chartRows();
    return [
      { name: 'Current Stock', type: 'bar', color: '#8b5cf6', values: rows.map((r) => r.stock) },
      { name: 'Reorder Level', type: 'line', dashed: true, color: RA_COLORS.orange, values: rows.map((r) => r.reorder) },
      { name: 'Minimum Level', type: 'line', dashed: true, color: RA_COLORS.red, values: rows.map((r) => r.min) }
    ];
  });

  protected statusClass(r: ReorderItem): string {
    const s = reorderStatus(r);
    return s === 'Below Minimum' ? 'status status--red' : s === 'At Reorder Level' ? 'status status--amber' : 'status status--green';
  }

  protected statusIcon(r: ReorderItem) {
    const s = reorderStatus(r);
    return s === 'Below Minimum' ? TriangleAlert : s === 'At Reorder Level' ? Bell : CircleCheck;
  }

  // ===== Filters / paging / selection =====
  protected setFilter<T>(sig: { set(v: T): void }, value: T): void {
    sig.set(value);
    this.page.set(1);
  }

  protected goTo(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected toggleCheck(id: number): void {
    const s = new Set(this.checked());
    if (s.has(id)) s.delete(id);
    else s.add(id);
    this.checked.set(s);
  }

  protected toggleAll(): void {
    const s = new Set(this.checked());
    const all = this.allOnPageChecked();
    for (const r of this.paged()) {
      if (all) s.delete(r.id);
      else s.add(r.id);
    }
    this.checked.set(s);
  }

  protected select(r: ReorderItem): void {
    this.selectedId.set(r.id);
    this.levelForm = this.toLevelForm(r);
    this.levelErrors.set({});
  }

  protected edit(r: ReorderItem): void {
    this.select(r);
    this.menuFor.set(null);
    this.settingsCard()?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }

  // ===== Reorder settings =====
  /** Reads the levels again after a change, keeping (or moving) the selection */
  private async reload(pick?: (r: ReorderItem) => boolean): Promise<void> {
    await Promise.all([loadReorderLevels(this.api), this.loadFigures()]);
    this.items.set([...LIVE_LEVELS]);
    const next = (pick && LIVE_LEVELS.find(pick)) ?? this.selected() ?? LIVE_LEVELS[0];
    if (next) this.select(next);
  }

  private toLevelForm(r: ReorderItem | undefined): LevelForm {
    if (!r) return { min: null, reorder: null, max: null, reorderQty: null, leadTime: null, method: 'By Quantity' };
    return { min: r.min, reorder: r.reorder, max: r.max, reorderQty: r.reorderQty, leadTime: r.leadTime, method: r.method };
  }

  protected resetLevels(): void {
    const r = this.selected();
    if (r) this.select(r);
  }

  protected saveLevels(): void {
    const r = this.selected();
    if (!r) return;
    const e = levelErrors(this.levelForm);
    this.levelErrors.set(e);
    if (Object.keys(e).length) return;
    const f = this.levelForm;
    const updated: ReorderItem = { ...r, min: f.min!, reorder: f.reorder!, max: f.max, reorderQty: f.reorderQty!, leadTime: f.leadTime, method: f.method };
    if (LIVE) {
      void this.api.run(async () => {
        await saveLevel(this.api, r.itemId!, r.warehouseId!, r.binId || r.bin, updated, r.levelId);
        await this.reload();
        return `Reorder settings saved for ${r.code} — status: ${reorderStatus(updated)}.`;
      });
      return;
    }
    this.items.update((list) => list.map((x) => (x.id === r.id ? updated : x)));
    this.toast.show(`Reorder settings saved for ${r.code} — status: ${reorderStatus(updated)}.`);
  }

  // ===== Purchase request basket =====
  protected toggleBasket(r: ReorderItem): void {
    const s = new Set(this.basket());
    if (s.has(r.id)) {
      s.delete(r.id);
      this.toast.show(`${r.code} removed from the purchase request.`);
    } else {
      s.add(r.id);
      this.toast.show(`${r.code} added to the purchase request (${num(r.reorderQty)} qty).`);
    }
    this.basket.set(s);
    this.menuFor.set(null);
  }

  protected clearBasket(): void {
    this.basket.set(new Set());
  }

  protected createPr(): void {
    const n = this.prCount();
    if (!n) {
      this.toast.show('No items need reordering.');
      return;
    }
    const ids = this.basket().size ? this.basket() : new Set(this.suggestions().map((r) => r.id));
    if (LIVE) {
      // What is already on an open purchase request is not ordered twice
      const rows = this.items().filter((r) => ids.has(r.id) && !r.onRequest);
      if (!rows.length) return this.toast.show('These items are already on an open purchase request.');
      void this.api.run(async () => {
        const pr = await this.api.post<{ requestNumber: string; lineCount: number; totalQuantity: number }>('minimum-reorder-level/purchase-requests',
          { reorderLevelIds: rows.map((r) => r.levelId), quantities: Object.fromEntries(rows.map((r) => [r.levelId, r.reorderQty])) });
        this.basket.set(new Set());
        await this.reload();
        const left = ids.size - rows.length;
        return `Purchase request ${pr.requestNumber} created for ${pr.lineCount} item${pr.lineCount === 1 ? '' : 's'} (${num(pr.totalQuantity)} units)${left ? `; ${left} already on order` : ''}.`;
      });
      return;
    }
    const qty = this.items().filter((r) => ids.has(r.id)).reduce((t, r) => t + r.reorderQty, 0);
    this.toast.show(`Purchase request created for ${n} item${n === 1 ? '' : 's'} (${num(qty)} units).`);
    this.basket.set(new Set());
  }

  // ===== Row actions =====
  protected remove(r: ReorderItem): void {
    if (LIVE) {
      this.menuFor.set(null);
      void this.api.run(async () => {
        await this.api.delete(`minimum-reorder-level/${r.levelId}`);
        this.basket.update((s) => new Set([...s].filter((id) => id !== r.id)));
        await this.reload();
        return `Reorder level removed for ${r.code}.`;
      });
      return;
    }
    this.items.update((list) => list.filter((x) => x.id !== r.id));
    const b = new Set(this.basket());
    b.delete(r.id);
    this.basket.set(b);
    if (this.selectedId() === r.id && this.items().length) this.select(this.items()[0]);
    this.menuFor.set(null);
    this.toast.show(`Reorder level removed for ${r.code}.`);
  }

  // ===== Drawers =====
  private emptyAddForm(): AddForm {
    return { code: '', warehouse: LIVE ? WAREHOUSES[0] ?? '' : 'WH-01', bin: '', stock: null, min: null, reorder: null, max: null, reorderQty: null, leadTime: 7, method: 'By Quantity' };
  }

  protected openAdd(): void {
    this.addForm = { ...this.emptyAddForm(), leadTime: this.prefs.leadTime, method: this.prefs.method };
    this.addErrors.set({});
    this.drawer.set('add');
  }

  protected openView(r: ReorderItem): void {
    this.viewing.set(r);
    this.menuFor.set(null);
    this.drawer.set('view');
    // The row as saved now (GET minimum-reorder-level/{id})
    if (LIVE && r.levelId) {
      void this.api.read(async () => {
        const fresh = { ...(await getLevel(this.api, r.levelId!)), id: r.id };
        this.items.update((list) => list.map((x) => (x.id === r.id ? fresh : x)));
        if (this.viewing()?.id === r.id) this.viewing.set(fresh);
      });
    }
  }

  // ===== Purchase requests (api mode) =====
  protected openRequests(): void {
    this.openRequest.set(null);
    this.drawer.set('requests');
    void this.api.read(async () => this.requests.set(await listPurchaseRequests(this.api)));
  }

  /** GET .../purchase-requests/{id}: the request with its lines. */
  protected viewRequest(pr: PurchaseRequestDto): void {
    void this.api.read(async () => this.openRequest.set(await getPurchaseRequest(this.api, pr.id)));
  }

  /** PUT .../purchase-requests/{id}/status; closing a request frees its rows for a new one. */
  protected setRequestStatus(pr: PurchaseRequestDto, status: string): void {
    if (!status || status === pr.status) return;
    void this.api.run(async () => {
      const saved = await setPurchaseRequestStatus(this.api, pr.id, status);
      this.requests.update((list) => list.map((x) => (x.id === saved.id ? saved : x)));
      if (this.openRequest()?.id === saved.id) this.openRequest.set(saved);
      await this.reload();
      return `${saved.requestNumber} marked ${saved.status}.`;
    });
  }

  /** DELETE .../purchase-requests/{id}: only while it is still Requested. */
  protected removeRequest(pr: PurchaseRequestDto): void {
    void this.api.run(async () => {
      await deletePurchaseRequest(this.api, pr.id);
      this.requests.update((list) => list.filter((x) => x.id !== pr.id));
      if (this.openRequest()?.id === pr.id) this.openRequest.set(null);
      await this.reload();
      return `${pr.requestNumber} deleted.`;
    });
  }

  protected requestTone(status: string): string {
    return status === 'Received' ? 'green' : status === 'Cancelled' ? 'grey' : status === 'Requested' ? 'amber' : 'blue';
  }

  protected openSettings(): void {
    this.prefsForm = { ...this.prefs };
    this.drawer.set('settings');
  }

  protected close(): void {
    this.drawer.set(null);
  }

  protected saveAdd(): void {
    const f = this.addForm;
    const e = levelErrors(f);
    if (!f.code) e['code'] = 'Select an item.';
    if (f.stock === null || f.stock < 0) e['stock'] = 'Current stock is required.';
    if (!f.bin.trim()) e['bin'] = 'Bin is required.';
    this.addErrors.set(e);
    if (Object.keys(e).length) return;

    const cat = catalogItem(f.code)!;
    const levels = { stock: f.stock!, min: f.min!, reorder: f.reorder!, max: f.max, reorderQty: f.reorderQty!, leadTime: f.leadTime, method: f.method };
    const existing = this.items().find((r) => r.code === cat.code && r.warehouse === f.warehouse);
    if (LIVE) {
      void this.api.run(async () => {
        await saveLevel(this.api, cat.id!, warehouseIdOf(f.warehouse), f.bin.trim(), levels, existing?.levelId);
        await this.reload((r) => r.code === cat.code && r.warehouse === f.warehouse);
        this.close();
        return existing ? `Reorder level updated for ${cat.code} in ${f.warehouse}.` : `Reorder level set for ${cat.code} — ${reorderStatus(levels)}.`;
      });
      return;
    }
    if (existing) {
      this.items.update((list) => list.map((r) => (r.id === existing.id ? { ...r, ...levels, bin: f.bin.trim() } : r)));
      this.toast.show(`Reorder level updated for ${cat.code} in ${f.warehouse}.`);
    } else {
      const id = Math.max(0, ...this.items().map((r) => r.id)) + 1;
      const row: ReorderItem = { id, code: cat.code, iconCode: cat.code, name: cat.name, spec: cat.spec, category: cat.category, warehouse: f.warehouse, bin: f.bin.trim(), ...levels };
      this.items.update((list) => [row, ...list]);
      this.select(row);
      this.page.set(1);
      this.toast.show(`Reorder level set for ${cat.code} — ${reorderStatus(row)}.`);
    }
    this.close();
  }

  protected savePrefs(): void {
    if (this.prefsForm.leadTime === null || this.prefsForm.leadTime < 0) {
      this.toast.show('Enter a valid default lead time.');
      return;
    }
    this.prefs = { ...this.prefsForm };
    this.pageSize.set(Number(this.prefs.pageSize));
    this.page.set(1);
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.put('minimum-reorder-level/settings', {
          defaultLeadTimeDays: this.prefs.leadTime, defaultReorderMethod: this.prefs.method, rowsPerPage: Number(this.prefs.pageSize)
        });
        this.close();
        return 'Reorder settings saved.';
      });
      return;
    }
    this.toast.show('Reorder settings saved.');
    this.close();
  }

  // ===== Import / export =====
  protected exportCsv(): void {
    if (LIVE) {
      // The service's CSV with the list's filters (re-importable)
      void this.api.run(async () => {
        await downloadReorderExport(this.http, { search: this.search().trim(), warehouseCode: this.warehouseFilter(), status: this.statusFilter(), category: this.categoryFilter() });
        return 'Reorder levels exported.';
      });
      return;
    }
    downloadCsv(
      'reorder-levels',
      CSV_HEADERS,
      this.filtered().map((r) => [
        r.code, r.name, r.spec, r.category, r.warehouse, r.bin, r.stock, r.min, r.reorder, r.max ?? '', r.reorderQty, r.leadTime ?? '', r.method, reorderStatus(r)
      ])
    );
    this.toast.show(`Exported ${num(this.filtered().length)} items.`);
  }

  protected importCsv(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    file.text().then((text) => {
      const lines = text.split(/\r?\n/).filter((l) => l.trim());
      const head = parseCsvLine(lines[0] ?? '').map((h) => h.toLowerCase());
      const col = (name: string) => head.indexOf(name.toLowerCase());
      const need = ['Item Code', 'Warehouse', 'Current Stock', 'Min. Level', 'Reorder Level'];
      if (need.some((n) => col(n) < 0)) {
        this.toast.show(`Import failed: the file needs the columns ${need.join(', ')}.`);
        return;
      }
      const list = [...this.items()];
      let updated = 0;
      let added = 0;
      const read: ReorderItem[] = [];
      for (const line of lines.slice(1)) {
        const c = parseCsvLine(line);
        const get = (name: string) => (col(name) >= 0 ? c[col(name)] ?? '' : '');
        const numOr = (name: string, fallback: number | null) => (get(name) === '' || isNaN(Number(get(name))) ? fallback : Number(get(name)));
        const code = get('Item Code');
        const warehouse = get('Warehouse');
        if (!code || !warehouse) continue;
        const idx = list.findIndex((r) => r.code === code && r.warehouse === warehouse);
        const base = idx >= 0 ? list[idx] : null;
        const tpl = catalogItem(code);
        const row: ReorderItem = {
          id: base?.id ?? Math.max(0, ...list.map((r) => r.id)) + 1,
          code,
          iconCode: base?.iconCode ?? code,
          name: get('Item Name') || base?.name || tpl?.name || code,
          spec: get('Specification') || base?.spec || tpl?.spec || '',
          category: get('Category') || base?.category || tpl?.category || 'Uncategorised',
          warehouse,
          bin: get('Bin') || base?.bin || '',
          stock: numOr('Current Stock', base?.stock ?? 0)!,
          min: numOr('Min. Level', base?.min ?? 0)!,
          reorder: numOr('Reorder Level', base?.reorder ?? 0)!,
          max: numOr('Max. Level', base?.max ?? null),
          reorderQty: numOr('Reorder Qty', base?.reorderQty ?? 0)!,
          leadTime: numOr('Lead Time (Days)', base?.leadTime ?? null),
          method: (METHODS as string[]).includes(get('Reorder Method')) ? (get('Reorder Method') as ReorderMethod) : base?.method ?? 'By Quantity'
        };
        read.push(row);
        if (idx >= 0) { list[idx] = row; updated++; }
        else { list.unshift(row); added++; }
      }
      if (LIVE) {
        void this.api.run(async () => {
          const message = await importLevels(this.api, read);
          await this.reload();
          this.page.set(1);
          return message;
        });
        return;
      }
      this.items.set(list);
      this.page.set(1);
      this.toast.show(`Imported: ${updated} updated, ${added} added.`);
    });
  }
}
