import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, FileText, CircleCheck, Clock, TriangleAlert, Wrench, CalendarDays, Plus, Upload, Download, Settings, Pencil,
  EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, ListChecks, Gauge, Ticket, Database, ChartColumn, CalendarClock
} from 'lucide-angular';
import { AMCS, Amc, inr, statusClass } from '../cw.data';
import { SiteScopeService, siteIdOf } from 'shared-ui';

type Tab = 'register' | 'schedule' | 'sla' | 'tickets' | 'cost' | 'reports';
type SubTab = 'details' | 'sla' | 'history' | 'documents';

@Component({
  selector: 'app-amc-service-contract',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './amc-service-contract.html',
  styleUrls: ['../cw.css']
})
export class AmcServiceContract {
  private router = inject(Router);
  /** Site chosen in the header; rows whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly I = { FileText, CircleCheck, Clock, TriangleAlert, Wrench, CalendarDays, Plus, Upload, Download, Settings, Pencil, EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, CalendarClock };
  readonly cls = statusClass; readonly inr = inr;
  readonly rows = signal<Amc[]>(AMCS);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  constructor() {
    effect(() => { this.siteScope.selected(); untracked(() => { this.page.set(1); this.checked.set(new Set()); }); });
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
      { label: 'Under Service', value: String(n((x) => x.breaches > 0)), sub: '', tone: 'purple', icon: Wrench },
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

  readonly assetTypes = [...new Set(AMCS.map((a) => a.assetType))];
  readonly vendors = [...new Set(AMCS.map((a) => a.vendor))];
  readonly locations = [...new Set(AMCS.map((a) => a.location))];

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
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((a) => this.checked().has(a.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));
  readonly totalValue = computed(() => this.filtered().reduce((n, a) => n + a.value, 0));

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((a) => (all ? s.delete(a.id) : s.add(a.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
  open() { this.router.navigateByUrl('/contracts-warranty/contract-details'); }
}
