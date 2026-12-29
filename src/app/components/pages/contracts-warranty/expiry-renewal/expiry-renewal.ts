import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, CalendarDays, Clock, RefreshCw, CircleCheck, Plus, Mail, Download, Settings, Pencil, EllipsisVertical, List, LayoutGrid,
  Search, ChevronLeft, ChevronRight, FileText, History, CalendarClock
} from 'lucide-angular';
import { EXPIRY, ExpiryRow, RENEWAL_HISTORY, AUTO_RULES, AutoRule, RenewalStatus, inr, daysClass, renewalClass } from '../cw.data';
import { DateScopeService, SiteScopeService, isMockMode, siteIdOf } from 'shared-ui';
import { ContractDto, ContractsApi, assetIndex, contractsError } from '../contracts.api';
import { toExpiry } from '../contract-view';
import { ContractForm } from '../contract-form/contract-form';

type Tab = 'expiring' | 'pipeline' | 'history' | 'rules' | 'calendar';

@Component({
  selector: 'app-expiry-renewal',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, ContractForm],
  templateUrl: './expiry-renewal.html',
  styleUrls: ['../cw.css', '../cw2.css']
})
export class ExpiryRenewal {
  readonly I = { CalendarDays, Clock, RefreshCw, CircleCheck, Plus, Mail, Download, Settings, Pencil, EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, FileText, CalendarClock };
  readonly inr = inr; readonly daysCls = daysClass; readonly renCls = renewalClass;
  readonly rows = signal<ExpiryRow[]>(EXPIRY);
  /**
   * Api mode: active contracts ending (or due back) within the next 365 days, from GET /api/asset-contracts/expiring.
   * Renewal tracking and auto-renew rules are not stored by the backend; a renewal is a new contract cloned from this one.
   */
  readonly api = !isMockMode();
  private readonly router = inject(Router);
  private readonly contractsApi = inject(ContractsApi);
  private readonly records = signal<Map<string, ContractDto>>(new Map());
  readonly loading = signal(false);
  /** Contract being renewed (clone form). */
  readonly renewing = signal<ContractDto | null>(null);
  /** Site chosen in the header; rows naming no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));
  /** Date range chosen in the header: past renewals made in it (expiries are forward-looking and stay). */
  private readonly dateScope = inject(DateScopeService);
  readonly scopedHistory = computed(() => this.dateScope.filter(RENEWAL_HISTORY, (h) => h.date));
  get history() { return this.scopedHistory(); }
  readonly rules = signal<AutoRule[]>(AUTO_RULES);
  readonly stages: RenewalStatus[] = ['Not Initiated', 'Pending', 'Planned', 'In Renewal'];

  constructor() {
    if (this.api) this.load();
  }

  load(): void {
    this.loading.set(true);
    forkJoin({ list: this.contractsApi.expiring(365), assets: this.contractsApi.assets() }).subscribe({
      next: ({ list, assets }) => {
        const idx = assetIndex(assets);
        this.records.set(new Map(list.map((c) => [c.id, c])));
        this.rows.set(list.map((c) => toExpiry(c, idx)));
        this.loading.set(false);
      },
      error: (err) => { this.loading.set(false); this.act(contractsError(err, 'Expiring contracts could not be loaded.')); }
    });
  }
  openContract(id: string) { this.router.navigate(['/contracts-warranty/contract-details'], { queryParams: { id } }); }
  /** Renewal: a new contract prefilled from the selected one (POST /api/asset-contracts). */
  renew(id: string) {
    const c = this.records().get(id);
    if (c) this.renewing.set(c);
  }
  renewed(c: ContractDto) { this.renewing.set(null); this.act(`Renewal ${c.contractNumber} created.`); this.load(); }

  readonly tabs: { key: Tab; label: string; icon: typeof FileText }[] = [
    { key: 'expiring', label: 'Expiring Contracts', icon: List }, { key: 'pipeline', label: 'Renewal Pipeline', icon: RefreshCw },
    { key: 'history', label: 'Renewal History', icon: History }, { key: 'rules', label: 'Auto-Renewal Rules', icon: Settings },
    { key: 'calendar', label: 'Renewal Calendar', icon: CalendarDays }
  ];
  tab = signal<Tab>('expiring'); view = signal<'list' | 'grid'>('list');
  search = signal(''); type = signal(''); period = signal(''); renewal = signal('');
  page = signal(1); pageSize = signal(10); selectedId = signal('e1'); checked = signal<Set<string>>(new Set()); toast = signal('');

  readonly kpis = computed(() => {
    const r = this.siteRows();
    return [
      { label: 'Total Contracts', value: String(r.length), tone: 'purple', icon: CalendarDays },
      { label: 'Expiring (≤ 30 Days)', value: String(r.filter((x) => x.days <= 30).length), tone: 'green', icon: Clock },
      { label: 'Expiring (31 – 90 Days)', value: String(r.filter((x) => x.days > 30 && x.days <= 90).length), tone: 'amber', icon: Clock },
      { label: 'Expiring (≤ 6 Months)', value: String(r.filter((x) => x.days <= 180).length), tone: 'purple', icon: CalendarDays },
      { label: 'Due for Renewal', value: String(r.filter((x) => x.renewal !== 'In Renewal').length), tone: 'purple', icon: RefreshCw },
      { label: 'Auto-Renew Enabled', value: String(r.filter((x) => x.autoRenew).length), tone: 'green', icon: CircleCheck }
    ];
  });

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase(); const p = this.period();
    return this.siteRows().filter((a) =>
      (!this.type() || a.type === this.type()) && (!this.renewal() || a.renewal === this.renewal()) &&
      (!p || (p === '30' ? a.days <= 30 : p === '90' ? a.days > 30 && a.days <= 90 : a.days > 90)) &&
      (!q || [a.no, a.asset, a.vendor].some((v) => v.toLowerCase().includes(q)))).sort((a, b) => a.days - b.days);
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageList = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((a) => a.id === this.selectedId()) ?? this.siteRows()[0]);
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((a) => this.checked().has(a.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));

  readonly overview = computed(() => {
    const r = this.siteRows(); const n = r.length || 1;
    const a = r.filter((x) => x.days <= 30).length, b = r.filter((x) => x.days > 30 && x.days <= 90).length, c = r.length - a - b;
    const pa = (a / n) * 100, pb = (b / n) * 100;
    return {
      a, b, c, total: r.length, pa: pa.toFixed(1), pb: pb.toFixed(1), pc: (100 - pa - pb).toFixed(1),
      gradient: `conic-gradient(#ef4444 0 ${pa}%, #f5b83c ${pa}% ${pa + pb}%, #1e9a55 ${pa + pb}% 100%)`
    };
  });
  readonly byStage = computed(() => this.stages.map((s) => ({ stage: s, items: this.siteRows().filter((r) => r.renewal === s).sort((x, y) => x.days - y.days) })));
  readonly calendar = computed(() => {
    const m = new Map<string, ExpiryRow[]>();
    [...this.siteRows()].sort((a, b) => a.days - b.days).forEach((r) => {
      const k = new Date(Date.now() + r.days * 86_400_000).toLocaleDateString('en-GB', { month: 'long', year: 'numeric' });
      m.set(k, [...(m.get(k) ?? []), r]);
    });
    return [...m.entries()].map(([month, items]) => ({ month, items }));
  });

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((a) => (all ? s.delete(a.id) : s.add(a.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
  setRenewal(id: string, r: RenewalStatus, msg: string) { this.rows.update((l) => l.map((x) => (x.id === id ? { ...x, renewal: r } : x))); this.act(msg); }
  toggleRule(id: string) { this.rules.update((l) => l.map((r) => (r.id === id ? { ...r, active: !r.active } : r))); }
  select(id: string) { this.selectedId.set(id); }
}
