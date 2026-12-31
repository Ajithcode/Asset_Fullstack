import { inject, Component, computed, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, Users, CircleCheck, Clock, TriangleAlert, Star, Handshake, Plus, Upload, Download, Settings, Pencil, EllipsisVertical,
  List, LayoutGrid, Search, ChevronLeft, ChevronRight, ChartColumn, ShieldCheck, Layers, FileText, Building2, Phone, Mail, Box, ExternalLink, User
} from 'lucide-angular';
import { VENDORS, Vendor, perfClass } from '../cw.data';

type Tab = 'register' | 'evaluation' | 'scorecard' | 'approvals' | 'categories' | 'reports';
type SubTab = 'profile' | 'contracts' | 'assets' | 'performance' | 'documents' | 'contacts';

import { SiteScopeService, siteIdOf, isMockMode } from 'shared-ui';
@Component({
  selector: 'app-vendor-management',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './vendor-management.html',
  styleUrls: ['../cw.css']
})
export class VendorManagement {
  /** Sample figures show only in mock mode; api mode has no backend data for this page yet. */
  readonly mock = isMockMode();
  readonly I = { Users, CircleCheck, Plus, Upload, Download, Settings, Pencil, EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, Building2, Phone, Mail, Box, ExternalLink, User, FileText };
  readonly perfClass = perfClass;
  readonly rows = signal<Vendor[]>(VENDORS);
  /** Site chosen in the header; rows naming no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  readonly kpis = computed(() => {
    const r = this.siteRows();
    const n = (f: (x: Vendor) => boolean) => r.filter(f).length;
    const pc = (n: number, t: number) => (t ? `(${(Math.round((n / t) * 1000) / 10).toFixed(1)}%)` : '');
    return [
      { label: 'Total Vendors', value: String(r.length), sub: '', tone: 'purple', icon: Users },
      { label: 'Active', value: String(n((x) => x.status === 'Active')), sub: pc(n((x) => x.status === 'Active'), r.length), tone: 'green', icon: CircleCheck },
      { label: 'Expiring Contracts (90D)', value: String(r.reduce((s, x) => s + (x.contracts > 1 ? 1 : 0), 0)), sub: '', tone: 'amber', icon: Clock },
      { label: 'Non-Compliant', value: String(n((x) => x.status === 'Non-Compliant')), sub: '', tone: 'red', icon: TriangleAlert },
      { label: 'Top Performing', value: String(n((x) => x.perf >= 95)), sub: '', tone: 'purple', icon: Star },
      { label: 'Under Evaluation', value: String(n((x) => x.status === 'Under Evaluation')), sub: '', tone: 'purple', icon: Handshake }
    ];
  });
  readonly tabs: { key: Tab; label: string; icon: typeof Users }[] = [
    { key: 'register', label: 'Vendor Register', icon: List }, { key: 'evaluation', label: 'Vendor Evaluation', icon: Star },
    { key: 'scorecard', label: 'Performance & Scorecard', icon: ChartColumn }, { key: 'approvals', label: 'Approvals & Compliance', icon: ShieldCheck },
    { key: 'categories', label: 'Vendor Categories', icon: Layers }, { key: 'reports', label: 'Reports', icon: FileText }
  ];

  tab = signal<Tab>('register'); sub = signal<SubTab>('profile'); view = signal<'list' | 'grid'>('list');
  search = signal(''); category = signal(''); status = signal('');
  page = signal(1); pageSize = signal(10); selectedId = signal('v1'); checked = signal<Set<string>>(new Set()); toast = signal('');
  readonly categories = [...new Set(VENDORS.map((x) => x.category))];

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.siteRows().filter((x) => (!this.category() || x.category === this.category()) && (!this.status() || x.status === this.status()) &&
      (!q || [x.code, x.name, x.category].some((t) => t.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageList = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((x) => x.id === this.selectedId()) ?? this.siteRows()[0]);
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((x) => this.checked().has(x.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));
  readonly byCategory = computed(() => this.categories.map((c) => ({ c, n: this.siteRows().filter((x) => x.category === c).length, avg: Math.round(this.siteRows().filter((x) => x.category === c).reduce((n, x) => n + x.perf, 0) / this.siteRows().filter((x) => x.category === c).length) })));

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((x) => (all ? s.delete(x.id) : s.add(x.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  stClass(s: string) { return s === 'Active' ? 'ok' : s === 'Under Evaluation' ? 'warn' : 'bad'; }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
}
