import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Ban, ChevronLeft, ChevronRight, Circle, CircleCheck, CircleX, ClipboardList, Copy, Download, EllipsisVertical, Grid2x2, Layers, List,
  LucideAngularModule, Pencil, Plus, Search, SlidersHorizontal, Star, Trash2, Upload
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, downloadCsv, nextId, num } from '../../../kit';
import {
  CRUMB_ENGINE, CRUMB_ROOT, ChkTabs, ITEM_TYPE_ICONS, ItemType, catPill, pageList, parseCsv,
  readPickedFile
} from '../checklist-common';
import { API_NUMBER_TYPES } from '../checklist-api';
import { batchText } from '../../../shared/platform-api';
import { ChecklistStore } from '../checklist-store';
import { BLANK_ITEM, CSV_HEADERS, ChecklistItem, DATA_TYPES, ITEMS, ITEM_TABS, PAGE_SUBTITLE, PAGE_TITLE, TYPE_DEFAULTS, TYPE_INFO, configFromLabel, inputTypeLabel } from './checklist-items.data';

type PanelMode = 'view' | 'edit' | 'new';

@Component({
  selector: 'sps-checklist-checklist-items',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, ChkTabs],
  templateUrl: './checklist-items.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../checklist-common.css', './checklist-items.css']
})
export class ChecklistItemsPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(ChecklistStore);

  protected readonly crumbs = [CRUMB_ROOT, CRUMB_ENGINE, { label: 'Checklist Items' }];
  protected readonly title = PAGE_TITLE;
  protected readonly subtitle = PAGE_SUBTITLE;
  protected readonly tabs = ITEM_TABS;
  protected readonly categories = computed(() => this.store.categories().map((c) => c.name));
  protected readonly types = this.store.types;
  protected readonly dataTypes = computed(() => !this.store.api ? DATA_TYPES : this.form().type === 'Numeric' ? API_NUMBER_TYPES : [this.form().dataType]);
  protected readonly typeIcons = ITEM_TYPE_ICONS;
  protected readonly typeInfo = TYPE_INFO;
  protected readonly I = { ClipboardList, Plus, Search, List, Grid2x2, Pencil, EllipsisVertical, CircleCheck, Circle, Copy, Ban, ChevronLeft, ChevronRight, Download, Upload, Trash2 };
  protected readonly catPill = catPill;
  protected readonly inputTypeLabel = inputTypeLabel;
  protected readonly num = num;

  readonly items = this.store.api ? this.store.items : signal<ChecklistItem[]>(ITEMS);
  readonly tab = signal('items');

  // ---- filters / paging ----
  readonly search = signal('');
  readonly category = signal('');
  readonly type = signal('');
  readonly status = signal('');
  readonly view = signal<'list' | 'grid'>('list');
  readonly page = signal(1);
  readonly pageSize = signal(10);
  readonly checked = signal<Set<string>>(new Set());
  readonly menuFor = signal<string | null>(null);

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.items().filter((i) =>
      (!q || `${i.code} ${i.name} ${i.category} ${i.type} ${i.description}`.toLowerCase().includes(q)) &&
      (!this.category() || i.category === this.category()) &&
      (!this.type() || i.type === this.type()) &&
      (!this.status() || (this.status() === 'Active') === i.active));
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
    return `Showing ${start + 1} – ${Math.min(start + this.pageSize(), n)} of ${num(n)}`;
  });
  readonly allPageChecked = computed(() => this.paged().length > 0 && this.paged().every((i) => this.checked().has(i.id)));

  readonly kpis = computed<Kpi[]>(() => {
    const it = this.items();
    const active = it.filter((i) => i.active).length;
    return [
      { label: 'Total Items', value: num(it.length), icon: List, tone: 'white' },
      { label: 'Active Items', value: num(active), icon: CircleCheck, tone: 'white' },
      { label: 'Inactive Items', value: num(it.length - active), icon: CircleX, tone: 'white' },
      { label: 'Mandatory Items', value: num(it.filter((i) => i.mandatory).length), icon: Star, tone: 'white' },
      { label: 'Variable Items', value: num(it.filter((i) => i.variable).length), icon: SlidersHorizontal, tone: 'white' },
      { label: 'Used in Templates', value: num(this.store.api ? it.filter((i) => i.usedIn).length : this.store.templates().length), icon: Layers, tone: 'white' }
    ];
  });

  // ---- detail / form panel ----
  readonly selectedId = signal(this.items()[0]?.id ?? '');
  readonly mode = signal<PanelMode>('view');
  readonly form = signal<ChecklistItem>({ ...(this.items()[0] ?? BLANK_ITEM) });
  readonly optionsText = signal(this.form().options.join(', '));
  readonly tried = signal(false);
  private initial: ChecklistItem = { ...this.form() };
  readonly confirmDelete = signal<string | null>(null);

  readonly errors = computed(() => {
    const f = this.form();
    const e: Record<string, string> = {};
    if (!f.name.trim()) e['name'] = 'Item name is required';
    if (!f.category) e['category'] = 'Select a category';
    if (!f.type) e['type'] = 'Select an item type';
    if (f.type === 'Numeric' && f.min !== null && f.max !== null && f.min >= f.max) e['range'] = 'Max must be greater than Min';
    if (f.type === 'Single Select' && this.optionList().length < 2) e['options'] = 'Enter at least two options';
    return e;
  });
  readonly optionList = computed(() => this.optionsText().split(',').map((o) => o.trim()).filter(Boolean));

  // ---- other tabs ----
  readonly categoryRows = computed(() => this.categories().map((name) => {
    const rows = this.items().filter((i) => i.category === name);
    return { name, total: rows.length, active: rows.filter((i) => i.active).length, mandatory: rows.filter((i) => i.mandatory).length, variable: rows.filter((i) => i.variable).length };
  }));
  readonly typeRows = computed(() => this.types.map((t) => {
    const rows = this.items().filter((i) => i.type === t);
    return { type: t, total: rows.length, active: rows.filter((i) => i.active).length, info: this.typeInfo[t], example: rows[0] ? inputTypeLabel(rows[0]) : '—' };
  }));
  /** Most used items per category for the library view */
  readonly library = computed(() => this.categories().map((name) => ({
    name,
    items: this.items().filter((i) => i.category === name && i.active).sort((a, b) => b.usedIn - a.usedIn).slice(0, 5)
  })).filter((g) => g.items.length));

  setFilter(which: 'search' | 'category' | 'type' | 'status', value: string): void {
    this[which].set(value);
    this.page.set(1);
  }

  constructor() {
    this.store.load();
    // The items were read (again): show the selected one as it is now, but keep what is being edited
    if (this.store.api) effect(() => {
      const list = this.items();
      untracked(() => {
        if (this.mode() === 'new') { this.patch({ code: this.store.nextItemCode() }); return; }
        const i = list.find((x) => x.id === this.selectedId());
        if (this.mode() === 'view' || !i) { this.select(i ?? list[0] ?? BLANK_ITEM); return; }
        if (this.form().active === this.initial.active) { this.initial = { ...this.initial, active: i.active }; this.patch({ active: i.active }); }
      });
    });
  }

  goPage(p: number): void { this.page.set(Math.min(Math.max(1, p), this.totalPages())); }

  select(i: ChecklistItem, mode: PanelMode = 'view'): void {
    this.selectedId.set(i.id);
    this.initial = { ...i, options: [...i.options] };
    this.form.set({ ...this.initial });
    this.optionsText.set(i.options.join(', '));
    this.mode.set(mode);
    this.tried.set(false);
    this.menuFor.set(null);
  }

  openNew(): void {
    const code = this.store.api ? this.store.nextItemCode() : nextId(this.items().map((i) => i.code), 'ITM-', 6);
    this.initial = { ...BLANK_ITEM, id: code, code };
    this.form.set({ ...this.initial });
    this.optionsText.set('');
    this.mode.set('new');
    this.tried.set(false);
    this.tab.set('items');
  }

  patch(p: Partial<ChecklistItem>): void { this.form.set({ ...this.form(), ...p }); }

  changeType(type: ItemType): void {
    this.patch({ type, ...TYPE_DEFAULTS[type] });
    this.optionsText.set(TYPE_DEFAULTS[type].options.join(', '));
  }

  cancel(): void {
    if (this.mode() === 'new') {
      this.select(this.items().find((i) => i.id === this.selectedId()) ?? this.items()[0] ?? BLANK_ITEM);
      return;
    }
    this.form.set({ ...this.initial });
    this.optionsText.set(this.initial.options.join(', '));
    this.tried.set(false);
    this.mode.set('view');
  }

  save(): void {
    this.tried.set(true);
    if (Object.keys(this.errors()).length) return;
    const f: ChecklistItem = { ...this.form(), name: this.form().name.trim(), options: this.optionList(), variable: this.form().type === 'Numeric' || this.form().type === 'Text' };
    if (this.store.api) {
      if (this.mode() === 'new') {
        this.store.createItem(f, (saved) => { this.page.set(1); this.select(saved); this.toast.show(`Checklist item ${saved.code} added`); });
      } else {
        this.store.saveItem(f, (saved) => { this.select(saved); this.toast.show(`${saved.code} saved`); });
      }
      return;
    }
    if (this.mode() === 'new') {
      this.items.set([f, ...this.items()]);
      this.page.set(1);
      this.toast.show(`Checklist item ${f.code} added`);
    } else {
      this.items.set(this.items().map((i) => (i.id === f.id ? f : i)));
      this.toast.show(`${f.code} saved`);
    }
    this.select(f);
  }

  duplicate(src: ChecklistItem): void {
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.duplicateItem(src.id, `${src.name} (Copy)`, (saved) => { this.page.set(1); this.select(saved); this.toast.show(`Duplicated as ${saved.code}`); });
      return;
    }
    const code = nextId(this.items().map((i) => i.code), 'ITM-', 6);
    const copy: ChecklistItem = { ...src, id: code, code, name: `${src.name} (Copy)`, usedIn: 0, options: [...src.options] };
    this.items.set([copy, ...this.items()]);
    this.page.set(1);
    this.select(copy);
    this.toast.show(`Duplicated as ${code}`);
  }

  toggleActive(src: ChecklistItem): void {
    const updated = { ...src, active: !src.active };
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.setItemsActive([src], updated.active, (refused) => {
        const now = this.items().find((i) => i.id === src.id);
        if (now && this.selectedId() === src.id && this.mode() !== 'new') this.select(now);
        this.toast.show(refused[0] ?? `${src.code} ${updated.active ? 'activated' : 'deactivated'}`);
      });
      return;
    }
    this.items.set(this.items().map((i) => (i.id === src.id ? updated : i)));
    if (this.selectedId() === src.id) this.select(updated);
    this.menuFor.set(null);
    this.toast.show(`${src.code} ${updated.active ? 'activated' : 'deactivated'}`);
  }

  remove(item: ChecklistItem): void {
    const { id, code } = item;
    const removed = () => {
      const next = new Set(this.checked()); next.delete(id); this.checked.set(next);
      if (this.selectedId() === id && this.mode() !== 'new') this.select(this.items()[0] ?? BLANK_ITEM);
      this.goPage(this.page());
      this.toast.show(`${code} deleted`);
    };
    this.confirmDelete.set(null);
    if (this.store.api) { this.store.deleteItem(id, removed); return; }
    this.items.set(this.items().filter((i) => i.id !== id));
    removed();
  }

  toggleCheck(code: string): void {
    const next = new Set(this.checked());
    if (next.has(code)) next.delete(code); else next.add(code);
    this.checked.set(next);
  }

  toggleAllPage(): void {
    const next = new Set(this.checked());
    const all = this.allPageChecked();
    for (const i of this.paged()) { if (all) next.delete(i.id); else next.add(i.id); }
    this.checked.set(next);
  }

  setCheckedActive(active: boolean): void {
    const ids = this.checked();
    if (this.store.api) {
      const rows = this.items().filter((i) => ids.has(i.id) && i.active !== active);
      if (!rows.length) { this.toast.show(`Already ${active ? 'active' : 'inactive'}`); return; }
      this.store.setItemsActive(rows, active, (refused) => { this.toast.show(batchText(rows.length, refused, `item(s) ${active ? 'activated' : 'deactivated'}`)); this.checked.set(new Set()); });
      return;
    }
    this.items.set(this.items().map((i) => (ids.has(i.id) ? { ...i, active } : i)));
    this.toast.show(`${ids.size} item(s) ${active ? 'activated' : 'deactivated'}`);
    this.checked.set(new Set());
  }

  clearChecked(): void { this.checked.set(new Set()); }

  toggleMenu(code: string, e: Event): void {
    e.stopPropagation();
    this.menuFor.set(this.menuFor() === code ? null : code);
  }

  showCategory(name: string): void { this.setFilter('category', name); this.tab.set('items'); }
  showType(t: string): void { this.setFilter('type', t); this.tab.set('items'); }

  exportCsv(): void {
    downloadCsv('checklist-items', CSV_HEADERS, this.filtered().map((i) => [i.code, i.name, i.category, i.type, i.mandatory ? 'Yes' : 'No', inputTypeLabel(i), i.active ? 'Active' : 'Inactive', i.usedIn]));
    this.toast.show(`${num(this.filtered().length)} items exported`);
  }

  importCsv(event: Event): void {
    readPickedFile(event, (text, file) => {
      let codes = this.items().map((i) => i.code);
      const added: ChecklistItem[] = [];
      for (const r of parseCsv(text)) {
        const cells = /^ITM-\d+$/i.test(r[0] ?? '') ? r.slice(1) : r;
        const [name, category, typeCell, mandatory, input, status] = cells;
        if (!name) continue;
        const type = (this.types as string[]).includes(typeCell ?? '') ? (typeCell as ItemType) : 'Yes / No';
        const code = nextId(codes, 'ITM-', 6);
        codes = [...codes, code];
        added.push({ id: code, code, name, category: category || 'Maintenance', type, mandatory: /^y/i.test(mandatory ?? ''), active: status !== 'Inactive', usedIn: 0, description: `Imported from ${file}`, ...TYPE_DEFAULTS[type], ...configFromLabel(type, input ?? '') });
      }
      if (this.store.api && added.length) {
        this.store.importItems(added, (refused) => { this.page.set(1); this.toast.show(batchText(added.length, refused, `item(s) imported from ${file}`)); });
        return;
      }
      this.items.set([...added, ...this.items()]);
      this.page.set(1);
      this.toast.show(added.length ? `${added.length} item(s) imported from ${file}` : `No items found in ${file}`);
    });
  }

  closeMenus(): void { this.menuFor.set(null); }
}
