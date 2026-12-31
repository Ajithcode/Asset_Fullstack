import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import {
  LucideAngularModule, FileText, CircleCheck, Clock, TriangleAlert, Wrench, CalendarDays, Plus, Upload, Download, Settings, Pencil,
  EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, ListChecks, Gauge, Ticket, Database, ChartColumn, CalendarClock
} from 'lucide-angular';
import { AMCS, Amc, inr, statusClass } from '../cw.data';
import { SiteScopeService, isMockMode, siteIdOf } from 'shared-ui';
import { ContractDto, ContractsApi, assetIndex, contractsError, money } from '../contracts.api';
import { toAmc } from '../contract-view';
import { ContractForm } from '../contract-form/contract-form';
import { TerminateDialog } from '../contract-form/terminate-dialog';
import { ContractSettings } from '../contract-form/contract-settings';

type Tab = 'register' | 'schedule' | 'sla' | 'tickets' | 'cost' | 'reports';
type SubTab = 'details' | 'sla' | 'history' | 'documents';

/** Contract types this page lists in api mode. */
const AMC_TYPES = ['AMC', 'Service'];

/**
 * AMC / service contracts. Mock mode: the shared sample data. Api mode: AMC and Service contracts from the Contracts
 * service (GET /api/asset-contracts), with create / edit, activate and terminate. Service schedule, SLA performance and
 * tickets have no backend and show empty states.
 */
@Component({
  selector: 'app-amc-service-contract',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, ContractForm, TerminateDialog, ContractSettings],
  templateUrl: './amc-service-contract.html',
  styleUrls: ['../cw.css']
})
export class AmcServiceContract {
  private router = inject(Router);
  private readonly contractsApi = inject(ContractsApi);
  /** Site chosen in the header; rows whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly I = { FileText, CircleCheck, Clock, TriangleAlert, Wrench, CalendarDays, Plus, Upload, Download, Settings, Pencil, EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, CalendarClock };
  readonly cls = statusClass; readonly inr = inr;
  readonly amcTypes = AMC_TYPES;
  /** Api mode: rows come from the Contracts service. */
  readonly api = !isMockMode();
  readonly rows = signal<Amc[]>(AMCS);
  private readonly records = signal<Map<string, ContractDto>>(new Map());
  readonly loading = signal(false);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  readonly formOpen = signal(false);
  readonly editing = signal<ContractDto | null>(null);
  readonly terminating = signal<ContractDto | null>(null);
  readonly settingsOpen = signal(false);

  constructor() {
    effect(() => { this.siteScope.selected(); untracked(() => { this.page.set(1); this.checked.set(new Set()); }); });
    if (this.api) this.load();
  }

  readonly kpis = computed(() => {
    const r = this.siteRows();
    const n = (f: (x: Amc) => boolean) => r.filter(f).length;
    const pc = (n: number, t: number) => (t ? `(${(Math.round((n / t) * 1000) / 10).toFixed(1)}%)` : '');
    return [
      { label: 'Total AMC Contracts', value: String(r.length), sub: '', tone: 'purple', icon: FileText },
      { label: 'Active', value: String(n((x) => x.status === 'Active')), sub: pc(n((x) => x.status === 'Active'), r.length), tone: 'green', icon: CircleCheck },
      { label: 'Expiring (Next 90 Days)', value: String(n((x) => x.status === 'Expiring')), sub: pc(n((x) => x.status === 'Expiring'), r.length), tone: 'amber', icon: Clock },
      { label: 'Expired', value: String(n((x) => x.status === 'Expired')), sub: pc(n((x) => x.status === 'Expired'), r.length), tone: 'red', icon: TriangleAlert },
      // service visits / breaches are not kept by the backend: api mode shows draft contracts instead
      { label: this.api ? 'Draft' : 'Under Service', value: String(this.api ? n((x) => x.status === 'Draft') : n((x) => x.breaches > 0)), sub: '', tone: 'purple', icon: Wrench },
      { label: 'Renewal Due (30 Days)', value: String(n((x) => x.status === 'Expiring' && new Date(x.end).getTime() - Date.now() <= 30 * 86400000)), sub: '', tone: 'purple', icon: CalendarDays }
    ];
  });
  readonly tabs: { key: Tab; label: string; icon: typeof FileText }[] = [
    { key: 'register', label: 'AMC Register', icon: ListChecks }, { key: 'schedule', label: 'Service Schedule', icon: CalendarDays },
    { key: 'sla', label: 'SLA & Performance', icon: Gauge }, { key: 'tickets', label: 'Service Tickets', icon: Ticket },
    { key: 'cost', label: 'Cost & Billing', icon: Database }, { key: 'reports', label: 'Reports', icon: ChartColumn }
  ];

  tab = signal<Tab>('register'); sub = signal<SubTab>('details'); view = signal<'list' | 'grid'>('list');
  search = signal(''); status = signal(''); assetType = signal(''); vendor = signal(''); location = signal('');
  page = signal(1); pageSize = signal(10); selectedId = signal('a1'); checked = signal<Set<string>>(new Set()); toast = signal('');

  get assetTypes() { return [...new Set(this.rows().map((a) => a.assetType).filter(Boolean))]; }
  get vendors() { return [...new Set(this.rows().map((a) => a.vendor).filter(Boolean))]; }
  get locations() { return [...new Set(this.rows().map((a) => a.location).filter(Boolean))]; }

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.siteRows().filter((a) =>
      (!this.status() || a.status === this.status()) && (!this.assetType() || a.assetType === this.assetType()) &&
      (!this.vendor() || a.vendor === this.vendor()) && (!this.location() || a.location === this.location()) &&
      (!q || [a.no, a.name, a.vendor, a.scope].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageList = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((a) => a.id === this.selectedId()) ?? this.siteRows()[0] ?? this.rows()[0]);
  readonly selRecord = computed(() => { const s = this.sel(); return s ? this.records().get(s.id) ?? null : null; });
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((a) => this.checked().has(a.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));
  readonly totalValue = computed(() => this.filtered().reduce((n, a) => n + a.value, 0));

  /** Contract value with the record's own currency (api mode) or INR (sample data). */
  value(a: Amc): string {
    const r = this.records().get(a.id);
    return this.api ? money(r?.value ?? null, r?.currency ?? null) : inr(a.value);
  }

  /** GET /api/asset-contracts (AMC and Service types) plus the asset names for the rows. */
  load(): void {
    this.loading.set(true);
    forkJoin({ list: this.contractsApi.list(), assets: this.contractsApi.assets() }).subscribe({
      next: ({ list, assets }) => {
        const idx = assetIndex(assets);
        const mine = list.filter((c) => AMC_TYPES.includes(c.contractType));
        this.records.set(new Map(mine.map((c) => [c.id, c])));
        this.rows.set(mine.map((c) => toAmc(c, idx)));
        this.loading.set(false);
      },
      error: (err) => { this.loading.set(false); this.act(contractsError(err, 'Contracts could not be loaded.')); }
    });
  }

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((a) => (all ? s.delete(a.id) : s.add(a.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2600); }
  open(id?: string) {
    this.router.navigate(['/contracts-warranty/contract-details'], this.api && id ? { queryParams: { id } } : {});
  }

  // ---- Api actions ----
  openNew() { this.editing.set(null); this.formOpen.set(true); }
  edit(id: string) {
    this.contractsApi.get(id).subscribe({
      next: (c) => {
        if (c.status === 'Terminated') { this.act('A terminated contract cannot be changed.'); return; }
        this.editing.set(c); this.formOpen.set(true);
      },
      error: (err) => this.act(contractsError(err))
    });
  }
  saved(c: ContractDto) { this.formOpen.set(false); this.selectedId.set(c.id); this.act(`${c.contractNumber} saved.`); this.load(); }
  activate(c: ContractDto) {
    this.contractsApi.activate(c.id).subscribe({
      next: (x) => { this.act(`${x.contractNumber} activated.`); this.load(); },
      error: (err) => this.act(contractsError(err, 'The contract could not be activated.'))
    });
  }
  terminated(c: ContractDto) { this.terminating.set(null); this.act(`${c.contractNumber} terminated.`); this.load(); }
}
