import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Box, ChevronLeft, ChevronRight, ChevronsRight, CircleCheck, ClipboardList, EllipsisVertical, Grid2x2, List, LucideAngularModule, Pencil,
  Plus, Search, X
} from 'lucide-angular';
import { ChartSeries, ChartSlice, CartesianChart, DonutChart, MkPageHead, MkToast, RA_COLORS, RA_SERIES_COLORS, Toast, nextId, num } from '../../../kit';
import { CRUMB_ENGINE, CRUMB_ROOT, ChecklistTemplate, ChkTabs, catPill, nowIso, pageList, stamp, statusPill } from '../checklist-common';
import { ChecklistStore } from '../checklist-store';
import { ProcessLinks } from './process-links';
import {
  KEY_BENEFITS, MODULES, MODULE_CARDS, MONTHS, MONTH_SHARE, PAGE_SUBTITLE, PAGE_TITLE, REUSABLE, REUSE_TABS, ReusableTemplate, moduleIcon
} from './reusable-across-modules.data';

type DetailTab = 'Summary' | 'Mapped Modules' | 'Usage History';

interface MappingForm { id: string; code: string; name: string; category: string; status: ReusableTemplate['status']; modules: string[]; }

@Component({
  selector: 'sps-checklist-reusable-across-modules',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, ChkTabs, CartesianChart, DonutChart, ProcessLinks],
  templateUrl: './reusable-across-modules.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../checklist-common.css', './reusable-across-modules.css']
})
export class ReusableAcrossModulesPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(ChecklistStore);

  protected readonly crumbs = [CRUMB_ROOT, CRUMB_ENGINE, { label: 'Reusable Across Modules' }];
  protected readonly title = PAGE_TITLE;
  protected readonly subtitle = PAGE_SUBTITLE;
  protected readonly tabs = REUSE_TABS;
  protected readonly cards = MODULE_CARDS;
  protected readonly modules = computed(() => (this.store.api ? this.store.options().modules : MODULES));
  protected readonly moduleIcon = moduleIcon;
  protected readonly benefits = KEY_BENEFITS;
  protected readonly categories = computed(() => this.store.categories().map((c) => c.name));
  /** Templates a process link can use (archived ones show as Inactive) */
  protected readonly linkTemplates = computed(() =>
    this.store.templates().flatMap((t) => (t.code && t.status !== 'Inactive' ? [{ code: t.code, name: t.name }] : [])));
  protected readonly detailTabs: DetailTab[] = ['Summary', 'Mapped Modules', 'Usage History'];
  protected readonly I = { Box, ClipboardList, ChevronsRight, CircleCheck, Search, List, Grid2x2, Plus, Pencil, EllipsisVertical, ChevronLeft, ChevronRight, X };
  protected readonly catPill = catPill;
  protected readonly statusPill = statusPill;
  protected readonly stamp = stamp;
  protected readonly num = num;

  private readonly mockRows = signal<ReusableTemplate[]>(REUSABLE);
  /** Api mode: every template, and those mapped to a module (the others are open to all modules) */
  readonly allTemplates = computed(() => this.store.templates().map((t) => this.fromTemplate(t)));
  readonly rows = computed(() => (this.store.api ? this.allTemplates().filter((r) => r.modules.length) : this.mockRows()));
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
  readonly allPageChecked = computed(() => this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.id)));

  // ---- detail ----
  readonly selectedId = signal(this.rows()[0]?.id ?? '');
  readonly selected = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  readonly detailTab = signal<DetailTab>('Summary');
  readonly selectedHistory = computed(() => {
    const s = this.selected();
    if (!s) return [];
    if (this.store.api) return this.monthly((id) => id === s.id).reverse();
    const total = this.totalUsage(s);
    return MONTHS.map((m, i) => ({ month: `${m} 2026`, count: Math.round(total * MONTH_SHARE[i]!) })).reverse();
  });

  readonly historyPeak = computed(() => Math.max(1, ...this.selectedHistory().map((h) => h.count)));

  // ---- analytics ----
  readonly moduleUsage = computed(() => this.modules().map((m) => ({ module: m, usage: this.rows().reduce((s, r) => s + (r.usage[m] ?? 0), 0), templates: this.rows().filter((r) => r.modules.includes(m)).length })));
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
  readonly trend = computed(() => {
    if (!this.store.api) return MONTHS.map((month, i) => ({ month, count: Math.round(this.grandTotal() * MONTH_SHARE[i]!) }));
    const ids = new Set(this.rows().map((r) => r.id));
    return this.monthly((id) => ids.has(id));
  });
  readonly trendSeries = computed<ChartSeries[]>(() => [
    { name: 'Checklists', values: this.trend().map((m) => m.count), color: RA_COLORS.blue, type: 'line', area: true }
  ]);
  readonly months = computed(() => this.trend().map((m) => m.month));
  readonly reusedCount = computed(() => this.rows().filter((r) => r.modules.length > 1).length);

  // ---- drawer ----
  readonly drawer = signal(false);
  readonly form = signal<MappingForm>({ id: '', code: '', name: '', category: '', status: 'Draft', modules: [] });
  readonly isNew = signal(false);
  readonly tried = signal(false);
  private initial: MappingForm = { id: '', code: '', name: '', category: '', status: 'Draft', modules: [] };

  readonly errors = computed(() => {
    const f = this.form();
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Template name is required';
    if (!f.category) e['category'] = 'Select a category';
    if (!f.modules.length) e['modules'] = 'Map the template to at least one module';
    return e;
  });

  constructor() {
    this.store.load();
    if (this.store.api) effect(() => {
      const list = this.rows();
      untracked(() => { if (!list.some((r) => r.id === this.selectedId())) this.selectedId.set(list[0]?.id ?? ''); });
    });
  }

  private fromTemplate(t: ChecklistTemplate): ReusableTemplate {
    const usage: Record<string, number> = {};
    for (const u of this.store.usage()) {
      if (u.templateId !== t.id) continue;
      const module = this.modules().find((m) => m.toLowerCase() === u.module?.trim().toLowerCase()) ?? u.module ?? 'No module';
      usage[module] = (usage[module] ?? 0) + u.count;
    }
    return { id: t.id, code: t.code ?? t.id, name: t.name, category: t.category, modules: t.modules ?? [], status: t.status, updated: t.updated, version: t.version, usage };
  }

  /** Checklists started in each of the last six months, oldest first */
  private monthly(of: (templateId: string) => boolean): { month: string; count: number }[] {
    const now = new Date();
    return Array.from({ length: 6 }, (_, i) => {
      const d = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - 5 + i, 1));
      return {
        month: d.toLocaleDateString('en-GB', { month: 'short', year: 'numeric', timeZone: 'UTC' }),
        count: this.store.usage().filter((u) => of(u.templateId) && u.year === d.getUTCFullYear() && u.month === d.getUTCMonth() + 1).reduce((s, u) => s + u.count, 0)
      };
    });
  }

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

  select(r: ReusableTemplate): void { this.selectedId.set(r.id); this.menuFor.set(null); }

  toggleCheck(code: string): void {
    const next = new Set(this.checked());
    if (next.has(code)) next.delete(code); else next.add(code);
    this.checked.set(next);
  }

  toggleAllPage(): void {
    const next = new Set(this.checked());
    const all = this.allPageChecked();
    for (const r of this.paged()) { if (all) next.delete(r.id); else next.add(r.id); }
    this.checked.set(next);
  }

  toggleMenu(code: string, e: Event): void {
    e.stopPropagation();
    this.menuFor.set(this.menuFor() === code ? null : code);
  }

  /** The toolbar button: the selected template, or the first one when none is mapped yet */
  manageMapping(): void { this.openMapping(this.selected() ?? (this.store.api ? this.allTemplates()[0] : undefined)); }

  openMapping(r?: ReusableTemplate): void {
    const target = r ?? null;
    this.isNew.set(!target);
    this.initial = target
      ? { id: target.id, code: target.code, name: target.name, category: target.category, status: target.status, modules: [...target.modules] }
      : { id: '', code: nextId(this.rows().map((x) => x.code), 'CHK-', 5), name: '', category: '', status: 'Draft', modules: [] };
    this.form.set({ ...this.initial, modules: [...this.initial.modules] });
    this.tried.set(false);
    this.drawer.set(true);
    this.menuFor.set(null);
  }

  /** Switch the drawer to another existing template */
  readonly pickable = computed(() => (this.store.api ? this.allTemplates() : this.rows()));
  pickTemplate(id: string): void {
    const r = this.pickable().find((x) => x.id === id);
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
    const ordered = this.modules().filter((m) => f.modules.includes(m));
    if (this.store.api) {
      const name = f.name.trim();
      if (this.isNew()) {
        this.store.createTemplate({ name, category: f.category, status: f.status, modules: ordered, applicableTo: this.store.options().applicableTo[0] }, (id) => {
          this.drawer.set(false);
          this.selectedId.set(id);
          this.page.set(1);
          this.toast.show(`${this.selected()?.code ?? name} created and mapped to ${ordered.length} module(s)`);
        });
      } else {
        this.store.saveMapping(f.id, { templateName: name, category: f.category, status: f.status, modules: ordered }, () => {
          this.drawer.set(false);
          this.selectedId.set(f.id);
          this.toast.show(`Module mapping saved for ${f.code}`);
        });
      }
      return;
    }
    if (this.isNew()) {
      const r: ReusableTemplate = { id: f.code, code: f.code, name: f.name.trim(), category: f.category, status: f.status, modules: ordered, updated: at, version: 'v1.0', usage: {} };
      this.mockRows.set([r, ...this.rows()]);
      this.selectedId.set(r.id);
      this.page.set(1);
      this.toast.show(`${r.code} created and mapped to ${ordered.length} module(s)`);
    } else {
      this.mockRows.set(this.rows().map((r) => r.code === f.code
        ? { ...r, name: f.name.trim(), category: f.category, status: f.status, modules: ordered, updated: at, usage: this.keepUsage(r.usage, ordered) }
        : r));
      this.selectedId.set(f.id);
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
    const modules = this.modules().filter((x) => (x === m ? !on : r.modules.includes(x)));
    const done = () => this.toast.show(`${r.code} ${on ? 'unmapped from' : 'mapped to'} ${m}`);
    if (this.store.api) { this.store.saveMapping(r.id, { modules }, done); return; }
    this.mockRows.set(this.rows().map((x) => (x.code === r.code ? { ...x, modules, usage: this.keepUsage(x.usage, modules), updated: nowIso() } : x)));
    done();
  }

  toggleActive(r: ReusableTemplate): void {
    const status = r.status === 'Active' ? 'Inactive' : 'Active';
    const template = this.store.api ? this.store.templates().find((t) => t.id === r.id) : undefined;
    if (template) {
      this.menuFor.set(null);
      this.store.toggleTemplate(template, () => this.toast.show(`${r.code} ${status === 'Active' ? 'activated' : 'deactivated'}`));
      return;
    }
    this.mockRows.set(this.rows().map((x) => (x.code === r.code ? { ...x, status, updated: nowIso() } : x)));
    this.menuFor.set(null);
    this.toast.show(`${r.code} ${status === 'Active' ? 'activated' : 'deactivated'}`);
  }

  publishVersion(r: ReusableTemplate): void {
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.publish(r.id, undefined, (label) => this.toast.show(`${r.name} published as ${label} to ${r.modules.length} module(s)`));
      return;
    }
    const [major, minor] = r.version.replace('v', '').split('.').map(Number) as [number, number];
    const version = `v${major}.${minor + 1}`;
    this.mockRows.set(this.rows().map((x) => (x.code === r.code ? { ...x, version, status: 'Active', updated: nowIso() } : x)));
    this.menuFor.set(null);
    this.toast.show(`${r.name} published as ${version} to ${r.modules.length} module(s)`);
  }

  /** Api mode: the template itself stays, open to every module again */
  remove(r: ReusableTemplate): void {
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.removeMapping(r.id, () => { this.goPage(this.page()); this.toast.show(`${r.code} removed from reusable templates`); });
      return;
    }
    this.mockRows.set(this.rows().filter((x) => x.code !== r.code));
    if (this.selectedId() === r.id) this.selectedId.set(this.rows()[0]?.id ?? '');
    this.menuFor.set(null);
    this.goPage(this.page());
    this.toast.show(`${r.code} removed from reusable templates`);
  }

  closeMenus(): void { this.menuFor.set(null); }
}
