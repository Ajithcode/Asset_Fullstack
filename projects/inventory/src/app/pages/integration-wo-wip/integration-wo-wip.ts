import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, sampleDay } from 'shared-ui';
import {
  ArrowDown, ArrowLeftRight, Boxes, Box, CalendarDays, ChartColumn, ChartLine, Check, CircleCheck, Download, EllipsisVertical, Eye, Link,
  LucideAngularModule, Pencil, Plus, RefreshCw, Search, Trash2, Wrench, X
} from 'lucide-angular';
import { Crumb, MkPageHead, MkToast, Toast, inr, dateLabel, downloadCsv, num, sumBy } from '../../kit';
import {
  DESIGN_KPIS, FLOW, MaterialRequest, REQUESTS, SYNC_POOL, Source, TRANSACTIONS, TXN_STATUSES, TXN_TYPES, Txn, TxnStatus, TxnType
} from './integration-wo-wip.data';
import { InventoryApi, LIVE } from '../../api/inventory-api';
import {
  ConsumptionHistory, HoldForm, HoldFormOptions, HoldQuery, HoldSummary, IntegrationFormOptions, IntegrationSummary, PostTxnForm, RequestForm, StockHold, completeTxn, consumptionRows, createRequest, decideRequest, deleteRequest,
  createHold, discardTxn, holdIsOpen, issueHold, loadConsumption, loadFormOptions, loadHold, loadHoldOptions, loadHoldSummary, loadHolds, loadIntegration, loadRequest,
  loadRequests, loadSummary, loadTxn, postTxn, releaseHold, returnToStock, updateRequest
} from './integration-wo-wip.api';

type Tab = 'txn' | 'wo' | 'wip' | 'consumption' | 'holds';

const TODAY_ISO = sampleDay(0);

function linked(list: Txn[], source: Source): number {
  return new Set(list.filter((t) => t.source === source).map((t) => t.ref)).size;
}
function reservedValue(list: Txn[]): number {
  return sumBy(list.filter((t) => t.status === 'Reserved'), (t) => t.qty * t.unitCost);
}
/** Value issued or consumed (completed) */
function issuedValue(list: Txn[]): number {
  return sumBy(list.filter((t) => (t.type === 'Issue' || t.type === 'Consumption') && t.status === 'Completed'), (t) => t.qty * t.unitCost);
}

// Seed figures: the KPIs show the design value plus whatever has changed since the page loaded
const SEED = {
  wo: linked(TRANSACTIONS, 'WO'),
  wip: linked(TRANSACTIONS, 'WIP'),
  reserved: reservedValue(TRANSACTIONS),
  issued: issuedValue(TRANSACTIONS)
};

function parseIso(iso: string): Date {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, m - 1, d);
}

@Component({
  selector: 'inv-integration-wo-wip',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast],
  templateUrl: './integration-wo-wip.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './integration-wo-wip.css']
})
export class IntegrationWoWipPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  /** Date range chosen in the header (transactions and requests, by date); intersects the page's own From / To */
  private readonly dateScope = inject(DateScopeService);

  protected readonly icons = {
    Link, Wrench, ChartLine, Box, ArrowLeftRight, Boxes, ChartColumn, Check, CircleCheck, Search, CalendarDays, Eye, EllipsisVertical, X,
    RefreshCw, Download, ArrowDown, Plus, Pencil, Trash2
  };
  /** Api mode: posting, material request forms and detail panels need the Inventory service */
  protected readonly live = LIVE;
  protected readonly crumbs: Crumb[] = [
    { label: 'Inventory', link: '/inventory' },
    { label: 'Integration', link: '/inventory/integration-wo-wip' },
    { label: 'WO & WIP Integration' }
  ];
  protected readonly flow = FLOW;
  /** GET integration-wo-wip/form-options (api mode): filter and form dropdowns */
  protected readonly options = signal<IntegrationFormOptions | null>(null);
  /** GET integration-wo-wip/summary (api mode): tab badges and the last-30-days strip */
  protected readonly summary = signal<IntegrationSummary | null>(null);
  /** GET integration-wo-wip/consumption (api mode), read when the Consumption History tab opens */
  protected readonly consumptionData = signal<ConsumptionHistory | null>(null);
  protected readonly types = computed<TxnType[]>(() => (this.options()?.transactionTypes as TxnType[] | undefined) ?? TXN_TYPES);
  protected readonly statuses = TXN_STATUSES;
  /** Types that can be posted directly (a Reservation comes from a material request) */
  protected readonly postTypes = computed(() => this.types().filter((t) => t !== 'Reservation'));
  protected readonly num = num;
  protected readonly inr = inr;
  protected readonly tabs: { id: Tab; label: string }[] = [
    { id: 'txn', label: 'Integration Transactions' },
    { id: 'wo', label: 'WO Material Requests' },
    { id: 'wip', label: 'WIP Material Requests' },
    { id: 'consumption', label: 'Consumption History' },
    // Api mode: stock held for work orders / job orders (GET /api/inventory/reservations)
    ...(LIVE ? [{ id: 'holds' as Tab, label: 'Stock Holds' }] : [])
  ];
  /** Centre pills of the flow diagram → transaction type they filter */
  protected readonly flowPills: { label: string; type: TxnType }[] = [
    { label: 'Reservation', type: 'Reservation' },
    { label: 'Stock Issue', type: 'Issue' },
    { label: 'Consumption', type: 'Consumption' }
  ];

  protected readonly txns = signal<Txn[]>(TRANSACTIONS.map((t) => ({ ...t })));
  protected readonly requests = signal<MaterialRequest[]>(REQUESTS.map((r) => ({ ...r })));
  protected readonly autoUpdates = signal(this.api.settings?.woWip.autoUpdates ?? true);
  protected readonly tab = signal<Tab>('txn');

  protected readonly search = signal('');
  protected readonly typeFilter = signal<'' | TxnType>('');
  protected readonly sourceFilter = signal<'' | Source>('');
  protected readonly statusFilter = signal<'' | TxnStatus>('');
  protected readonly from = signal(sampleDay(-26));
  protected readonly to = signal(sampleDay(0));
  protected readonly page = signal(1);
  protected readonly pageSize = 5;
  protected readonly checked = signal<Set<number>>(new Set());
  protected readonly menuFor = signal<number | null>(null);
  protected readonly viewing = signal<Txn | null>(null);
  /** Post Transaction dialog (POST integration-wo-wip/transactions) */
  protected readonly postForm = signal<PostTxnForm | null>(null);
  /** Material request dialog: create (from a tab = that source's route, else material-requests) or edit (PUT) */
  protected readonly reqForm = signal<{ form: RequestForm; id?: string; number?: string; fromTab: boolean } | null>(null);
  /** Material request detail panel (GET material-requests/{id}); confirmDelete asks before DELETE */
  protected readonly reqViewing = signal<MaterialRequest | null>(null);
  protected readonly confirmDelete = signal(false);

  // ===== Stock Holds (api mode): /api/inventory/reservations =====
  protected readonly holds = signal<StockHold[]>([]);
  protected readonly holdTotal = signal(0);
  protected readonly holdQuery = signal<HoldQuery>({ status: '', referenceType: '', overdue: false, search: '', page: 1, pageSize: 10 });
  protected readonly holdSummary = signal<HoldSummary | null>(null);
  protected readonly holdOptions = signal<HoldFormOptions | null>(null);
  protected readonly holdViewing = signal<StockHold | null>(null);
  protected readonly holdForm = signal<HoldForm | null>(null);
  /** Issue / Release dialog: quantity (empty = all that is open) and remarks / reason */
  protected readonly holdAction = signal<{ hold: StockHold; kind: 'issue' | 'release'; quantity: number | null; note: string } | null>(null);
  protected readonly holdIsOpen = holdIsOpen;
  protected readonly holdPageCount = computed(() => Math.max(1, Math.ceil(this.holdTotal() / this.holdQuery().pageSize)));
  private syncCount = 0;

  constructor() {
    if (LIVE) {
      void this.api.read(async () => this.options.set(await loadFormOptions(this.api)));
      void this.api.read(async () => this.summary.set(await loadSummary(this.api)));
    }
    // New header date range: back to page 1, and untick transactions out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.checked.update((set) => new Set([...set].filter((id) => this.dateScope.matches(this.txns().find((t) => t.id === id)?.date))));
      });
    });
  }

  protected readonly kpis = computed(() => {
    // A header date range counts only its transactions (the design figures are for all dates)
    if (!this.dateScope.isAll()) {
      const scoped = this.dateScope.filter(this.txns(), (t) => t.date);
      return { wo: linked(scoped, 'WO'), wip: linked(scoped, 'WIP'), reserved: reservedValue(scoped), issued: issuedValue(scoped) };
    }
    const list = this.txns();
    return {
      wo: linked(list, 'WO'),
      wip: linked(list, 'WIP'),
      reserved: reservedValue(list),
      issued: issuedValue(list)
    };
  });

  protected readonly rangeLabel = computed(() => `${dateLabel(parseIso(this.from()))} – ${dateLabel(parseIso(this.to()))}`);

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const type = this.typeFilter();
    const source = this.sourceFilter();
    const status = this.statusFilter();
    const from = this.from();
    const to = this.to();
    return this.txns().filter(
      (t) =>
        (!q || `${t.ref} ${t.code} ${t.name} ${t.type} ${t.by}`.toLowerCase().includes(q)) &&
        (!type || t.type === type) &&
        (!source || t.source === source) &&
        (!status || t.status === status) &&
        (!from || t.date >= from) &&
        (!to || t.date <= to) &&
        this.dateScope.matches(t.date)
    );
  });
  protected readonly filteredTotal = computed(() => sumBy(this.filtered(), (t) => t.qty * t.unitCost));

  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize)));
  protected readonly paged = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize, p * this.pageSize);
  });
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly allOnPageChecked = computed(() => this.paged().length > 0 && this.paged().every((t) => this.checked().has(t.id)));

  protected readonly woRequests = computed(() => this.requests().filter((r) => r.source === 'WO' && this.dateScope.matches(r.date)));
  protected readonly wipRequests = computed(() => this.requests().filter((r) => r.source === 'WIP' && this.dateScope.matches(r.date)));
  protected readonly pendingCount = computed(() => {
    // Api mode, all dates: the service's own counts (GET summary)
    const s = this.summary();
    if (s && this.dateScope.isAll()) return { wo: s.pendingWoRequests, wip: s.pendingWipRequests };
    return {
      wo: this.woRequests().filter((r) => r.status === 'Pending').length,
      wip: this.wipRequests().filter((r) => r.status === 'Pending').length
    };
  });

  /** Api mode: the Consumption History route's rows; demo: consumption among the listed transactions */
  protected readonly consumption = computed(() => {
    const h = this.consumptionData();
    const list = h ? consumptionRows(h) : this.txns().filter((t) => t.type === 'Consumption');
    return list.filter((t) => this.dateScope.matches(t.date));
  });
  protected readonly consumptionTotal = computed(() => {
    const h = this.consumptionData();
    return h && this.dateScope.isAll() ? h.totalConsumption : sumBy(this.consumption().filter((t) => t.status !== 'Returned'), (t) => t.qty * t.unitCost);
  });
  protected readonly consumptionBySource = computed(() => {
    const h = this.consumptionData();
    if (h && this.dateScope.isAll()) return { wo: h.againstWorkOrders, wip: h.againstWip };
    const counted = this.consumption().filter((t) => t.status !== 'Returned');
    return {
      wo: sumBy(counted.filter((t) => t.source === 'WO'), (t) => t.qty * t.unitCost),
      wip: sumBy(counted.filter((t) => t.source === 'WIP'), (t) => t.qty * t.unitCost)
    };
  });

  // ===== Helpers =====
  protected dateText(iso: string): string {
    return dateLabel(parseIso(iso));
  }

  protected typeClass(t: TxnType): string {
    return { Issue: 'tt tt--issue', Reservation: 'tt tt--res', Consumption: 'tt tt--cons', 'Return (Unused)': 'tt tt--ret' }[t];
  }

  protected statusClass(s: TxnStatus | MaterialRequest['status']): string {
    const tone = { Completed: 'green', Reserved: 'blue', Pending: 'amber', Returned: 'purple', Approved: 'green', Rejected: 'red' }[s];
    return `pill pill--${tone} st-pill`;
  }

  // ===== Filters =====
  protected setFilter<T>(sig: { set(v: T): void }, value: T): void {
    sig.set(value);
    this.page.set(1);
  }

  /** Flow diagram pill: filter the transactions by that type (click again to clear) */
  protected filterByFlow(type: TxnType): void {
    this.tab.set('txn');
    this.setFilter(this.typeFilter, this.typeFilter() === type ? '' : type);
  }

  protected setRange(which: 'from' | 'to', value: string): void {
    (which === 'from' ? this.from : this.to).set(value);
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
    for (const t of this.paged()) {
      if (all) s.delete(t.id);
      else s.add(t.id);
    }
    this.checked.set(s);
  }

  // ===== Actions =====
  private async reload(): Promise<void> {
    const [summary] = await Promise.all([loadSummary(this.api), loadIntegration(this.api)]);
    this.summary.set(summary);
    this.txns.set(TRANSACTIONS.map((t) => ({ ...t })));
    this.requests.set(REQUESTS.map((r) => ({ ...r })));
    if (this.consumptionData()) this.consumptionData.set(await loadConsumption(this.api));
    this.menuFor.set(null);
    this.viewing.set(null);
    this.reqViewing.set(null);
    if (this.to() < TODAY_ISO && this.txns().some((t) => t.date > this.to())) this.to.set(TODAY_ISO);
  }

  protected toggleAuto(): void {
    if (LIVE) {
      const on = !this.autoUpdates();
      void this.api.run(async () => {
        await this.api.saveSettings({ woWip: { autoUpdates: on } });
        this.autoUpdates.set(on);
        return on ? 'Auto stock updates enabled — WO/WIP postings update stock immediately.' : 'Auto stock updates disabled — new postings wait as Pending.';
      });
      return;
    }
    this.autoUpdates.update((v) => !v);
    this.toast.show(this.autoUpdates() ? 'Auto stock updates enabled — WO/WIP postings update stock immediately.' : 'Auto stock updates disabled — new postings wait as Pending.');
  }

  private addTxn(t: Omit<Txn, 'id' | 'status'>): Txn {
    const status: TxnStatus = !this.autoUpdates() ? 'Pending' : t.type === 'Reservation' ? 'Reserved' : t.type === 'Return (Unused)' ? 'Returned' : 'Completed';
    const txn: Txn = { ...t, id: Math.max(0, ...this.txns().map((x) => x.id)) + 1, status };
    this.txns.update((list) => [txn, ...list]);
    if (this.to() < txn.date) this.to.set(txn.date);
    this.page.set(1);
    return txn;
  }

  /** Pulls the next posting from the WO / WIP systems (synthetic) */
  protected syncNow(): void {
    if (LIVE) {
      void this.api.run(async () => {
        const txns = new Set(this.txns().map((t) => t.dbId));
        const requests = new Set(this.requests().map((r) => r.dbId));
        await this.reload();
        const t = this.txns().filter((x) => !txns.has(x.dbId)).length;
        const r = this.requests().filter((x) => !requests.has(x.dbId)).length;
        return t + r ? `Synced: ${t} new transaction${t === 1 ? '' : 's'}, ${r} new material request${r === 1 ? '' : 's'}.` : 'Up to date with WO / WIP.';
      });
      return;
    }
    const p = SYNC_POOL[this.syncCount % SYNC_POOL.length];
    this.syncCount++;
    const prefix = p.source === 'WO' ? 'WO-' : 'WIP-';
    const last = Math.max(...this.txns().filter((t) => t.source === p.source).map((t) => Number(t.ref.replace(/\D/g, ''))));
    const ref = `${prefix}${String(last + 1).padStart(6, '0')}`;
    const txn = this.addTxn({ ...p, date: TODAY_ISO, ref });
    this.toast.show(`Synced: ${txn.type} ${txn.ref} · ${txn.name} (${txn.status}).`);
  }

  protected complete(t: Txn): void {
    if (LIVE) {
      void this.api.run(async () => {
        await completeTxn(this.api, t.dbId!);
        await this.reload();
        return `${t.ref} · ${t.type} marked as completed.`;
      });
      return;
    }
    this.txns.update((list) => list.map((x) => (x.id === t.id ? { ...x, status: 'Completed' } : x)));
    this.menuFor.set(null);
    this.viewing.set(null);
    this.toast.show(`${t.ref} · ${t.type} marked as completed.`);
  }

  protected returnTxn(t: Txn): void {
    if (LIVE) {
      void this.api.run(async () => {
        await returnToStock(this.api, t.dbId!);
        await this.reload();
        return t.status === 'Pending' ? `${t.ref} · ${t.type} cancelled; no stock had moved.` : `${num(t.qty)} ${t.uom} of ${t.name} returned to stock from ${t.ref}.`;
      });
      return;
    }
    this.txns.update((list) => list.map((x) => (x.id === t.id ? { ...x, status: 'Returned' } : x)));
    this.menuFor.set(null);
    this.viewing.set(null);
    this.toast.show(`${num(t.qty)} ${t.uom} of ${t.name} returned to stock from ${t.ref}.`);
  }

  protected approve(r: MaterialRequest): void {
    if (LIVE) {
      void this.api.run(async () => {
        await decideRequest(this.api, r.dbId!, 'approve');
        await this.reload();
        return `${r.id} approved — ${r.action} ${r.ref} created (${!this.autoUpdates() ? 'Pending' : r.action === 'Reservation' ? 'Reserved' : 'Completed'}).`;
      });
      return;
    }
    this.requests.update((list) => list.map((x) => (x.id === r.id ? { ...x, status: 'Approved' } : x)));
    const txn = this.addTxn({
      date: TODAY_ISO, source: r.source, ref: r.ref, type: r.action, code: r.code, name: r.name, qty: r.qty, uom: r.uom, unitCost: r.unitCost, by: r.requestedBy
    });
    this.toast.show(`${r.id} approved — ${txn.type} ${txn.ref} created (${txn.status}).`);
  }

  protected reject(r: MaterialRequest): void {
    if (LIVE) {
      void this.api.run(async () => {
        await decideRequest(this.api, r.dbId!, 'reject');
        await this.reload();
        return `${r.id} rejected.`;
      });
      return;
    }
    this.requests.update((list) => list.map((x) => (x.id === r.id ? { ...x, status: 'Rejected' } : x)));
    this.toast.show(`${r.id} rejected.`);
  }

  protected exportCsv(): void {
    downloadCsv(
      'wo-wip-transactions',
      ['Date', 'Source', 'Ref. No.', 'Transaction Type', 'Item Code', 'Item Name', 'Quantity', 'UoM', 'Unit Cost (INR)', 'Total (INR)', 'Status'],
      this.filtered().map((t) => [this.dateText(t.date), t.source, t.ref, t.type, t.code, t.name, t.qty, t.uom, t.unitCost.toFixed(2), (t.qty * t.unitCost).toFixed(2), t.status])
    );
    this.toast.show(`Exported ${this.filtered().length} transactions.`);
  }

  protected openView(t: Txn): void {
    this.viewing.set(t);
    this.menuFor.set(null);
    // Api mode: the row as it stands now (GET transactions/{id}), with its number, location and remarks
    if (LIVE && t.dbId) {
      void this.api.read(async () => {
        const fresh = await loadTxn(this.api, t.dbId!);
        if (this.viewing()?.dbId === t.dbId) this.viewing.set({ ...fresh, id: t.id });
      });
    }
  }

  // ===== Tabs (api mode reads each tab from its own route) =====
  protected selectTab(id: Tab): void {
    this.tab.set(id);
    if (!LIVE) return;
    if (id === 'holds') {
      this.refreshHolds(true);
    } else if (id === 'consumption') {
      void this.api.read(async () => this.consumptionData.set(await loadConsumption(this.api)));
    } else if (id === 'wo' || id === 'wip') {
      const source: Source = id === 'wo' ? 'WO' : 'WIP';
      void this.api.read(async () => {
        const rows = await loadRequests(this.api, source);
        this.requests.update((list) => [...list.filter((r) => r.source !== source), ...rows]);
      });
    }
  }

  // ===== Post Transaction (POST transactions) / discard a held posting (DELETE transactions/{id}) =====
  protected openPost(): void {
    const source: Source = this.tab() === 'wip' ? 'WIP' : 'WO';
    this.postForm.set({ source, referenceNo: '', transactionType: 'Issue', itemId: '', quantity: null, warehouseId: '', transactionDate: TODAY_ISO, postedBy: '', remarks: '' });
  }

  protected patchPost(changes: Partial<PostTxnForm>): void {
    const f = this.postForm();
    if (f) this.postForm.set({ ...f, ...changes });
  }

  protected savePost(): void {
    const f = this.postForm();
    if (!f) return;
    void this.api.run(async () => {
      await postTxn(this.api, f);
      this.postForm.set(null);
      await this.reload();
      return this.autoUpdates()
        ? `${f.transactionType} against ${f.referenceNo.trim().toUpperCase()} posted.`
        : `${f.transactionType} against ${f.referenceNo.trim().toUpperCase()} saved as Pending (auto stock updates are off).`;
    });
  }

  protected discard(t: Txn): void {
    if (!t.dbId) return;
    void this.api.run(async () => {
      await discardTxn(this.api, t.dbId!);
      await this.reload();
      return `Pending ${t.type} ${t.ref} discarded; no stock had moved.`;
    });
  }

  // ===== Material requests: create, edit, view, delete =====
  private emptyRequest(source: Source): RequestForm {
    return { source, referenceNo: '', itemId: '', quantity: null, postAs: 'Issue', assetJob: '', stage: '', workCell: '', warehouseId: '', requiredBy: '', requestedBy: '', remarks: '' };
  }

  /** From the WO / WIP tab: that source (its own route); from the header: source picked in the form (material-requests) */
  protected openNewRequest(fromTab: boolean): void {
    const source: Source = this.tab() === 'wip' ? 'WIP' : 'WO';
    this.reqForm.set({ form: this.emptyRequest(source), fromTab });
  }

  protected openEditRequest(r: MaterialRequest): void {
    if (!r.dbId) return;
    this.reqViewing.set(null);
    void this.api.read(async () => {
      const fresh = await loadRequest(this.api, r.dbId!);
      this.reqForm.set({
        id: fresh.dbId, number: fresh.id, fromTab: true,
        form: {
          source: fresh.source, referenceNo: fresh.ref, itemId: fresh.itemId ?? '', quantity: fresh.qty, postAs: fresh.action, assetJob: fresh.assetJob ?? '', stage: fresh.stage ?? '',
          workCell: fresh.workCell ?? '', warehouseId: fresh.warehouseId ?? '', requiredBy: fresh.requiredBy ?? '', requestedBy: fresh.requestedBy, remarks: fresh.remarks ?? ''
        }
      });
    });
  }

  protected patchRequest(changes: Partial<RequestForm>): void {
    const r = this.reqForm();
    if (r) this.reqForm.set({ ...r, form: { ...r.form, ...changes } });
  }

  protected saveRequest(): void {
    const r = this.reqForm();
    if (!r) return;
    void this.api.run(async () => {
      const saved = r.id ? await updateRequest(this.api, r.id, r.form) : await createRequest(this.api, r.form, r.fromTab);
      this.reqForm.set(null);
      await this.reload();
      return r.id ? `${saved.requestNumber} updated.` : `${saved.requestNumber} raised against ${saved.referenceNo}.`;
    });
  }

  protected viewRequest(r: MaterialRequest, askDelete = false): void {
    this.confirmDelete.set(askDelete);
    this.reqViewing.set(r);
    if (!LIVE || !r.dbId) return;
    void this.api.read(async () => {
      const fresh = await loadRequest(this.api, r.dbId!);
      if (this.reqViewing()?.dbId === r.dbId) this.reqViewing.set(fresh);
    });
  }

  protected can(r: MaterialRequest, action: string): boolean {
    return LIVE ? !!r.actions?.includes(action) : false;
  }

  protected removeRequest(r: MaterialRequest): void {
    if (!r.dbId) return;
    void this.api.run(async () => {
      await deleteRequest(this.api, r.dbId!);
      this.confirmDelete.set(false);
      await this.reload();
      return `${r.id} deleted.`;
    });
  }

  // ===== Stock Holds =====

  /** GET reservations (+ summary; form-options the first time) */
  private refreshHolds(withSummary: boolean): void {
    void this.api.read(async () => {
      const [page, summary, options] = await Promise.all([
        loadHolds(this.api, this.holdQuery()),
        withSummary ? loadHoldSummary(this.api) : Promise.resolve(this.holdSummary()),
        this.holdOptions() ? Promise.resolve(this.holdOptions()) : loadHoldOptions(this.api)
      ]);
      this.holds.set(page.items);
      this.holdTotal.set(page.total);
      this.holdSummary.set(summary);
      this.holdOptions.set(options);
    });
  }

  /** A filter change goes back to page 1; the service filters and pages */
  protected setHoldQuery(changes: Partial<HoldQuery>): void {
    this.holdQuery.update((q) => ({ ...q, page: 1, ...changes }));
    this.refreshHolds(false);
  }

  protected goToHoldPage(p: number): void {
    this.holdQuery.update((q) => ({ ...q, page: Math.min(Math.max(1, p), this.holdPageCount()) }));
    this.refreshHolds(false);
  }

  protected viewHold(h: StockHold): void {
    this.holdViewing.set(h);
    void this.api.read(async () => {
      const fresh = await loadHold(this.api, h.id);
      if (this.holdViewing()?.id === h.id) this.holdViewing.set(fresh);
    });
  }

  protected openNewHold(): void {
    if (!this.options()) void this.api.read(async () => this.options.set(await loadFormOptions(this.api)));
    this.holdForm.set({ itemId: '', warehouseId: '', batchNo: '', quantity: null, referenceType: 'Work Order', referenceNumber: '', requiredBy: '', requestedBy: '', remarks: '' });
  }

  protected patchHold(changes: Partial<HoldForm>): void {
    const f = this.holdForm();
    if (f) this.holdForm.set({ ...f, ...changes });
  }

  protected saveHold(): void {
    const f = this.holdForm();
    if (!f) return;
    void this.api.run(async () => {
      const saved = await createHold(this.api, f);
      this.holdForm.set(null);
      this.refreshHolds(true);
      return `${saved.reservationNumber}: ${num(saved.quantity)} ${saved.uom ?? ''} of ${saved.itemCode ?? ''} held for ${saved.referenceType ?? ''} ${saved.referenceNumber ?? ''}.`;
    });
  }

  protected openHoldAction(hold: StockHold, kind: 'issue' | 'release'): void {
    this.holdAction.set({ hold, kind, quantity: null, note: '' });
  }

  protected patchHoldAction(changes: { quantity?: number | null; note?: string }): void {
    const a = this.holdAction();
    if (a) this.holdAction.set({ ...a, ...changes });
  }

  protected confirmHoldAction(): void {
    const a = this.holdAction();
    if (!a) return;
    void this.api.run(async () => {
      if (a.kind === 'issue') await issueHold(this.api, a.hold.id, a.quantity, a.note);
      else await releaseHold(this.api, a.hold.id, a.quantity, a.note);
      this.holdAction.set(null);
      this.holdViewing.set(null);
      this.refreshHolds(true);
      const qty = a.quantity ? `${num(a.quantity)} ${a.hold.uom ?? ''}` : 'the open quantity';
      return a.kind === 'issue' ? `Issued ${qty} from ${a.hold.reservationNumber}.` : `Released ${qty} of ${a.hold.reservationNumber} back to stock.`;
    });
  }

  protected holdClass(status: string): string {
    const tone = ({ Active: 'blue', 'Partially Issued': 'amber', Issued: 'green', Released: 'purple' } as Record<string, string>)[status] ?? 'blue';
    return `pill pill--${tone} st-pill`;
  }

  protected optionLabel(list: { value: string; label: string }[] | undefined, value: string | undefined): string {
    return list?.find((o) => o.value === value)?.label ?? '';
  }
}
