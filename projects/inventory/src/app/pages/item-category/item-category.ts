import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ChartLine, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, Circle, Copy, EllipsisVertical, Funnel, Info, Layers, Link, List,
  LucideAngularModule, Pencil, Plus, Search, Settings, Tag, Trash2, TriangleAlert, Upload, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, downloadCsv, num } from '../../kit';
import { InventoryApi, LIVE, detailOf, refusedNote } from '../../api/inventory-api';
import { csvRecords, pageNumbers, readFileInput } from '../item-master/table-utils';
import { CATEGORY_ICONS, Category, GL_ACCOUNTS, PAGE_TEXT, SEED_CATEGORIES, UOMS, assignedItems } from './item-category.data';
import { CategoryAttribute, CategoryListSummary, categoryAttributes, categoryFigures, categoryItems, categorySummary, loadCategories, saveCategory, setCategoryAttributes } from './item-category.api';

type DetailTab = 'details' | 'items' | 'attributes' | 'settings';

@Component({
  selector: 'inv-item-category',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast],
  templateUrl: './item-category.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './item-category.css']
})
export class ItemCategoryPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(InventoryApi);
  private readonly prefs = this.api.settings?.itemCategory;
  protected readonly text = PAGE_TEXT;
  protected readonly crumbs = [{ label: 'Inventory', link: '/inventory' }, { label: PAGE_TEXT.crumb }];
  protected readonly icons = {
    ChartLine, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, Circle, Copy, EllipsisVertical, Funnel, Info, Layers, Link, List, Pencil,
    Plus, Search, Settings, Tag, Trash2, TriangleAlert, Upload, X
  };
  protected readonly num = num;
  protected readonly iconChoices = Object.entries(CATEGORY_ICONS).map(([key, v]) => ({ key, ...v }));
  protected readonly uoms = UOMS;
  protected readonly glAccounts = GL_ACCOUNTS;
  readonly detailTabs: { key: DetailTab; label: string; icon: typeof Info }[] = [
    { key: 'details', label: 'Details', icon: Info },
    { key: 'items', label: 'Assigned Items', icon: Layers },
    { key: 'attributes', label: 'Attributes', icon: Tag },
    { key: 'settings', label: 'Settings', icon: Settings }
  ];

  // ===== State =====
  readonly categories = signal<Category[]>([...SEED_CATEGORIES]);
  readonly selectedCode = signal<string | null>(LIVE ? SEED_CATEGORIES[0]?.code ?? null : 'CAT-MEC');
  readonly detailTab = signal<DetailTab>('details');
  readonly checked = signal<Set<string>>(new Set());
  readonly search = signal('');
  readonly statusFilter = signal('');
  readonly showMoreFilters = signal(false);
  readonly levelFilter = signal<'' | 'top' | 'sub'>('');
  readonly page = signal(1);
  readonly pageSize = signal(this.prefs?.rowsPerPage ?? 8);
  readonly pageSizes = [8, 10, 20];

  /** Editable copy of the selected (or new) category */
  draft: Category = SEED_CATEGORIES.length ? this.clone(SEED_CATEGORIES[0]) : this.blank();
  readonly isNew = signal(!SEED_CATEGORIES.length);
  readonly submitted = signal(false);
  readonly iconPickerOpen = signal(false);
  readonly menuOpen = signal(false);
  readonly confirmDelete = signal(false);
  readonly groupsOpen = signal(false);
  newAttribute = '';

  // Assigned items tab
  readonly itemSearch = signal('');
  readonly itemPage = signal(1);
  readonly itemPageSize = 8;

  // Settings drawer
  readonly settingsOpen = signal(false);
  readonly codePrefix = signal(this.prefs?.codePrefix ?? 'CAT-');
  readonly requireDescription = signal(this.prefs?.requireDescription ?? false);
  settingsDraft = { pageSize: 8, codePrefix: 'CAT-', requireDescription: false };

  // ===== Derived =====
  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const st = this.statusFilter();
    const lvl = this.levelFilter();
    return this.categories().filter((c) =>
      (!q || c.code.toLowerCase().includes(q) || c.name.toLowerCase().includes(q)) &&
      (!st || (st === 'Active') === c.active) && (!lvl || (lvl === 'top') === !c.parent)
    );
  });
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly currentPage = computed(() => Math.min(this.page(), this.pageCount()));
  readonly pageRows = computed(() => this.filtered().slice((this.currentPage() - 1) * this.pageSize(), this.currentPage() * this.pageSize()));
  readonly pages = computed(() => pageNumbers(this.currentPage(), this.pageCount()));
  readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'No records';
    const from = (this.currentPage() - 1) * this.pageSize() + 1;
    return `Showing ${from} – ${Math.min(total, this.currentPage() * this.pageSize())} of ${total} records`;
  });
  readonly allPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.code)));
  readonly saved = computed(() => this.categories().find((c) => c.code === this.selectedCode()) ?? null);
  private readonly liveItems = detailOf(this.api, this.saved, (id) => categoryItems(this.api, id), []);
  /** Live figures of the open category (GET item-categories/{id}); null until loaded */
  readonly figures = detailOf(this.api, this.saved, (id) => categoryFigures(this.api, id), null);
  /** Counts for the list header (GET item-categories/summary) */
  readonly listSummary = signal<CategoryListSummary | null>(null);
  /** Attribute definitions linked to the open category (GET item-categories/{id}/attributes); re-read after a change */
  private readonly attrVersion = signal(0);
  readonly linkedAttributes = detailOf(this.api, () => {
    const id = this.saved()?.id;
    return { id: id ? `${id}#${this.attrVersion()}` : undefined };
  }, (key) => categoryAttributes(this.api, key.split('#')[0]), [] as CategoryAttribute[]);
  readonly attrSaving = signal(false);

  readonly assigned = computed(() => { if (LIVE) return this.liveItems(); const s = this.saved(); return s ? assignedItems(s) : []; });
  readonly assignedFiltered = computed(() => {
    const q = this.itemSearch().trim().toLowerCase();
    return this.assigned().filter((i) => !q || i.code.toLowerCase().includes(q) || i.name.toLowerCase().includes(q));
  });
  readonly itemPageCount = computed(() => Math.max(1, Math.ceil(this.assignedFiltered().length / this.itemPageSize)));
  readonly itemRows = computed(() => {
    const p = Math.min(this.itemPage(), this.itemPageCount());
    return this.assignedFiltered().slice((p - 1) * this.itemPageSize, p * this.itemPageSize);
  });

  // ===== Helpers =====
  iconOf(key: string) { return (CATEGORY_ICONS[key] ?? CATEGORY_ICONS['generic']).icon; }
  colorOf(key: string) { return (CATEGORY_ICONS[key] ?? CATEGORY_ICONS['generic']).color; }
  parentName(code: string): string { return this.categories().find((c) => c.code === code)?.name ?? '–'; }
  parentOptions(): Category[] { return this.categories().filter((c) => c.code !== this.selectedCode() && c.parent !== this.selectedCode()); }
  isNum(p: number | '…'): p is number { return p !== '…'; }
  private clone(c: Category | undefined): Category {
    const src: Category = c ?? {
      code: '', name: '', description: '', parent: '', active: true, icon: 'generic', items: 0, inactiveItems: 0,
      minStockAlerts: 0, reorderItems: 0, itemGroups: [], attributes: [], defaultUom: 'Nos', glAccount: GL_ACCOUNTS[0] ?? '',
      trackBatch: false, trackSerial: false, lowStockAlerts: true
    };
    return { ...src, itemGroups: [...(src.itemGroups ?? [])], attributes: [...(src.attributes ?? [])] };
  }

  /** Reads the categories again after a change and shows the given one */
  private async reload(code: string | null = this.selectedCode()): Promise<void> {
    await loadCategories(this.api);
    void this.loadListSummary();
    this.categories.set([...SEED_CATEGORIES]);
    const next = SEED_CATEGORIES.find((c) => c.code === code) ?? SEED_CATEGORIES[0];
    if (next) this.select(next); else this.addCategory();
  }

  constructor() {
    if (LIVE) void this.loadListSummary();
  }

  private async loadListSummary(): Promise<void> {
    await this.api.read(async () => this.listSummary.set(await categorySummary(this.api)));
  }

  /** Unlinks one attribute: PUT item-categories/{id}/attributes with the other linked ids (all-category attributes are not linked). */
  unlinkAttribute(a: CategoryAttribute): void {
    const s = this.saved();
    if (!s?.id || this.attrSaving()) return;
    const keep = this.linkedAttributes().filter((x) => !x.allCategories && x.id !== a.id).map((x) => x.id);
    this.attrSaving.set(true);
    void this.api.run(async () => {
      try {
        await setCategoryAttributes(this.api, s.id!, keep);
      } finally {
        this.attrSaving.set(false);
      }
      this.attrVersion.update((v) => v + 1);
      await this.reload(s.code);
      return `${a.name} unlinked from ${s.name}`;
    });
  }

  // ===== Table =====
  setFilter(which: 'search' | 'status', value: string): void {
    (which === 'search' ? this.search : this.statusFilter).set(value);
    this.page.set(1);
  }
  setLevel(v: '' | 'top' | 'sub'): void { this.levelFilter.set(v); this.page.set(1); }
  goTo(p: number): void { this.page.set(Math.min(Math.max(1, p), this.pageCount())); }
  setPageSize(n: number): void { this.pageSize.set(Number(n)); this.page.set(1); }
  toggleCheck(code: string): void {
    const s = new Set(this.checked());
    if (s.has(code)) s.delete(code); else s.add(code);
    this.checked.set(s);
  }
  toggleAllOnPage(): void {
    const s = new Set(this.checked());
    const all = this.allPageChecked();
    this.pageRows().forEach((r) => (all ? s.delete(r.code) : s.add(r.code)));
    this.checked.set(s);
  }
  setActiveForChecked(active: boolean): void {
    const codes = this.checked();
    if (LIVE) {
      const rows = this.categories().filter((c) => codes.has(c.code) && c.active !== active);
      void this.api.run(async () => {
        const r = await this.api.each(rows, (c) => saveCategory(this.api, { ...c, active }));
        await this.reload();
        this.checked.set(new Set());
        return `${r.saved} categor${r.saved === 1 ? 'y' : 'ies'} ${active ? 'activated' : 'deactivated'}${refusedNote(r)}`;
      });
      return;
    }
    this.categories.update((l) => l.map((c) => (codes.has(c.code) ? { ...c, active } : c)));
    if (this.selectedCode() && codes.has(this.selectedCode()!)) this.draft.active = active;
    this.toast.show(`${codes.size} categor${codes.size === 1 ? 'y' : 'ies'} ${active ? 'activated' : 'deactivated'}`);
    this.checked.set(new Set());
  }
  clearChecked(): void { this.checked.set(new Set()); }

  select(c: Category): void {
    this.selectedCode.set(c.code);
    this.draft = this.clone(c);
    this.isNew.set(false);
    this.resetPanel();
  }
  private resetPanel(): void {
    this.submitted.set(false);
    this.iconPickerOpen.set(false);
    this.menuOpen.set(false);
    this.confirmDelete.set(false);
    this.groupsOpen.set(false);
    this.itemSearch.set('');
    this.itemPage.set(1);
    this.newAttribute = '';
  }

  // ===== Form =====
  private blank(): Category {
    return {
      code: this.prefs?.codePrefix ?? 'CAT-', name: '', description: '', parent: '', active: true, icon: 'generic', items: 0, inactiveItems: 0,
      minStockAlerts: 0, reorderItems: 0, itemGroups: [], attributes: [], defaultUom: 'Nos', glAccount: GL_ACCOUNTS[0],
      trackBatch: false, trackSerial: false, lowStockAlerts: true
    };
  }
  addCategory(): void {
    this.selectedCode.set(null);
    this.isNew.set(true);
    this.draft = { ...this.blank(), code: this.codePrefix() };
    this.detailTab.set('details');
    this.resetPanel();
  }
  errors(): { code?: string; name?: string; description?: string } {
    const d = this.draft;
    const e: { code?: string; name?: string; description?: string } = {};
    const code = d.code.trim().toUpperCase();
    if (!code || code === this.codePrefix().toUpperCase()) e.code = 'Category code is required';
    else if (!/^[A-Z0-9-]+$/.test(code)) e.code = 'Use letters, numbers and dashes only';
    else if (this.categories().some((c) => c.code === code && c.code !== this.selectedCode())) e.code = 'This code is already used';
    if (!d.name.trim()) e.name = 'Category name is required';
    else if (this.categories().some((c) => c.name.toLowerCase() === d.name.trim().toLowerCase() && c.code !== this.selectedCode())) e.name = 'A category with this name exists';
    if (this.requireDescription() && !d.description.trim()) e.description = 'Description is required';
    return e;
  }
  save(): void {
    this.submitted.set(true);
    const e = this.errors();
    if (Object.keys(e).length) {
      this.detailTab.set('details');
      return;
    }
    const oldCode = this.selectedCode();
    const next: Category = { ...this.clone(this.draft), code: this.draft.code.trim().toUpperCase(), name: this.draft.name.trim(), description: this.draft.description.trim() };
    if (LIVE) {
      const isNew = this.isNew();
      void this.api.run(async () => {
        await saveCategory(this.api, next);
        await this.reload(next.code);
        return `Category ${next.name} ${isNew ? 'created' : 'saved'}`;
      });
      return;
    }
    if (this.isNew()) {
      this.categories.update((l) => [...l, next]);
    } else {
      // Keep child categories pointing at a renamed code
      this.categories.update((l) => l.map((c) => (c.code === oldCode ? next : c.parent === oldCode ? { ...c, parent: next.code } : c)));
    }
    this.selectedCode.set(next.code);
    this.draft = this.clone(next);
    this.toast.show(this.isNew() ? `Category ${next.name} created` : `Category ${next.name} saved`);
    this.isNew.set(false);
    this.submitted.set(false);
  }
  cancel(): void {
    const s = this.saved();
    if (s) this.select(s);
    else {
      const first = this.categories()[0];
      if (first) this.select(first);
    }
  }
  pickIcon(key: string): void { this.draft.icon = key; this.iconPickerOpen.set(false); }
  addAttribute(): void {
    const a = this.newAttribute.trim();
    if (!a) return;
    if (this.draft.attributes.some((x) => x.toLowerCase() === a.toLowerCase())) { this.toast.show(`${a} is already listed`); return; }
    this.draft.attributes = [...this.draft.attributes, a];
    this.newAttribute = '';
  }
  removeAttribute(a: string): void { this.draft.attributes = this.draft.attributes.filter((x) => x !== a); }
  isDirty(): boolean {
    const s = this.saved();
    return this.isNew() || !s || JSON.stringify(s) !== JSON.stringify(this.draft);
  }

  // ===== Kebab =====
  toggleActive(): void {
    const s = this.saved();
    if (!s) return;
    if (LIVE) {
      this.menuOpen.set(false);
      void this.api.run(async () => {
        await saveCategory(this.api, { ...s, active: !s.active });
        await this.reload();
        return `${s.name} ${s.active ? 'deactivated' : 'activated'}`;
      });
      return;
    }
    this.categories.update((l) => l.map((c) => (c.code === s.code ? { ...c, active: !c.active } : c)));
    this.draft.active = !s.active;
    this.menuOpen.set(false);
    this.toast.show(`${s.name} ${s.active ? 'deactivated' : 'activated'}`);
  }
  deleteSelected(): void {
    const s = this.saved();
    if (!s) return;
    if (LIVE) {
      this.confirmDelete.set(false);
      void this.api.run(async () => {
        await this.api.delete(`item-categories/${s.id}`);
        await this.reload();
        return `Category ${s.name} deleted`;
      });
      return;
    }
    this.categories.update((l) => l.filter((c) => c.code !== s.code).map((c) => (c.parent === s.code ? { ...c, parent: '' } : c)));
    this.toast.show(`Category ${s.name} deleted`);
    const first = this.filtered()[0] ?? this.categories()[0];
    if (first) this.select(first); else this.addCategory();
  }

  // ===== Settings =====
  openSettings(): void {
    this.settingsDraft = { pageSize: this.pageSize(), codePrefix: this.codePrefix(), requireDescription: this.requireDescription() };
    this.settingsOpen.set(true);
  }
  saveSettings(): void {
    this.setPageSize(this.settingsDraft.pageSize);
    this.codePrefix.set(this.settingsDraft.codePrefix.trim().toUpperCase() || 'CAT-');
    this.requireDescription.set(this.settingsDraft.requireDescription);
    this.settingsOpen.set(false);
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.saveSettings({ itemCategory: { rowsPerPage: this.pageSize(), codePrefix: this.codePrefix(), requireDescription: this.requireDescription() } });
        return 'Category settings saved';
      });
      return;
    }
    this.toast.show('Category settings saved');
  }

  // ===== Import / export =====
  exportCsv(): void {
    const rows = this.filtered().map((c) => [c.code, c.name, c.description, c.parent, c.items, c.active ? 'Active' : 'Inactive']);
    downloadCsv('item-categories', ['Category Code', 'Category Name', 'Description', 'Parent Category', 'Items', 'Status'], rows);
    this.toast.show(`Exported ${rows.length} categories`);
  }
  importCsv(event: Event): void {
    readFileInput(event, (text) => {
      const existing = new Set(this.categories().map((c) => c.code));
      const added: Category[] = [];
      let skipped = 0;
      for (const r of csvRecords(text)) {
        const code = (r['category code'] || r['code'] || '').toUpperCase();
        const name = r['category name'] || r['name'];
        if (!code || !name || existing.has(code)) { skipped++; continue; }
        existing.add(code);
        added.push({
          code, name, description: r['description'] ?? '', parent: (r['parent category'] ?? '').toUpperCase(), active: (r['status'] || '').toLowerCase() !== 'inactive',
          icon: 'generic', items: Number(r['items']) || 0, inactiveItems: 0, minStockAlerts: 0, reorderItems: 0, itemGroups: [], attributes: [],
          defaultUom: 'Nos', glAccount: GL_ACCOUNTS[0], trackBatch: false, trackSerial: false, lowStockAlerts: true
        });
      }
      if (!added.length) { this.toast.show(skipped ? `No new categories – ${skipped} row(s) skipped (missing or duplicate code)` : 'No rows found – expected Category Code, Category Name columns'); return; }
      if (LIVE) {
        void this.api.run(async () => {
          // One at a time, so a parent listed above its children has its id by then
          const r = await this.api.each(added, async (c) => {
            await saveCategory(this.api, { ...c, defaultUom: UOMS.includes('Nos') ? 'Nos' : UOMS[0] ?? '' });
            await loadCategories(this.api);
          });
          await this.reload();
          return `Imported ${r.saved} categor${r.saved === 1 ? 'y' : 'ies'}${skipped ? `, ${skipped} skipped` : ''}${refusedNote(r)}`;
        });
        return;
      }
      this.categories.update((l) => [...l, ...added]);
      this.toast.show(`Imported ${added.length} categor${added.length === 1 ? 'y' : 'ies'}${skipped ? `, ${skipped} skipped` : ''}`);
    });
  }
}
