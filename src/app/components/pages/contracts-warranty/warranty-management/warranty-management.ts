import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, ShieldCheck, CircleCheck, Clock, TriangleAlert, FileText, Wrench, Plus, Upload, Download, Settings,
  Pencil, EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, RefreshCw, CalendarClock, ChartColumn, ClipboardCheck
} from 'lucide-angular';
import { WARRANTIES, Warranty, statusClass } from '../cw.data';
import { SiteScopeService, siteIdOf } from 'shared-ui';

type Tab = 'register' | 'claims' | 'expiry' | 'coverage' | 'reports';
type SubTab = 'details' | 'claims' | 'history' | 'documents';

@Component({
  selector: 'app-warranty-management',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './warranty-management.html',
  styleUrls: ['../cw.css']
})
export class WarrantyManagement {
  private router = inject(Router);
  /** Site chosen in the header; rows whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly I = { ShieldCheck, CircleCheck, Clock, TriangleAlert, FileText, Wrench, Plus, Upload, Download, Settings, Pencil, EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, RefreshCw, CalendarClock, ChartColumn, ClipboardCheck };
  readonly cls = statusClass;
  readonly rows = signal<Warranty[]>(WARRANTIES);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  constructor() {
    effect(() => { this.siteScope.selected(); untracked(() => { this.page.set(1); this.checked.set(new Set()); }); });
  }

  readonly kpis = computed(() => {
    const r = this.siteRows();
    const n = (f: (x: Warranty) => boolean) => r.filter(f).length;
    const pc = (n: number, t: number) => (t ? `(${(Math.round((n / t) * 1000) / 10).toFixed(1)}%)` : '');
    return [
      { label: 'Total Warranties', value: String(r.length), sub: '', tone: 'purple', icon: ShieldCheck },
      { label: 'Active', value: String(n((x) => x.status === 'Active')), sub: pc(n((x) => x.status === 'Active'), r.length), tone: 'green', icon: CircleCheck },
      { label: 'Expiring (Next 90 Days)', value: String(n((x) => x.status === 'Expiring')), sub: pc(n((x) => x.status === 'Expiring'), r.length), tone: 'amber', icon: Clock },
      { label: 'Expired', value: String(n((x) => x.status === 'Expired')), sub: pc(n((x) => x.status === 'Expired'), r.length), tone: 'red', icon: TriangleAlert },
      { label: 'Open Claims', value: String(r.reduce((s, x) => s + x.claims, 0)), sub: '', tone: 'purple', icon: FileText },
      { label: 'In Warranty Service', value: String(n((x) => x.claims > 1)), sub: '', tone: 'purple', icon: Wrench }
    ];
  });
  readonly tabs: { key: Tab; label: string; icon: typeof ShieldCheck }[] = [
    { key: 'register', label: 'Warranty Register', icon: ShieldCheck }, { key: 'claims', label: 'Warranty Claims', icon: ClipboardCheck },
    { key: 'expiry', label: 'Expiry & Renewal', icon: CalendarClock }, { key: 'coverage', label: 'Coverage & Terms', icon: FileText },
    { key: 'reports', label: 'Reports & Analytics', icon: ChartColumn }
  ];

  tab = signal<Tab>('register'); sub = signal<SubTab>('details'); view = signal<'list' | 'grid'>('list');
  search = signal(''); status = signal(''); category = signal(''); manufacturer = signal(''); location = signal('');
  page = signal(1); pageSize = signal(10); selectedId = signal('w1'); checked = signal<Set<string>>(new Set()); toast = signal('');

  readonly categories = [...new Set(WARRANTIES.map((w) => w.category))];
  readonly manufacturers = [...new Set(WARRANTIES.map((w) => w.manufacturer))];
  readonly locations = [...new Set(WARRANTIES.map((w) => w.location))];

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase(), t = this.tab();
    return this.siteRows().filter((w) =>
      (t !== 'claims' || w.claims > 0) && (t !== 'expiry' || w.status !== 'Active') &&
      (!this.status() || w.status === this.status()) && (!this.category() || w.category === this.category()) &&
      (!this.manufacturer() || w.manufacturer === this.manufacturer()) && (!this.location() || w.location === this.location()) &&
      (!q || [w.assetId, w.asset, w.warrantyNo, w.manufacturer].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageList = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((w) => w.id === this.selectedId()) ?? this.siteRows()[0] ?? this.rows()[0]);
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((w) => this.checked().has(w.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));
  readonly stats = computed(() => ({
    active: this.siteRows().filter((w) => w.status === 'Active').length, expiring: this.siteRows().filter((w) => w.status === 'Expiring').length,
    expired: this.siteRows().filter((w) => w.status === 'Expired').length, claims: this.siteRows().reduce((n, w) => n + w.claims, 0)
  }));

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((w) => (all ? s.delete(w.id) : s.add(w.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
  viewContract() { this.router.navigateByUrl('/contracts-warranty/contract-details'); }
}
