import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, ShieldCheck, FileText, CircleCheck, Hourglass, TriangleAlert, RefreshCw, CalendarDays, Plus, Download, Settings, Pencil, EllipsisVertical,
  List, LayoutGrid, Search, ChevronLeft, ChevronRight, Workflow, ChartColumn, Paperclip, Trash2, Check, Image, Clock, X
} from 'lucide-angular';
import { CLAIMS, Claim, CLAIM_STEPS, CLAIM_DOCS, claimStClass, inr } from '../cw.data';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';

type Tab = 'register' | 'raise' | 'workflow' | 'approvals' | 'analytics' | 'documents';

@Component({
  selector: 'app-claim-management',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './claim-management.html',
  styleUrls: ['../cw.css']
})
export class ClaimManagement {
  readonly I = { ShieldCheck, FileText, Plus, Download, Settings, Pencil, EllipsisVertical, List, LayoutGrid, Search, ChevronLeft, ChevronRight, Paperclip, Trash2, Check, Image, Clock, RefreshCw, X };
  readonly stClass = claimStClass; readonly inr = inr;
  readonly steps = CLAIM_STEPS; readonly docs = CLAIM_DOCS;
  readonly rows = signal<Claim[]>(CLAIMS);
  /** Site chosen in the header; rows naming no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));
  /** Date range chosen in the header: claims raised in it. */
  private readonly dateScope = inject(DateScopeService);
  readonly scoped = computed(() => this.siteRows().filter((x) => this.dateScope.matches(x.raised)));

  constructor() {
    effect(() => { this.dateScope.value(); untracked(() => { this.page.set(1); this.checked.set(new Set()); }); });
  }

  readonly kpis = computed(() => {
    const r = this.siteRows();
    const n = (f: (x: Claim) => boolean) => r.filter(f).length;
    const pc = (n: number, t: number) => (t ? `(${(Math.round((n / t) * 1000) / 10).toFixed(1)}%)` : '');
    return [
      { label: 'Total Claims', value: String(r.length), sub: '', tone: 'purple', icon: FileText },
      { label: 'Approved', value: String(n((x) => x.status === 'Approved')), sub: pc(n((x) => x.status === 'Approved'), r.length), tone: 'green', icon: CircleCheck },
      { label: 'In Progress', value: String(n((x) => x.status === 'In Progress')), sub: pc(n((x) => x.status === 'In Progress'), r.length), tone: 'amber', icon: Hourglass },
      { label: 'Rejected', value: String(n((x) => x.status === 'Rejected')), sub: pc(n((x) => x.status === 'Rejected'), r.length), tone: 'red', icon: TriangleAlert },
      { label: 'Closed', value: String(n((x) => x.status === 'Closed')), sub: pc(n((x) => x.status === 'Closed'), r.length), tone: 'purple', icon: RefreshCw },
      { label: 'Avg. Closure Time', value: r.length ? '4.2 Days' : '—', sub: '', tone: 'purple', icon: CalendarDays }
    ];
  });
  readonly tabs: { key: Tab; label: string; icon: typeof FileText }[] = [
    { key: 'register', label: 'Claim Register', icon: List }, { key: 'raise', label: 'Raise Claim', icon: Plus }, { key: 'workflow', label: 'Claim Workflow', icon: Workflow },
    { key: 'approvals', label: 'Approvals', icon: ShieldCheck }, { key: 'analytics', label: 'Claim Analytics', icon: ChartColumn }, { key: 'documents', label: 'Documents', icon: FileText }
  ];

  tab = signal<Tab>('register'); view = signal<'list' | 'grid'>('list');
  search = signal(''); type = signal(''); status = signal(''); vendor = signal(''); period = signal('6');
  page = signal(1); pageSize = signal(10); selectedId = signal('c1'); checked = signal<Set<string>>(new Set()); toast = signal('');
  readonly vendors = [...new Set(CLAIMS.map((x) => x.vendor))];

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const t = this.tab();
    return this.scoped().filter((x) => (!this.type() || x.type === this.type()) && (!this.status() || x.status === this.status()) && (!this.vendor() || x.vendor === this.vendor()) &&
      (t !== 'approvals' || x.status === 'Approved' || x.status === 'Rejected') && (t !== 'workflow' || x.status === 'In Progress') &&
      (!q || [x.no, x.asset, x.contractNo, x.vendor].some((s) => s.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageList = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((x) => x.id === this.selectedId()) ?? this.siteRows()[0]);
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((x) => this.checked().has(x.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));
  readonly byType = computed(() => ['Warranty', 'Service Contract', 'AMC'].map((c) => {
    const l = this.scoped().filter((x) => x.type === c); return { c, n: l.length, amt: l.reduce((n, x) => n + x.amount, 0) };
  }));

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((x) => (all ? s.delete(x.id) : s.add(x.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  stepState(i: number) { const s = this.sel().step; return i < s ? 'done' : i === s ? 'cur' : 'todo'; }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
}
