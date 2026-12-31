import { inject, Component, computed, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, Settings, Layers, Hourglass, CalendarDays, TrendingUp, Download, List, LayoutGrid, Search, ChevronLeft, ChevronRight, ChartColumn, FileText,
  Eye, EllipsisVertical, Bell, TriangleAlert, Info, CircleCheck, Clock, ScrollText, Package, Activity, ChartBar
} from 'lucide-angular';
import { CONS, ConsRow, utilPct, CONS_SERVICES, CONS_MONTHS, CONS_CUM, CONS_ALERTS } from '../cw.data';

type Tab = 'overview' | 'contract' | 'asset' | 'service' | 'trends';

import { SiteScopeService, siteIdOf, isMockMode } from 'shared-ui';
@Component({
  selector: 'app-contract-consumption',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './contract-consumption.html',
  styleUrls: ['../cw.css', '../cw2.css']
})
export class ContractConsumption {
  /** Sample figures show only in mock mode; api mode has no backend data for this page yet. */
  readonly mock = isMockMode();
  readonly I = { CircleCheck, Clock, Settings, Download, List, LayoutGrid, Search, ChevronLeft, ChevronRight, Eye, EllipsisVertical, Bell, FileText, CalendarDays, ChartColumn, Hourglass, TriangleAlert, Info };
  readonly util = utilPct; readonly services = CONS_SERVICES; readonly months = CONS_MONTHS;
  readonly rows = signal<ConsRow[]>(CONS);
  /** Site chosen in the header; rows naming no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  readonly kpis = computed(() => {
    const r = this.siteRows();
    const ent = r.reduce((s, x) => s + x.entitlement, 0);
    const used = r.reduce((s, x) => s + x.consumed, 0);
    const f = (n: number) => n.toLocaleString('en-IN');
    const pct = (n: number) => (ent ? (Math.round((n / ent) * 1000) / 10).toFixed(1) : '0.0');
    const avg = Math.round(used / 12);
    const proj = Math.min(ent, avg * 12 + Math.round(avg * 2));
    return [
      { label: 'Total Entitlement', value: f(ent), sub: 'Units', tone: 'purple', icon: Settings },
      { label: 'Consumed', value: f(used), sub: `Units (${pct(used)}%)`, tone: 'green', icon: Layers },
      { label: 'Remaining', value: f(ent - used), sub: `Units (${pct(ent - used)}%)`, tone: 'amber', icon: Hourglass },
      { label: 'Avg. Consumption / Month', value: f(avg), sub: 'Units', tone: 'purple', icon: CalendarDays },
      { label: 'Projected Utilization', value: f(proj), sub: `Units (${pct(proj)}%)`, tone: 'purple', icon: TrendingUp }
    ];
  });
  readonly tabs: { key: Tab; label: string; icon: typeof List }[] = [
    { key: 'overview', label: 'Consumption Overview', icon: List }, { key: 'contract', label: 'Consumption by Contract', icon: ScrollText },
    { key: 'asset', label: 'Consumption by Asset', icon: Package }, { key: 'service', label: 'Service Utilization', icon: Activity }, { key: 'trends', label: 'Consumption Trends', icon: ChartBar }
  ];

  /* donut backgrounds */
  readonly overallBg = 'conic-gradient(#5b21b6 0 67.5%, #d9d6e0 0)';
  readonly serviceBg = (() => { let a = 0; return 'conic-gradient(' + CONS_SERVICES.map((s) => { const f = a; a += s.pct; return `${s.color} ${f}% ${a}%`; }).join(',') + ')'; })();
  readonly alerts = CONS_ALERTS;
  alertIcon(t: string) { return t === 'bad' ? TriangleAlert : t === 'warn' ? TriangleAlert : Info; }

  /* trend chart geometry: viewBox 300x170, plot x 42..292, y 8..138, y max 2500 */
  readonly yTicks = [0, 500, 1000, 1500, 2000, 2500].map((v) => ({ v: v.toLocaleString('en-US'), y: 138 - (v / 2500) * 130 }));
  readonly pts = CONS_CUM.map((v, i) => ({ x: 42 + (i * 250) / 11, y: 138 - (v / 2500) * 130 }));
  readonly line = this.pts.map((p) => `${p.x},${p.y}`).join(' ');
  readonly area = `42,138 ${this.line} 292,138`;
  readonly limitY = 138 - (2400 / 2500) * 130;

  tab = signal<Tab>('overview'); view = signal<'list' | 'grid'>('list');
  search = signal(''); contract = signal(''); serviceType = signal(''); assetType = signal(''); status = signal(''); range = signal('2026');
  page = signal(1); pageSize = signal(10); selectedId = signal('k1'); checked = signal<Set<string>>(new Set()); toast = signal('');
  readonly contracts = CONS.map((x) => x.no);
  readonly serviceTypes = [...new Set(CONS.map((x) => x.serviceType))];
  readonly assetTypes = [...new Set(CONS.map((x) => x.assetType))];

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.siteRows().filter((x) => (!this.contract() || x.no === this.contract()) && (!this.serviceType() || x.serviceType === this.serviceType()) &&
      (!this.assetType() || x.assetType === this.assetType()) && (!this.status() || x.status === this.status()) &&
      (!q || [x.no, x.name, x.service, x.assetType].some((t) => t.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageList = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((x) => x.id === this.selectedId()) ?? this.siteRows()[0]);
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((x) => this.checked().has(x.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));
  readonly byAsset = computed(() => this.assetTypes.map((a) => { const l = this.siteRows().filter((x) => x.assetType === a); const e = l.reduce((n, x) => n + x.entitlement, 0); const c = l.reduce((n, x) => n + x.consumed, 0); return { a, e, c, u: Math.round((c / e) * 1000) / 10 }; }));
  readonly monthly = CONS_CUM.map((v, i) => ({ m: CONS_MONTHS[i], used: i === 0 ? v : v - CONS_CUM[i - 1], cum: v }));

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((x) => (all ? s.delete(x.id) : s.add(x.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  uClass(x: ConsRow) { return x.status === 'At Risk' ? 'warn' : ''; }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
}
