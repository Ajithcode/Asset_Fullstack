import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Bell, CalendarCheck, CalendarClock, CalendarDays, ChartColumn, CircleAlert, Clock, Download, EllipsisVertical, Eye, Info,
  Layers, LucideAngularModule, LucideIconData, Pencil, Plus, Search, Settings, Trash2, TriangleAlert, Undo2, X
} from 'lucide-angular';
import {
  CartesianChart, ChartSeries, ChartSlice, Crumb, DonutChart, ITEM_CATALOG, Kpi, MkKpis, MkPageHead, MkToast, Toast, catalogItem,
  dateLabel, downloadCsv, itemIcon, num
} from '../../kit';
import {
  BUCKET_COLORS, Bucket, CATEGORIES, CATEGORY_COLORS, DEFAULT_THRESHOLDS, ExpiryCategory, ExpiryItem, Thresholds, WAREHOUSES,
  buildExpiryItems, daysLeft, expiryCategoryOf, parseIso
} from './expiry-management.data';
import { InventoryApi, LIVE, refusedNote } from '../../api/inventory-api';
import {
  ExpiryAlertDto, ExpirySummaryDto, LIVE_ITEMS, LIVE_SETTINGS, actOnExpiry, downloadExpiryExport, expiryAlerts, expiryFormOptions, expirySummary, getExpiry,
  deleteExpiry, loadExpiryItems, saveExpiry, saveTableSettings, saveThresholds
} from './expiry-management.api';

type StatusFilter = '' | 'Expired' | 'Expiring' | 'Valid' | 'Disposed' | 'Returned';
type DrawerKind = 'record' | 'alerts' | 'settings' | 'view' | 'edit';

interface ItemForm {
  code: string;
  batch: string;
  expiry: string;
  qty: number | null;
  warehouse: string;
  bin: string;
}

interface Alert {
  bucket: Bucket;
  tone: 'red' | 'amber' | 'purple';
  icon: LucideIconData;
  text: string;
}

const EMPTY_FORM: ItemForm = { code: '', batch: '', expiry: '', qty: null, warehouse: 'WH-01', bin: '' };

@Component({
  selector: 'inv-expiry-management',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, DonutChart],
  templateUrl: './expiry-management.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './expiry-management.css']
})
export class ExpiryManagementPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  private readonly tableCard = viewChild<ElementRef<HTMLElement>>('tableCard');
  private readonly http = inject(HttpClient);
  protected readonly live = LIVE;

  /** GET expiry-management/summary and /alerts (api mode) */
  private readonly apiSummary = signal<ExpirySummaryDto | null>(null);
  protected readonly lotAlerts = signal<ExpiryAlertDto[]>([]);
  /** Suggestions on the Record / Edit form from GET expiry-management/form-options */
  protected readonly batchOptions = signal<string[]>([]);
  protected readonly binOptions = signal<string[]>([]);

  constructor() {
    if (LIVE) void this.api.read(() => this.loadFigures());
  }

  /** KPI counts and lot alerts as the service works them out. */
  private async loadFigures(): Promise<void> {
    const [summary, alerts] = await Promise.all([expirySummary(this.api), expiryAlerts(this.api)]);
    this.apiSummary.set(summary);
    this.lotAlerts.set(alerts);
  }

  /** Batches of the picked item and bins of the picked warehouse (api mode). */
  protected loadFormOptions(): void {
    if (!LIVE) return;
    const { code, warehouse } = this.form;
    void this.api.read(async () => {
      const o = await expiryFormOptions(this.api, code, warehouse);
      if (code !== this.form.code || warehouse !== this.form.warehouse) return;
      // Batch labels read "LOT-2026-001 (expires 01 Jan 2027)": the number is what the form takes
      this.batchOptions.set(o.batches.map((b) => b.label.split(' (')[0]));
      this.binOptions.set(o.bins.map((b) => b.label));
    });
  }

  /** Opens a lot from the alert list. */
  protected openAlert(a: ExpiryAlertDto): void {
    const row = this.items().find((r) => r.dbId === a.id);
    if (row) this.openView(row);
  }

  protected readonly icons = {
    CalendarDays, Plus, Bell, Download, Settings, Layers, Search, Eye, Pencil, EllipsisVertical, ChartColumn, X, Trash2, Undo2,
    CircleAlert, TriangleAlert, Info
  };
  protected readonly crumbs: Crumb[] = [{ label: 'Inventory', link: '/inventory' }, { label: 'Expiry Management' }];
  protected readonly catalog = ITEM_CATALOG;
  protected readonly categories = CATEGORIES;
  protected readonly warehouses = WAREHOUSES;
  protected readonly itemIcon = itemIcon;
  protected readonly num = num;

  protected readonly items = signal<ExpiryItem[]>(LIVE ? [...LIVE_ITEMS] : buildExpiryItems());
  protected readonly thresholds = signal<Thresholds>({ ...DEFAULT_THRESHOLDS });

  // Filters and paging
  protected readonly search = signal('');
  protected readonly warehouseFilter = signal('');
  protected readonly categoryFilter = signal<'' | ExpiryCategory>('');
  protected readonly periodFilter = signal<'' | Bucket>('');
  protected readonly statusFilter = signal<StatusFilter>('');
  protected readonly page = signal(1);
  protected readonly pageSize = signal(LIVE_SETTINGS.pageSize);
  protected readonly selected = signal<Set<number>>(new Set());
  protected readonly menuFor = signal<number | null>(null);

  // Drawers
  protected readonly drawer = signal<DrawerKind | null>(null);
  protected readonly current = signal<ExpiryItem | null>(null);
  protected form: ItemForm = { ...EMPTY_FORM };
  protected alertForm: Thresholds & { email: boolean } = { ...DEFAULT_THRESHOLDS, email: LIVE_SETTINGS.email };
  protected settingsForm = { pageSize: 5, hideClosed: false };
  protected readonly hideClosed = signal(LIVE_SETTINGS.hideClosed);
  protected readonly errors = signal<Record<string, string>>({});

  protected readonly active = computed(() => this.items().filter((i) => i.state === 'Active'));

  protected readonly counts = computed(() => {
    const c: Record<Bucket, number> = { expired: 0, soon: 0, mid: 0, valid: 0 };
    for (const row of this.active()) c[this.bucketOf(row)]++;
    return c;
  });

  protected readonly periodLabels = computed<Record<Bucket, string>>(() => {
    const t = this.thresholds();
    return { expired: 'Expired', soon: `≤ ${t.warning} Days`, mid: `${t.warning + 1} – ${t.notice} Days`, valid: `> ${t.notice} Days` };
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    const s = this.apiSummary();
    // api mode: the service's counts (Expiring Soon covers 0 – warning days, Upcoming up to the notice days)
    const c = LIVE && s ? { expired: s.expired, soon: s.expiringSoon, mid: s.upcoming, valid: s.valid } : this.counts();
    const t = this.thresholds();
    return [
      { label: 'Total Expiry Items', value: num(LIVE && s ? s.expired + s.expiringSoon + s.upcoming + s.valid : this.active().length), icon: CalendarDays, tone: 'green' },
      { label: 'Expired Items', value: num(c.expired), icon: TriangleAlert, tone: 'red' },
      { label: `Expiring in ${t.warning} Days`, value: num(c.soon), icon: Clock, tone: 'amber' },
      { label: `Expiring in ${t.warning + 1} – ${t.notice} Days`, value: num(c.mid), icon: CalendarClock, tone: 'purple' },
      { label: `Expiring in > ${t.notice} Days`, value: num(c.valid), icon: CalendarCheck, tone: 'green' }
    ];
  });

  // One stacked series per bucket so each column gets its own colour
  protected readonly trendLabels = computed(() => {
    const l = this.periodLabels();
    return [l.expired, l.soon, l.mid, l.valid];
  });
  protected readonly trendSeries = computed<ChartSeries[]>(() => {
    const c = this.counts();
    const buckets: Bucket[] = ['expired', 'soon', 'mid', 'valid'];
    return buckets.map((b, i) => ({
      name: this.periodLabels()[b],
      color: BUCKET_COLORS[b],
      type: 'bar',
      values: buckets.map((_, k) => (k === i ? c[b] : 0))
    }));
  });

  protected readonly categorySlices = computed<ChartSlice[]>(() =>
    CATEGORIES.map((c) => ({ name: c, color: CATEGORY_COLORS[c], value: this.active().filter((i) => i.category === c).length }))
  );

  protected readonly alerts = computed<Alert[]>(() => {
    const c = this.counts();
    const t = this.thresholds();
    const list: Alert[] = [
      { bucket: 'expired', tone: 'red', icon: CircleAlert, text: `${num(c.expired)} items have expired.` },
      { bucket: 'soon', tone: 'amber', icon: TriangleAlert, text: `${num(c.soon)} items are expiring within ${t.warning} days.` },
      { bucket: 'mid', tone: 'purple', icon: Info, text: `${num(c.mid)} items are expiring within ${t.warning + 1} – ${t.notice} days.` }
    ];
    return list.filter((a) => c[a.bucket] > 0);
  });

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const wh = this.warehouseFilter();
    const cat = this.categoryFilter();
    const period = this.periodFilter();
    const status = this.statusFilter();
    const hide = this.hideClosed();
    return this.items().filter((r) => {
      if (hide && r.state !== 'Active') return false;
      if (q && !`${r.code} ${r.name} ${r.spec} ${r.batch}`.toLowerCase().includes(q)) return false;
      if (wh && r.warehouse !== wh) return false;
      if (cat && r.category !== cat) return false;
      if (period && (r.state !== 'Active' || this.bucketOf(r) !== period)) return false;
      if (status) {
        if (status === 'Disposed' || status === 'Returned') return r.state === status;
        if (r.state !== 'Active') return false;
        const b = this.bucketOf(r);
        if (status === 'Expired') return b === 'expired';
        if (status === 'Expiring') return b === 'soon' || b === 'mid';
        return b === 'valid';
      }
      return true;
    });
  });

  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  protected readonly paged = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  /** Up to five page numbers around the current page */
  protected readonly pageNumbers = computed(() => {
    const n = this.pageCount();
    const start = Math.max(1, Math.min(this.page() - 2, n - 4));
    return Array.from({ length: Math.min(5, n) }, (_, i) => start + i);
  });
  protected readonly allOnPageSelected = computed(() => this.paged().length > 0 && this.paged().every((r) => this.selected().has(r.id)));

  // ===== Row helpers =====
  protected bucketOf(row: ExpiryItem): Bucket {
    const d = daysLeft(row.expiry);
    const t = this.thresholds();
    if (d < 0) return 'expired';
    if (d <= t.warning) return 'soon';
    if (d <= t.notice) return 'mid';
    return 'valid';
  }

  protected statusLabel(row: ExpiryItem): string {
    if (row.state === 'Disposed') return 'Disposed';
    if (row.state === 'Returned') return 'Returned to Supplier';
    const t = this.thresholds();
    switch (this.bucketOf(row)) {
      case 'expired':
        return 'Expired';
      case 'soon':
        return daysLeft(row.expiry) <= t.critical ? `Expiring (${t.critical} Days)` : `Expiring (${t.warning} Days)`;
      case 'mid':
        return `Expiring (${t.warning + 1}–${t.notice} Days)`;
      default:
        return `Valid (> ${t.notice} Days)`;
    }
  }

  protected statusClass(row: ExpiryItem): string {
    return row.state === 'Active' ? `st st--${this.bucketOf(row)}` : 'st st--closed';
  }

  protected dateText(iso: string): string {
    return dateLabel(parseIso(iso));
  }

  // ===== Filters / paging / selection =====
  protected setFilter<T>(sig: { set(v: T): void }, value: T): void {
    sig.set(value);
    this.page.set(1);
  }

  protected goTo(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected toggle(id: number): void {
    const s = new Set(this.selected());
    if (s.has(id)) s.delete(id);
    else s.add(id);
    this.selected.set(s);
  }

  protected clearSelection(): void {
    this.selected.set(new Set());
  }

  protected toggleAll(): void {
    const s = new Set(this.selected());
    const all = this.allOnPageSelected();
    for (const r of this.paged()) {
      if (all) s.delete(r.id);
      else s.add(r.id);
    }
    this.selected.set(s);
  }

  /** "View" on an alert: filter the table to that bucket and bring it into view */
  protected showBucket(bucket: Bucket): void {
    this.statusFilter.set('');
    this.setFilter(this.periodFilter, bucket);
    this.tableCard()?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  private async reload(): Promise<void> {
    await Promise.all([loadExpiryItems(this.api), this.loadFigures()]);
    this.items.set([...LIVE_ITEMS]);
  }

  // ===== Row actions =====
  protected setState(rows: ExpiryItem[], state: 'Disposed' | 'Returned'): void {
    const ids = new Set(rows.filter((r) => r.state === 'Active').map((r) => r.id));
    this.menuFor.set(null);
    if (!ids.size) {
      this.toast.show('Only active items can be disposed or returned.');
      return;
    }
    if (LIVE) {
      const chosen = rows.filter((r) => ids.has(r.id));
      void this.api.run(async () => {
        const r = await this.api.each(chosen, (x) => actOnExpiry(this.api, x.dbId!, state === 'Disposed' ? 'Dispose' : 'Return'));
        await this.reload();
        this.selected.set(new Set());
        if (!r.saved) return r.why;
        return `${chosen.length === 1 ? chosen[0].batch : `${r.saved} items`} ${state === 'Disposed' ? 'marked as disposed' : 'returned to supplier'}${refusedNote(r) || '.'}`;
      });
      return;
    }
    this.items.update((list) => list.map((r) => (ids.has(r.id) ? { ...r, state } : r)));
    this.selected.set(new Set());
    const what = ids.size === 1 ? rows.find((r) => ids.has(r.id))!.batch : `${ids.size} items`;
    this.toast.show(state === 'Disposed' ? `${what} marked as disposed.` : `${what} returned to supplier.`);
  }

  protected restore(row: ExpiryItem): void {
    if (LIVE) {
      this.menuFor.set(null);
      void this.api.run(async () => {
        await actOnExpiry(this.api, row.dbId!, 'Reopen');
        await this.reload();
        return `${row.batch} restored to active stock.`;
      });
      return;
    }
    this.items.update((list) => list.map((r) => (r.id === row.id ? { ...r, state: 'Active' } : r)));
    this.menuFor.set(null);
    this.toast.show(`${row.batch} restored to active stock.`);
  }

  /** Row whose Delete is waiting for confirmation (the row menu shows Confirm delete / Keep). */
  protected readonly deleteFor = signal<number | null>(null);

  /**
   * DELETE expiry-management/{id}. The service refuses (409) a batch that was disposed / returned with stock entries:
   * it stays for the audit trail and the message says so.
   */
  protected remove(row: ExpiryItem): void {
    this.menuFor.set(null);
    this.deleteFor.set(null);
    if (LIVE) {
      void this.api.run(async () => {
        await deleteExpiry(this.api, row.dbId!);
        await this.reload();
        this.selected.update((s) => {
          const next = new Set(s);
          next.delete(row.id);
          return next;
        });
        return `${row.batch} deleted.`;
      });
      return;
    }
    this.items.update((list) => list.filter((r) => r.id !== row.id));
    this.toast.show(`${row.batch} deleted.`);
  }

  protected bulk(state: 'Disposed' | 'Returned'): void {
    const ids = this.selected();
    this.setState(this.items().filter((r) => ids.has(r.id)), state);
  }

  // ===== Drawers =====
  protected openRecord(): void {
    this.form = { ...EMPTY_FORM, warehouse: LIVE ? WAREHOUSES[0] ?? '' : EMPTY_FORM.warehouse };
    this.errors.set({});
    this.current.set(null);
    this.drawer.set('record');
    this.loadFormOptions();
  }

  protected openView(row: ExpiryItem): void {
    this.current.set(row);
    this.menuFor.set(null);
    this.drawer.set('view');
    // The lot as saved now (GET expiry-management/{id})
    if (LIVE && row.dbId) void this.api.read(async () => this.useFresh(await getExpiry(this.api, row)));
  }

  /** Puts a freshly read lot in the table and the open drawer. */
  private useFresh(fresh: ExpiryItem): void {
    this.items.update((list) => list.map((r) => (r.dbId === fresh.dbId ? fresh : r)));
    if (this.current()?.dbId === fresh.dbId) this.current.set(fresh);
  }

  protected openEdit(row: ExpiryItem): void {
    if (LIVE && row.dbId && this.drawer() !== 'edit') {
      // Edit starts from the lot as saved now (GET expiry-management/{id})
      this.menuFor.set(null);
      void this.api.read(async () => {
        const fresh = await getExpiry(this.api, row);
        this.useFresh(fresh);
        this.fillEdit(fresh);
      });
      return;
    }
    this.fillEdit(row);
  }

  private fillEdit(row: ExpiryItem): void {
    this.current.set(row);
    this.form = { code: row.code, batch: row.batch, expiry: row.expiry, qty: row.qty, warehouse: row.warehouse, bin: row.bin };
    this.errors.set({});
    this.menuFor.set(null);
    this.drawer.set('edit');
    this.loadFormOptions();
  }

  protected openAlerts(): void {
    this.alertForm = { ...this.thresholds(), email: this.alertForm.email };
    this.errors.set({});
    this.drawer.set('alerts');
  }

  protected openSettings(): void {
    this.settingsForm = { pageSize: this.pageSize(), hideClosed: this.hideClosed() };
    this.drawer.set('settings');
  }

  protected close(): void {
    this.drawer.set(null);
  }

  /** Cancel inside a form drawer: restore the values the drawer opened with */
  protected resetForm(): void {
    const row = this.current();
    if (this.drawer() === 'edit' && row) this.openEdit(row);
    else if (this.drawer() === 'alerts') this.openAlerts();
    else if (this.drawer() === 'settings') this.openSettings();
    else this.openRecord();
  }

  protected saveItem(): void {
    const f = this.form;
    const e: Record<string, string> = {};
    if (!f.code) e['code'] = 'Select an item.';
    if (!f.batch.trim()) e['batch'] = 'Batch / lot number is required.';
    if (!f.expiry) e['expiry'] = 'Expiry date is required.';
    if (f.qty === null || f.qty <= 0) e['qty'] = 'Enter a quantity greater than 0.';
    if (!f.warehouse) e['warehouse'] = 'Select a warehouse.';
    if (!f.bin.trim()) e['bin'] = 'Bin is required.';
    this.errors.set(e);
    if (Object.keys(e).length) return;

    const item = catalogItem(f.code)!;
    const base = {
      code: item.code, name: item.name, spec: item.spec, category: expiryCategoryOf(item.category), batch: f.batch.trim(), expiry: f.expiry,
      qty: f.qty ?? 0, warehouse: f.warehouse, bin: f.bin.trim()
    };
    const editing = this.drawer() === 'edit' ? this.current() : null;
    if (LIVE) {
      void this.api.run(async () => {
        await saveExpiry(this.api, editing?.dbId, base);
        await this.reload();
        if (!editing) this.page.set(1);
        this.close();
        return editing ? `${base.batch} updated.` : `Expiry recorded for ${item.name} (${base.batch}).`;
      });
      return;
    }
    if (editing) {
      this.items.update((list) => list.map((r) => (r.id === editing.id ? { ...r, ...base } : r)));
      this.toast.show(`${base.batch} updated.`);
    } else {
      const id = Math.max(0, ...this.items().map((r) => r.id)) + 1;
      this.items.update((list) => [{ ...base, id, state: 'Active' }, ...list]);
      this.page.set(1);
      this.toast.show(`Expiry recorded for ${item.name} (${base.batch}).`);
    }
    this.close();
  }

  protected saveAlerts(): void {
    const f = this.alertForm;
    const e: Record<string, string> = {};
    const whole = (v: number | null) => v !== null && Number.isInteger(v) && v > 0;
    if (!whole(f.critical)) e['critical'] = 'Enter a whole number of days.';
    if (!whole(f.warning)) e['warning'] = 'Enter a whole number of days.';
    if (!whole(f.notice)) e['notice'] = 'Enter a whole number of days.';
    if (!e['critical'] && !e['warning'] && f.critical > f.warning) e['critical'] = 'Critical must not exceed the warning threshold.';
    if (!e['warning'] && !e['notice'] && f.warning >= f.notice) e['notice'] = 'Must be greater than the warning threshold.';
    this.errors.set(e);
    if (Object.keys(e).length) return;
    if (LIVE) {
      void this.api.run(async () => {
        await saveThresholds(this.api, f, f.email);
        this.thresholds.set({ critical: f.critical, warning: f.warning, notice: f.notice });
        this.close();
        return `Alert thresholds saved: ${f.critical} / ${f.warning} / ${f.notice} days.`;
      });
      return;
    }
    this.thresholds.set({ critical: f.critical, warning: f.warning, notice: f.notice });
    this.toast.show(`Alert thresholds saved: ${f.critical} / ${f.warning} / ${f.notice} days.`);
    this.close();
  }

  protected saveSettings(): void {
    if (LIVE) {
      const s = { pageSize: Number(this.settingsForm.pageSize), hideClosed: this.settingsForm.hideClosed };
      void this.api.run(async () => {
        await saveTableSettings(this.api, s.pageSize, s.hideClosed);
        await this.reload();
        this.pageSize.set(s.pageSize);
        this.hideClosed.set(s.hideClosed);
        this.page.set(1);
        this.close();
        return 'Expiry settings saved.';
      });
      return;
    }
    this.pageSize.set(Number(this.settingsForm.pageSize));
    this.hideClosed.set(this.settingsForm.hideClosed);
    this.page.set(1);
    this.toast.show('Expiry settings saved.');
    this.close();
  }

  protected exportCsv(): void {
    // api mode: the service's CSV, unless a filter it cannot apply is set (category, closed status, the ≤ warning-days bucket)
    const states: Partial<Record<Bucket, string>> = { expired: 'Expired', mid: 'Upcoming', valid: 'Valid' };
    const period = this.periodFilter();
    const serverCanFilter = !this.categoryFilter() && !this.statusFilter() && (!period || !!states[period]);
    if (LIVE && serverCanFilter) {
      void this.api.run(async () => {
        await downloadExpiryExport(this.http, { search: this.search().trim(), warehouseCode: this.warehouseFilter(), state: period ? states[period] : undefined });
        return 'Expiry items exported.';
      });
      return;
    }
    downloadCsv(
      'expiry-items',
      ['Item Code', 'Item Name', 'Specification', 'Category', 'Batch / Lot No.', 'Expiry Date', 'Days Left', 'Available Qty', 'Warehouse / Bin', 'Status'],
      this.filtered().map((r) => [
        r.code, r.name, r.spec, r.category, r.batch, this.dateText(r.expiry), daysLeft(r.expiry), r.qty, `${r.warehouse} / ${r.bin}`, this.statusLabel(r)
      ])
    );
    this.toast.show(`Exported ${num(this.filtered().length)} expiry items.`);
  }

  protected daysText(row: ExpiryItem): string {
    const d = daysLeft(row.expiry);
    return d < 0 ? `${-d} days ago` : d === 0 ? 'Today' : `in ${d} days`;
  }
}
