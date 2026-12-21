import { inject, Component, computed, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, Layers, FileText, CircleCheck, Clock, TriangleAlert, Wrench, Calendar, CalendarDays, Plus, Upload, Download, Settings, Pencil,
  EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, ChartColumn, ShieldCheck, Box, Users, Headset, Truck, Gauge, Package,
  CircleX, Check, X, ExternalLink, Handshake
} from 'lucide-angular';
import { COVERAGE, CoverageItem, COVERAGE_TYPES, TERM_TEMPLATES, TERM_CLAUSES, typeClass, covClass } from './coverage-terms.data';

type Tab = 'register' | 'sla' | 'inclusions' | 'terms' | 'matrix' | 'reports';

import { SiteScopeService, siteIdOf } from 'shared-ui';
@Component({
  selector: 'app-coverage-terms',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './coverage-terms.html',
  styleUrls: ['../cw.css', './coverage-terms.css']
})
export class CoverageTerms {
  constructor(private router: Router) {}

  readonly I = { Plus, Upload, Download, Settings, Pencil, EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, Layers, Wrench, Check, X, ExternalLink, ShieldCheck, CircleCheck };
  readonly rowIcons = [Wrench, Wrench, Box, Users, Headset, Truck, Gauge, Package];
  readonly typeCls = typeClass;
  readonly cls = covClass;
  readonly types = COVERAGE_TYPES;
  readonly templates = TERM_TEMPLATES;
  readonly clauses = TERM_CLAUSES;
  readonly rows = signal<CoverageItem[]>(COVERAGE);
  /** Site chosen in the header; rows naming no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  readonly count = (s: CoverageItem['status']) => this.siteRows().filter((x) => x.status === s).length;
  readonly pct = (n: number) => ((n / this.siteRows().length) * 100).toFixed(1).replace(/\.0$/, '') + '%';
  readonly kpis = computed(() => {
    const t = this.siteRows().length, a = this.count('In Coverage'), p = this.count('Partial'), o = this.count('Out of Coverage');
    return [
      { label: 'Total Coverage Items', value: String(t), sub: '', tone: 'purple', icon: FileText },
      { label: 'In Coverage', value: String(a), sub: `(${this.pct(a)})`, tone: 'green', icon: CircleCheck },
      { label: 'Partial Coverage', value: String(p), sub: `(${this.pct(p)})`, tone: 'amber', icon: Clock },
      { label: 'Out of Coverage', value: String(o), sub: `(${this.pct(o)})`, tone: 'red', icon: TriangleAlert },
      { label: 'SLA Definitions', value: String(new Set(this.siteRows().map((x) => x.sla)).size), sub: '', tone: 'purple', icon: Wrench },
      { label: 'Term Templates', value: String(TERM_TEMPLATES.length * 2), sub: '', tone: 'purple', icon: Calendar }
    ];
  });
  readonly tabs: { key: Tab; label: string; icon: typeof FileText }[] = [
    { key: 'register', label: 'Coverage Register', icon: List }, { key: 'sla', label: 'SLA & Obligations', icon: ShieldCheck },
    { key: 'inclusions', label: 'Inclusions & Exclusions', icon: CircleCheck }, { key: 'terms', label: 'Terms & Conditions', icon: FileText },
    { key: 'matrix', label: 'Coverage Matrix', icon: CalendarDays }, { key: 'reports', label: 'Reports', icon: ChartColumn }
  ];

  tab = signal<Tab>('register'); view = signal<'list' | 'grid'>('list');
  search = signal(''); contract = signal(''); type = signal(''); sla = signal(''); status = signal('');
  page = signal(1); pageSize = signal(10); selectedId = signal('c1'); checked = signal<Set<string>>(new Set()); toast = signal(''); fullTerms = signal(false);
  readonly contracts = [...new Set(COVERAGE.map((x) => x.contract))];
  readonly slas = [...new Set(COVERAGE.map((x) => x.sla))];
  readonly assetTypes = [...new Set(COVERAGE.map((x) => x.assetType))];

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.siteRows().filter((x) => (!this.contract() || x.contract === this.contract()) && (!this.type() || x.type === this.type()) && (!this.sla() || x.sla === this.sla()) &&
      (!this.status() || x.status === this.status()) && (!q || [x.name, x.assetType, x.contract, x.sla].some((t) => t.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageList = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((x) => x.id === this.selectedId()) ?? this.siteRows()[0]);
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((x) => this.checked().has(x.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));
  readonly matrix = computed(() => this.assetTypes.map((a) => ({ asset: a, cells: COVERAGE_TYPES.map((t) => this.siteRows().filter((x) => x.assetType === a && x.type === t).length) })));
  readonly byType = computed(() => COVERAGE_TYPES.map((t) => ({ t, n: this.siteRows().filter((x) => x.type === t).length })));

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  select(id: string) { this.selectedId.set(id); this.fullTerms.set(false); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((x) => (all ? s.delete(x.id) : s.add(x.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  icon(x: CoverageItem) { return this.rowIcons[x.icon % this.rowIcons.length]; }
  openContract() { this.router.navigateByUrl('/contracts-warranty/contract-details'); }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
}
