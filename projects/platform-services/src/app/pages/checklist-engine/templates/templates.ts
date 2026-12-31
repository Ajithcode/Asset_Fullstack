import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowDown, ArrowUp, Ban, CircleCheck, CircleCheckBig, ChevronLeft, ChevronRight, ClipboardList, Clock, Copy, Download, EllipsisVertical, FileText,
  GitBranch, GitFork, Grid2x2, Layers, List, LucideAngularModule, Pencil, Plus, Search, SquarePen, Trash2, Upload, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, downloadCsv, nextId, num } from '../../../kit';
import {
  ApplicableTo, CRUMB_ENGINE, CRUMB_ROOT, ChecklistTemplate, ChkTabs,
  ITEM_TYPE_ICONS, TEMPLATE_ICONS, TemplateStatus, catPill, localIso, nowIso, pageList, parseCsv, readPickedFile, stamp, statusPill, templateItems
} from '../checklist-common';
import { ApiDraft, TemplateBody, draftItems, newVersionLabel } from '../checklist-api';
import { batchText } from '../../../shared/platform-api';
import { ChecklistStore } from '../checklist-store';
import { CSV_HEADERS, DETAIL_TABS, DetailTab, IO_JOBS, IoJob, PAGE_SUBTITLE, PAGE_TITLE, STATUSES, TEMPLATE_TABS, USAGE_TARGETS } from './templates.data';

interface TemplateForm { name: string; category: string; applicableTo: ApplicableTo; version: string; status: TemplateStatus; frequency: string; items: number; description: string; }

const EMPTY_FORM: TemplateForm = { name: '', category: '', applicableTo: 'Asset', version: 'v1.0', status: 'Draft', frequency: 'Daily', items: 10, description: '' };

const localDate = (iso: string): string => localIso(new Date(iso)).slice(0, 10);

@Component({
  selector: 'sps-checklist-templates',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, ChkTabs],
  templateUrl: './templates.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../checklist-common.css', './templates.css']
})
export class ChecklistTemplatesPage {
  protected readonly store = inject(ChecklistStore);
  private readonly toast = inject(Toast);

  protected readonly crumbs = [CRUMB_ROOT, CRUMB_ENGINE, { label: 'Templates' }];
  protected readonly title = PAGE_TITLE;
  protected readonly subtitle = PAGE_SUBTITLE;
  protected readonly tabs = TEMPLATE_TABS;
  protected readonly detailTabs = DETAIL_TABS;
  protected readonly statuses = STATUSES;
  protected readonly icons = TEMPLATE_ICONS;
  protected readonly typeIcons = ITEM_TYPE_ICONS;
  protected readonly I = { ClipboardList, Plus, Search, List, Grid2x2, Pencil, Copy, EllipsisVertical, GitFork, Ban, CircleCheck, CircleCheckBig, ChevronLeft, ChevronRight, Download, Upload, X, ArrowUp, ArrowDown, Trash2, GitBranch };
  protected readonly catPill = catPill;
  protected readonly statusPill = statusPill;
  protected readonly stamp = stamp;
  protected readonly num = num;

  readonly templates = this.store.templates;
  readonly categories = this.store.categories;
  readonly tab = signal('templates');

  // ---- list filters / paging ----
  readonly search = signal('');
  readonly category = signal('');
  readonly status = signal('');
  readonly view = signal<'list' | 'grid'>('list');
  readonly page = signal(1);
  readonly pageSize = signal(10);
  readonly checked = signal<Set<string>>(new Set());
  readonly menuFor = signal<string | null>(null);

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.templates().filter((t) =>
      (!q || `${t.name} ${t.category} ${t.applicableTo} ${t.code ?? t.id} ${t.frequency}`.toLowerCase().includes(q)) &&
      (!this.category() || t.category === this.category()) &&
      (!this.status() || t.status === this.status()));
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
  readonly allPageChecked = computed(() => this.paged().length > 0 && this.paged().every((t) => this.checked().has(t.id)));

  readonly kpis = computed<Kpi[]>(() => {
    const t = this.templates();
    return [
      { label: 'Total Templates', value: num(t.length), icon: Layers, tone: 'white' },
      { label: 'Active Templates', value: num(t.filter((x) => x.status === 'Active').length), icon: CircleCheck, tone: 'white' },
      { label: 'Draft Templates', value: num(t.filter((x) => x.status === 'Draft').length), icon: SquarePen, tone: 'white' },
      { label: 'In Use (Assignments)', value: num(t.reduce((s, x) => s + x.assignments, 0)), icon: Clock, tone: 'white' },
      { label: 'Total Items', value: num(t.reduce((s, x) => s + x.items, 0)), icon: FileText, tone: 'white' },
      { label: 'Categories', value: num(this.categories().length), icon: GitFork, tone: 'white' }
    ];
  });

  // ---- detail panel ----
  readonly selectedId = signal<string>(this.templates()[0]?.id ?? '');
  readonly selected = computed(() => this.templates().find((t) => t.id === this.selectedId()) ?? null);
  readonly detailTab = signal<DetailTab>('Details');
  /** Api mode: loaded when a template is selected; null until then */
  readonly detail = computed(() => { const d = this.store.detail(); return d?.id === this.selectedId() ? d : null; });
  readonly selectedItems = computed(() => {
    if (this.store.api) { const d = this.detail(); return d ? draftItems(d.draft) : []; }
    const s = this.selected(); return s ? templateItems(s) : [];
  });
  /** Api mode: problems the server finds in the selected template's draft */
  readonly issues = computed(() => this.detail()?.issues ?? []);
  readonly outdated = computed(() => this.detail()?.outdated.length ?? 0);

  protected checkTemplate(): void {
    const id = this.selectedId();
    if (!id) return;
    this.store.validateTemplate(id, (issues) => {
      const errors = issues.filter((i) => i.severity === 'Error').length;
      this.toast.show(issues.length ? `${errors} error(s), ${issues.length - errors} warning(s) found` : 'No problems found – the template can be published');
    });
  }

  protected refreshItems(): void {
    const id = this.selectedId();
    if (!id) return;
    this.store.refreshItems(id, () => this.toast.show('Library items brought up to date in the draft'));
  }

  readonly history = computed(() => (this.store.api ? this.detail()?.history : this.selected()?.history) ?? []);
  readonly usage = computed(() => {
    if (this.store.api) {
      return (this.detail()?.usage ?? []).map((u) => ({ name: `${u.module} › ${u.context}`, site: u.assetCategory ?? 'All', due: u.nextDue ? stamp(localDate(u.nextDue)) : '—' }));
    }
    const s = this.selected();
    if (!s) return [];
    return Array.from({ length: s.assignments }, (_, i) => {
      const target = USAGE_TARGETS[(i + s.items) % USAGE_TARGETS.length]!;
      return { ...target, name: i >= USAGE_TARGETS.length ? `${target.name} #${i + 1}` : target.name, due: `${String(2 + ((i * 3) % 27)).padStart(2, '0')} Dec 2026` };
    });
  });

  // ---- other tabs ----
  readonly libraryCategory = signal('');
  readonly library = computed(() => this.templates().filter((t) => t.status === 'Active' && (!this.libraryCategory() || t.category === this.libraryCategory())));
  readonly categoryRows = computed(() => this.categories().map((c) => {
    const rows = this.templates().filter((t) => t.category === c.name);
    return { ...c, templates: rows.length, active: rows.filter((t) => t.status === 'Active').length, items: rows.reduce((s, t) => s + t.items, 0), assignments: rows.reduce((s, t) => s + t.assignments, 0) };
  }));
  readonly newCategory = signal({ name: '', description: '' });
  readonly categoryTried = signal(false);
  readonly versionSearch = signal('');
  readonly allVersions = computed(() => {
    const q = this.versionSearch().trim().toLowerCase();
    return this.templates()
      .flatMap((t) => t.versions.map((v, i) => ({ ...v, template: t.name, id: t.id, current: i === 0 })))
      .filter((v) => !q || `${v.template} ${v.version} ${v.by}`.toLowerCase().includes(q))
      .sort((a, b) => b.date.localeCompare(a.date));
  });
  private readonly mockJobs = signal<IoJob[]>(IO_JOBS);
  readonly jobs = computed<IoJob[]>(() => (this.store.api ? this.store.transfers().map((t) => ({ ...t, at: t.at ?? '', by: t.by ?? '—' })) : this.mockJobs()));

  // ---- drawer form ----
  readonly drawer = signal<'new' | 'edit' | null>(null);
  readonly form = signal<TemplateForm>({ ...EMPTY_FORM });
  readonly tried = signal(false);
  private initialForm: TemplateForm = { ...EMPTY_FORM };
  readonly confirmDelete = signal<string | null>(null);

  // ---- items of the draft (api mode) ----
  readonly draft = signal<ApiDraft | null>(null);
  readonly draftChanged = signal(false);
  readonly formItems = computed(() => { const d = this.draft(); return d ? draftItems(d, this.store.items()) : []; });
  readonly itemSearch = signal('');
  readonly itemMatches = computed(() => {
    const q = this.itemSearch().trim().toLowerCase();
    const used = new Set((this.draft()?.sections ?? []).flatMap((s) => s.items.map((i) => i.libraryItemId)));
    return this.store.items().filter((i) => i.active && !used.has(i.id) && (!q || `${i.code} ${i.name} ${i.category}`.toLowerCase().includes(q))).slice(0, 8);
  });

  constructor() {
    this.store.load();
    if (!this.store.api) return;
    effect(() => {
      const list = this.templates();
      untracked(() => { if (!list.some((t) => t.id === this.selectedId())) this.selectedId.set(list[0]?.id ?? ''); });
    });
    effect(() => { const id = this.selectedId(); untracked(() => this.store.loadDetail(id)); });
  }

  private changeDraft(change: (sections: ApiDraft['sections']) => void): void {
    const d = structuredClone(this.draft() ?? { sections: [] }) as ApiDraft;
    change(d.sections);
    this.draft.set(d);
    this.draftChanged.set(true);
    const count = d.sections.reduce((n, s) => n + s.items.length, 0);
    if (count) this.patchForm({ items: count });
  }

  /** At the end of the last section */
  addItem(libraryItemId: string): void {
    this.changeDraft((sections) => {
      if (!sections.length) sections.push({ key: 's1', title: 'General', items: [] });
      sections[sections.length - 1]!.items.push({ key: '', libraryItemId, definition: null });
    });
  }

  removeItem(section: number, index: number): void { this.changeDraft((sections) => sections[section]!.items.splice(index, 1)); }

  /** Within its section */
  moveItem(section: number, index: number, by: 1 | -1): void {
    this.changeDraft((sections) => {
      const items = sections[section]!.items;
      if (!items[index + by]) return;
      [items[index], items[index + by]] = [items[index + by]!, items[index]!];
    });
  }

  noItemsText(): string {
    return this.store.api && !this.detail() ? 'Loading…' : 'No items chosen yet – edit the template to add them.';
  }

  setFilter(which: 'search' | 'category' | 'status', value: string): void {
    this[which].set(value);
    this.page.set(1);
  }

  goPage(p: number): void { this.page.set(Math.min(Math.max(1, p), this.totalPages())); }

  select(t: ChecklistTemplate): void {
    this.selectedId.set(t.id);
    this.menuFor.set(null);
  }

  toggleCheck(id: string): void {
    const next = new Set(this.checked());
    if (next.has(id)) next.delete(id); else next.add(id);
    this.checked.set(next);
  }

  toggleAllPage(): void {
    const next = new Set(this.checked());
    const all = this.allPageChecked();
    for (const t of this.paged()) { if (all) next.delete(t.id); else next.add(t.id); }
    this.checked.set(next);
  }

  toggleMenu(id: string, e: Event): void {
    e.stopPropagation();
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  patchForm(patch: Partial<TemplateForm>): void { this.form.set({ ...this.form(), ...patch }); }

  openCreate(): void {
    this.initialForm = { ...EMPTY_FORM };
    this.form.set({ ...EMPTY_FORM });
    this.setDraft({ sections: [] });
    this.tried.set(false);
    this.drawer.set('new');
  }

  private initialDraft: ApiDraft | null = null;
  private setDraft(d: ApiDraft | null): void {
    this.initialDraft = d;
    this.draft.set(d);
    this.draftChanged.set(false);
    this.itemSearch.set('');
  }

  openEdit(t: ChecklistTemplate): void {
    this.select(t);
    if (!this.store.api) { this.startEdit(t); return; }
    this.store.getDraft(t.id, (draft) => { if (this.selectedId() === t.id && !this.drawer()) { this.setDraft(draft); this.startEdit(t); } });
  }

  private startEdit(t: ChecklistTemplate): void {
    this.initialForm = { name: t.name, category: t.category, applicableTo: t.applicableTo, version: t.draftVersion ?? t.version, status: t.status, frequency: t.frequency, items: t.items, description: t.description };
    this.form.set({ ...this.initialForm });
    this.tried.set(false);
    this.drawer.set('edit');
  }

  resetForm(): void {
    this.form.set({ ...this.initialForm });
    this.setDraft(this.initialDraft);
    this.tried.set(false);
  }

  closeDrawer(): void { this.drawer.set(null); }

  formErrors(): Partial<Record<keyof TemplateForm, string>> {
    const f = this.form();
    const e: Partial<Record<keyof TemplateForm, string>> = {};
    if (!f.name.trim()) e.name = 'Template name is required';
    else if (this.templates().some((t) => t.name.toLowerCase() === f.name.trim().toLowerCase() && (this.drawer() === 'new' || t.id !== this.selectedId()))) e.name = 'A template with this name already exists';
    if (!f.category) e.category = 'Select a category';
    if (!/^v\d+\.\d+$/.test(f.version.trim()) && !(this.store.api && f.version === this.initialForm.version)) e.version = 'Use the format v1.0';
    if (!(f.items > 0)) e.items = 'At least one item';
    else if (this.store.api && f.items > 500) e.items = 'At most 500 items';
    return e;
  }

  save(): void {
    this.tried.set(true);
    if (Object.keys(this.formErrors()).length) return;
    const f = this.form();
    if (this.store.api) { this.saveToServer(f); return; }
    const at = nowIso();
    if (this.drawer() === 'new') {
      const id = nextId(this.templates().map((t) => t.id), 'TPL-', 4);
      const t: ChecklistTemplate = {
        id, name: f.name.trim(), category: f.category, applicableTo: f.applicableTo, items: f.items, version: f.version.trim(), status: f.status,
        updated: at, icon: 'clipboard', createdBy: 'Demo Admin', createdOn: at.slice(0, 10), frequency: f.frequency, assignments: 0,
        description: f.description.trim() || `${f.frequency} ${f.category.toLowerCase()} checklist.`,
        versions: [{ version: f.version.trim(), date: at.slice(0, 10), by: 'Demo Admin', note: 'Initial version' }],
        history: [{ at: at.replace('T', ' '), by: 'Demo Admin', text: 'Template created' }]
      };
      this.templates.set([t, ...this.templates()]);
      this.selectedId.set(id);
      this.page.set(1);
      this.toast.show(`Template "${t.name}" created`);
    } else {
      this.update(this.selectedId(), (t) => ({
        ...t, name: f.name.trim(), category: f.category, applicableTo: f.applicableTo, version: f.version.trim(), status: f.status,
        frequency: f.frequency, items: f.items, description: f.description.trim(), updated: at,
        history: [{ at: at.replace('T', ' '), by: 'Demo Admin', text: 'Template details updated' }, ...t.history]
      }));
      this.toast.show('Template saved');
    }
    this.drawer.set(null);
  }

  private saveToServer(f: TemplateForm): void {
    const name = f.name.trim();
    const body: TemplateBody = {
      name, category: f.category, applicableTo: f.applicableTo, frequency: f.frequency, description: f.description.trim(), numberOfItems: f.items,
      ...(this.draftChanged() ? { draft: this.draft()! } : {})
    };
    if (this.drawer() === 'new') {
      this.store.createTemplate({ ...body, version: f.version.trim(), status: f.status }, (id) => {
        this.drawer.set(null);
        this.selectedId.set(id);
        this.page.set(1);
        this.toast.show(`Template "${name}" created`);
      });
      return;
    }
    // Version and status only when changed: the server checks them against what is published
    if (f.version !== this.initialForm.version) body.version = f.version.trim();
    if (f.status !== this.initialForm.status) body.status = f.status;
    this.store.saveTemplate(this.selectedId(), body, () => { this.drawer.set(null); this.toast.show('Template saved'); });
  }

  private update(id: string, fn: (t: ChecklistTemplate) => ChecklistTemplate): void {
    this.templates.set(this.templates().map((t) => (t.id === id ? fn(t) : t)));
  }

  duplicate(t: ChecklistTemplate): void {
    const at = nowIso();
    const id = nextId(this.templates().map((x) => x.id), 'TPL-', 4);
    let name = `${t.name} (Copy)`;
    for (let n = 2; this.templates().some((x) => x.name === name); n++) name = `${t.name} (Copy ${n})`;
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.duplicateTemplate(t.id, name, (newId) => { this.selectedId.set(newId); this.page.set(1); this.toast.show(`Duplicated as "${name}" (Draft)`); });
      return;
    }
    const copy: ChecklistTemplate = {
      ...t, id, name, status: 'Draft', version: 'v1.0', assignments: 0, updated: at, createdBy: 'Demo Admin', createdOn: at.slice(0, 10),
      versions: [{ version: 'v1.0', date: at.slice(0, 10), by: 'Demo Admin', note: `Copied from ${t.name} ${t.version}` }],
      history: [{ at: at.replace('T', ' '), by: 'Demo Admin', text: `Duplicated from ${t.id}` }]
    };
    this.templates.set([copy, ...this.templates()]);
    this.selectedId.set(id);
    this.menuFor.set(null);
    this.page.set(1);
    this.toast.show(`Duplicated as "${name}" (Draft)`);
  }

  createVersion(t: ChecklistTemplate): void {
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.publish(t.id, newVersionLabel(t), (label) => this.toast.show(`${t.name}: version ${label} published`));
      return;
    }
    const [major] = t.version.replace('v', '').split('.').map(Number) as [number];
    const version = `v${major + 1}.0`;
    const at = nowIso();
    this.update(t.id, (x) => ({
      ...x, version, updated: at,
      versions: [{ version, date: at.slice(0, 10), by: 'Demo Admin', note: 'New major version' }, ...x.versions],
      history: [{ at: at.replace('T', ' '), by: 'Demo Admin', text: `Created version ${version}` }, ...x.history]
    }));
    this.menuFor.set(null);
    this.toast.show(`${t.name}: version ${version} created`);
  }

  toggleActive(t: ChecklistTemplate): void {
    const status: TemplateStatus = t.status === 'Active' ? 'Inactive' : 'Active';
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.toggleTemplate(t, () => this.toast.show(`${t.name} ${status === 'Active' ? 'activated' : 'deactivated'}`));
      return;
    }
    const at = nowIso();
    this.update(t.id, (x) => ({ ...x, status, updated: at, history: [{ at: at.replace('T', ' '), by: 'Demo Admin', text: status === 'Active' ? 'Template activated' : 'Template deactivated' }, ...x.history] }));
    this.menuFor.set(null);
    this.toast.show(`${t.name} ${status === 'Active' ? 'activated' : 'deactivated'}`);
  }

  remove(id: string): void {
    const t = this.templates().find((x) => x.id === id);
    if (this.store.api) { this.confirmDelete.set(null); if (t) this.deleteOnServer([t]); return; }
    this.templates.set(this.templates().filter((x) => x.id !== id));
    const next = new Set(this.checked()); next.delete(id); this.checked.set(next);
    if (this.selectedId() === id) this.selectedId.set(this.templates()[0]?.id ?? '');
    this.confirmDelete.set(null);
    this.menuFor.set(null);
    this.goPage(this.page());
    if (t) this.toast.show(`Template "${t.name}" deleted`);
  }

  private deleteOnServer(list: ChecklistTemplate[]): void {
    this.store.deleteTemplates(list, (refused) => {
      const left = new Set(this.templates().map((t) => t.id));
      this.checked.set(new Set([...this.checked()].filter((id) => left.has(id))));
      this.goPage(this.page());
      this.toast.show(refused.length && list.length === 1 ? refused[0]! : batchText(list.length, refused, 'template(s) deleted'));
    });
  }

  removeChecked(): void {
    const ids = this.checked();
    if (this.store.api) { this.deleteOnServer(this.templates().filter((t) => ids.has(t.id))); return; }
    this.templates.set(this.templates().filter((t) => !ids.has(t.id)));
    if (ids.has(this.selectedId())) this.selectedId.set(this.templates()[0]?.id ?? '');
    this.toast.show(`${ids.size} template(s) deleted`);
    this.checked.set(new Set());
    this.goPage(this.page());
  }

  addCategory(): void {
    this.categoryTried.set(true);
    const c = this.newCategory();
    if (!c.name.trim() || this.categories().some((x) => x.name.toLowerCase() === c.name.trim().toLowerCase())) return;
    const category = { name: c.name.trim(), description: c.description.trim() };
    const added = () => {
      this.newCategory.set({ name: '', description: '' });
      this.categoryTried.set(false);
      this.toast.show(`Category "${category.name}" added`);
    };
    if (this.store.api) { this.store.addCategory(category, added); return; }
    this.categories.set([...this.categories(), { ...category, description: category.description || '—' }]);
    added();
  }

  categoryError(): string {
    const name = this.newCategory().name.trim();
    if (!name) return 'Category name is required';
    if (this.categories().some((x) => x.name.toLowerCase() === name.toLowerCase())) return 'Category already exists';
    return '';
  }

  showCategory(name: string): void {
    this.setFilter('category', name);
    this.tab.set('templates');
  }

  exportCsv(rows = this.filtered()): void {
    downloadCsv('checklist-templates', CSV_HEADERS, rows.map((t) => [t.code ?? t.id, t.name, t.category, t.applicableTo, t.items, t.version, t.status, stamp(t.updated)]));
    if (this.store.api) { this.store.recordExport('checklist-templates.csv', rows.length); return; }
    this.mockJobs.set([{ file: 'checklist-templates.csv', direction: 'Export', rows: rows.length, at: nowIso(), by: 'Demo Admin', status: 'Completed' }, ...this.jobs()]);
  }

  importCsv(event: Event): void {
    readPickedFile(event, (text, file) => {
      const at = nowIso();
      const added: ChecklistTemplate[] = [];
      let ids = this.templates().map((t) => t.id);
      for (const r of parseCsv(text)) {
        // Accepts the export layout (ID first) or rows starting with the name
        const cells = /^(TPL|CHK)-\d+$/i.test(r[0] ?? '') ? r.slice(1) : r;
        const [name, category, applicable, items, version, status] = cells;
        if (!name) continue;
        const id = nextId(ids, 'TPL-', 4);
        ids = [...ids, id];
        added.push({
          id, name, category: category || 'Maintenance', applicableTo: this.store.options().applicableTo.includes(applicable ?? '') ? applicable! : 'Asset',
          items: Number(items) || 1, version: /^v\d+\.\d+$/.test(version ?? '') ? version! : 'v1.0',
          status: (STATUSES as readonly string[]).includes(status ?? '') ? (status as TemplateStatus) : 'Draft',
          updated: at, icon: 'clipboard', createdBy: 'Demo Admin', createdOn: at.slice(0, 10), frequency: 'On Demand', assignments: 0,
          description: `Imported from ${file}`, versions: [{ version: 'v1.0', date: at.slice(0, 10), by: 'Demo Admin', note: 'Imported' }],
          history: [{ at: at.replace('T', ' '), by: 'Demo Admin', text: `Imported from ${file}` }]
        });
      }
      if (this.store.api) {
        // A template without items can't be active: those come in as drafts
        this.store.importTemplates(file, added.map((t) => ({
          name: t.name, category: t.category, applicableTo: t.applicableTo, numberOfItems: t.items, version: t.version, status: t.status === 'Inactive' ? 'Inactive' as const : 'Draft' as const,
          frequency: t.frequency, description: t.description
        })), (refused) => {
          this.page.set(1);
          this.toast.show(added.length ? batchText(added.length, refused, `template(s) imported from ${file} – add their items, then activate them`) : `No templates found in ${file}`);
        });
        return;
      }
      this.templates.set([...added, ...this.templates()]);
      this.mockJobs.set([{ file, direction: 'Import', rows: added.length, at, by: 'Demo Admin', status: added.length ? 'Completed' : 'Failed' }, ...this.jobs()]);
      this.page.set(1);
      this.toast.show(added.length ? `${added.length} template(s) imported from ${file}` : `No templates found in ${file}`);
    });
  }

  exportChecked(): void { this.exportCsv(this.filtered().filter((t) => this.checked().has(t.id))); }

  clearChecked(): void { this.checked.set(new Set()); }

  closeMenus(): void { this.menuFor.set(null); }
}
