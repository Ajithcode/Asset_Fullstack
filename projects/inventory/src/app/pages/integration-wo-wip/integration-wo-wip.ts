import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, sampleDay } from 'shared-ui';
import {
  ArrowDown, ArrowLeftRight, Boxes, Box, CalendarDays, ChartColumn, ChartLine, Check, CircleCheck, Download, EllipsisVertical, Eye, Link,
  LucideAngularModule, RefreshCw, Search, Wrench, X
} from 'lucide-angular';
import { Crumb, MkPageHead, MkToast, Toast, inr, dateLabel, downloadCsv, num, sumBy } from '../../kit';
import {
  DESIGN_KPIS, FLOW, MaterialRequest, REQUESTS, SYNC_POOL, Source, TRANSACTIONS, TXN_STATUSES, TXN_TYPES, Txn, TxnStatus, TxnType
} from './integration-wo-wip.data';
import { InventoryApi, LIVE } from '../../api/inventory-api';
import { completeTxn, decideRequest, loadIntegration, returnToStock } from './integration-wo-wip.api';

type Tab = 'txn' | 'wo' | 'wip' | 'consumption';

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
    RefreshCw, Download, ArrowDown
  };
  protected readonly crumbs: Crumb[] = [
    { label: 'Inventory', link: '/inventory' },
    { label: 'Integration', link: '/inventory/integration-wo-wip' },
    { label: 'WO & WIP Integration' }
  ];
  protected readonly flow = FLOW;
  protected readonly types = TXN_TYPES;
  protected readonly statuses = TXN_STATUSES;
  protected readonly num = num;
  protected readonly inr = inr;
  protected readonly tabs: { id: Tab; label: string }[] = [
    { id: 'txn', label: 'Integration Transactions' },
    { id: 'wo', label: 'WO Material Requests' },
    { id: 'wip', label: 'WIP Material Requests' },
    { id: 'consumption', label: 'Consumption History' }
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
  private syncCount = 0;

  constructor() {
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
  protected readonly pendingCount = computed(() => ({
    wo: this.woRequests().filter((r) => r.status === 'Pending').length,
    wip: this.wipRequests().filter((r) => r.status === 'Pending').length
  }));

  protected readonly consumption = computed(() => this.txns().filter((t) => t.type === 'Consumption' && this.dateScope.matches(t.date)));
  protected readonly consumptionTotal = computed(() => sumBy(this.consumption(), (t) => t.qty * t.unitCost));
  protected readonly consumptionBySource = computed(() => ({
    wo: sumBy(this.consumption().filter((t) => t.source === 'WO'), (t) => t.qty * t.unitCost),
    wip: sumBy(this.consumption().filter((t) => t.source === 'WIP'), (t) => t.qty * t.unitCost)
  }));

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
    await loadIntegration(this.api);
    this.txns.set(TRANSACTIONS.map((t) => ({ ...t })));
    this.requests.set(REQUESTS.map((r) => ({ ...r })));
    this.menuFor.set(null);
    this.viewing.set(null);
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
  }
}
