import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Box, ChevronLeft, ChevronRight, ChevronsRight, CircleCheck, ClipboardList, EllipsisVertical, Grid2x2, List, LucideAngularModule, Pencil,
  Plus, Search, X
} from 'lucide-angular';
import { ChartSeries, ChartSlice, CartesianChart, DonutChart, MkPageHead, MkToast, RA_COLORS, RA_SERIES_COLORS, Toast, nextId, num } from '../../../kit';
import { CATEGORIES, CRUMB_ENGINE, CRUMB_ROOT, ChkTabs, catPill, nowIso, pageList, stamp, statusPill } from '../checklist-common';
import {
  KEY_BENEFITS, MODULES, MODULE_CARDS, MODULE_ICONS, MONTHS, MONTH_SHARE, PAGE_SUBTITLE, PAGE_TITLE, REUSABLE, REUSE_TABS, ReusableTemplate
} from './reusable-across-modules.data';

type DetailTab = 'Summary' | 'Mapped Modules' | 'Usage History';

interface MappingForm { code: string; name: string; category: string; status: ReusableTemplate['status']; modules: string[]; }

@Component({
  selector: 'sps-checklist-reusable-across-modules',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, ChkTabs, CartesianChart, DonutChart],
  templateUrl: './reusable-across-modules.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../checklist-common.css', './reusable-across-modules.css']
})
export class ReusableAcrossModulesPage {
  private readonly toast = inject(Toast);

  protected readonly crumbs = [CRUMB_ROOT, CRUMB_ENGINE, { label: 'Reusable Across Modules' }];
  protected readonly title = PAGE_TITLE;
  protected readonly subtitle = PAGE_SUBTITLE;
  protected readonly tabs = REUSE_TABS;
  protected readonly cards = MODULE_CARDS;
  protected readonly modules = MODULES;
  protected readonly moduleIcons = MODULE_ICONS;
  protected readonly benefits = KEY_BENEFITS;
  protected readonly categories = CATEGORIES.map((c) => c.name);
  protected readonly detailTabs: DetailTab[] = ['Summary', 'Mapped Modules', 'Usage History'];
  protected readonly I = { Box, ClipboardList, ChevronsRight, CircleCheck, Search, List, Grid2x2, Plus, Pencil, EllipsisVertical, ChevronLeft, ChevronRight, X };
  protected readonly catPill = catPill;
  protected readonly statusPill = statusPill;
  protected readonly stamp = stamp;
  protected readonly num = num;

  readonly rows = signal<ReusableTemplate[]>(REUSABLE);
  readonly tab = signal('usage');

  readonly search = signal('');
  readonly module = signal('');
  readonly category = signal('');
  readonly status = signal('');
  readonly view = signal<'list' | 'grid'>('list');
  readonly page = signal(1);
  readonly pageSize = signal(10);
  readonly checked = signal<Set<string>>(new Set());
  readonly menuFor = signal<string | null>(null);

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.rows().filter((r) =>
      (!q || `${r.code} ${r.name} ${r.category}`.toLowerCase().includes(q)) &&
      // The "Operations / WIP" card covers both chips
      (!this.module() || r.modules.includes(this.module()) || (this.module() === 'Operations' && r.modules.includes('WIP'))) &&
      (!this.category() || r.category === this.category()) &&
      (!this.status() || r.status === this.status()));
  });
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly paged = computed(() => {
    const start = (Math.min(this.page(), this.totalPages()) - 1) * this.pageSize();
    return this.filtered().slice(start, start + this.pageSize());
  });
  readonly pages = computed(() => pageList(this.page(), this.totalPages()));
  readonly rangeLabel = computed(() => {
    const n = this.filtered().length;
    if (!n) return 'Showing 0 of 0';
    const start = (Math.min(this.page(), this.totalPages()) - 1) * this.pageSize();
    return `Showing ${start + 1} – ${Math.min(start + this.pageSize(), n)} of ${n}`;
  });
  readonly allPageChecked = computed(() => this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.code)));

  // ---- detail ----
  readonly selectedCode = signal(REUSABLE[0]!.code);
  readonly selected = computed(() => this.rows().find((r) => r.code === this.selectedCode()) ?? null);
  readonly detailTab = signal<DetailTab>('Summary');
  readonly selectedHistory = computed(() => {
    const s = this.selected();
    if (!s) return [];
    const total = this.totalUsage(s);
    return MONTHS.map((m, i) => ({ month: `${m} 2026`, count: Math.round(total * MONTH_SHARE[i]!) })).reverse();
  });

  // ---- analytics ----
  readonly moduleUsage = computed(() => this.modules.map((m) => ({ module: m, usage: this.rows().reduce((s, r) => s + (r.usage[m] ?? 0), 0), templates: this.rows().filter((r) => r.modules.includes(m)).length })));
  readonly moduleSeries = computed<ChartSeries[]>(() => [
    { name: 'Checklists generated', values: this.moduleUsage().map((m) => m.usage), color: RA_COLORS.purple, type: 'bar' },
    { name: 'Templates mapped', values: this.moduleUsage().map((m) => m.templates), color: RA_COLORS.orange, type: 'line', axis: 'right' }
  ]);
  readonly categorySlices = computed<ChartSlice[]>(() => {
    const totals = new Map<string, number>();
    for (const r of this.rows()) totals.set(r.category, (totals.get(r.category) ?? 0) + this.totalUsage(r));
    return [...totals.entries()].filter(([, v]) => v > 0).sort((a, b) => b[1] - a[1])
      .map(([name, value], i) => ({ name, value, color: RA_SERIES_COLORS[i % RA_SERIES_COLORS.length]! }));
  });
  readonly grandTotal = computed(() => this.rows().reduce((s, r) => s + this.totalUsage(r), 0));
  readonly trendSeries = computed<ChartSeries[]>(() => [
    { name: 'Checklists', values: MONTH_SHARE.map((f) => Math.round(this.grandTotal() * f)), color: RA_COLORS.blue, type: 'line', area: true }
  ]);
  readonly months = MONTHS;
  readonly reusedCount = computed(() => this.rows().filter((r) => r.modules.length > 1).length);

  // ---- drawer ----
  readonly drawer = signal(false);
  readonly form = signal<MappingForm>({ code: '', name: '', category: '', status: 'Draft', modules: [] });
  readonly isNew = signal(false);
  readonly tried = signal(false);
  private initial: MappingForm = { code: '', name: '', category: '', status: 'Draft', modules: [] };

  readonly errors = computed(() => {
    const f = this.form();
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Template name is required';
    if (!f.category) e['category'] = 'Select a category';
    if (!f.modules.length) e['modules'] = 'Map the template to at least one module';
    return e;
  });

  totalUsage(r: ReusableTemplate): number {
    return Object.values(r.usage).reduce((s, v) => s + v, 0);
  }

  usageOf(r: ReusableTemplate, module: string): number {
    return r.usage[module] || 0;
  }

  setFilter(which: 'search' | 'module' | 'category' | 'status', value: string): void {
    this[which].set(value);
    this.page.set(1);
  }

  pickModule(key: string): void {
    this.setFilter('module', this.module() === key ? '' : key);
    this.tab.set('usage');
  }

  goPage(p: number): void { this.page.set(Math.min(Math.max(1, p), this.totalPages())); }

  select(r: ReusableTemplate): void { this.selectedCode.set(r.code); this.menuFor.set(null); }

  toggleCheck(code: string): void {
    const next = new Set(this.checked());
    if (next.has(code)) next.delete(code); else next.add(code);
    this.checked.set(next);
  }

  toggleAllPage(): void {
    const next = new Set(this.checked());
    const all = this.allPageChecked();
    for (const r of this.paged()) { if (all) next.delete(r.code); else next.add(r.code); }
    this.checked.set(next);
  }

  toggleMenu(code: string, e: Event): void {
    e.stopPropagation();
    this.menuFor.set(this.menuFor() === code ? null : code);
  }

  openMapping(r?: ReusableTemplate): void {
    const target = r ?? null;
    this.isNew.set(!target);
    this.initial = target
      ? { code: target.code, name: target.name, category: target.category, status: target.status, modules: [...target.modules] }
      : { code: nextId(this.rows().map((x) => x.code), 'CHK-', 5), name: '', category: '', status: 'Draft', modules: [] };
    this.form.set({ ...this.initial, modules: [...this.initial.modules] });
    this.tried.set(false);
    this.drawer.set(true);
    this.menuFor.set(null);
  }

  /** Switch the drawer to another existing template */
  pickTemplate(code: string): void {
    const r = this.rows().find((x) => x.code === code);
    if (r) this.openMapping(r);
  }

  patch(p: Partial<MappingForm>): void { this.form.set({ ...this.form(), ...p }); }

  toggleFormModule(m: string): void {
    const mods = this.form().modules;
    this.patch({ modules: mods.includes(m) ? mods.filter((x) => x !== m) : [...mods, m] });
  }

  resetForm(): void { this.form.set({ ...this.initial, modules: [...this.initial.modules] }); this.tried.set(false); }

  saveMapping(): void {
    this.tried.set(true);
    if (Object.keys(this.errors()).length) return;
    const f = this.form();
    const at = nowIso();
    const ordered = this.modules.filter((m) => f.modules.includes(m));
    if (this.isNew()) {
      const r: ReusableTemplate = { code: f.code, name: f.name.trim(), category: f.category, status: f.status, modules: ordered, updated: at, version: 'v1.0', usage: {} };
      this.rows.set([r, ...this.rows()]);
      this.selectedCode.set(r.code);
      this.page.set(1);
      this.toast.show(`${r.code} created and mapped to ${ordered.length} module(s)`);
    } else {
      this.rows.set(this.rows().map((r) => r.code === f.code
        ? { ...r, name: f.name.trim(), category: f.category, status: f.status, modules: ordered, updated: at, usage: this.keepUsage(r.usage, ordered) }
        : r));
      this.selectedCode.set(f.code);
      this.toast.show(`Module mapping saved for ${f.code}`);
    }
    this.drawer.set(false);
  }

  /** Usage of unmapped modules is dropped; newly mapped modules start at zero */
  private keepUsage(usage: Record<string, number>, modules: string[]): Record<string, number> {
    return Object.fromEntries(modules.map((m) => [m, usage[m] ?? 0]));
  }

  /** Module Mapping matrix: toggle one cell */
  toggleCell(r: ReusableTemplate, m: string): void {
    const on = r.modules.includes(m);
    if (on && r.modules.length === 1) { this.toast.show('A template must stay mapped to at least one module'); return; }
    const modules = this.modules.filter((x) => (x === m ? !on : r.modules.includes(x)));
    this.rows.set(this.rows().map((x) => (x.code === r.code ? { ...x, modules, usage: this.keepUsage(x.usage, modules), updated: nowIso() } : x)));
    this.toast.show(`${r.code} ${on ? 'unmapped from' : 'mapped to'} ${m}`);
  }

  toggleActive(r: ReusableTemplate): void {
    const status = r.status === 'Active' ? 'Inactive' : 'Active';
    this.rows.set(this.rows().map((x) => (x.code === r.code ? { ...x, status, updated: nowIso() } : x)));
    this.menuFor.set(null);
    this.toast.show(`${r.code} ${status === 'Active' ? 'activated' : 'deactivated'}`);
  }

  publishVersion(r: ReusableTemplate): void {
    const [major, minor] = r.version.replace('v', '').split('.').map(Number) as [number, number];
    const version = `v${major}.${minor + 1}`;
    this.rows.set(this.rows().map((x) => (x.code === r.code ? { ...x, version, status: 'Active', updated: nowIso() } : x)));
    this.menuFor.set(null);
    this.toast.show(`${r.name} published as ${version} to ${r.modules.length} module(s)`);
  }

  remove(r: ReusableTemplate): void {
    this.rows.set(this.rows().filter((x) => x.code !== r.code));
    if (this.selectedCode() === r.code) this.selectedCode.set(this.rows()[0]?.code ?? '');
    this.menuFor.set(null);
    this.goPage(this.page());
    this.toast.show(`${r.code} removed from reusable templates`);
  }

  closeMenus(): void { this.menuFor.set(null); }
}
