import { Component, ElementRef, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Binary, CircleCheck, CircleX, Copy, Download, EllipsisVertical, Hash, Info, Layers, ListOrdered, LucideAngularModule, Pencil, Plus, RefreshCw, Search, Tag, X,
  ChevronLeft, ChevronRight, Power, SlidersHorizontal
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, downloadCsv, num } from '../../../kit';
import { FRESH, NumberingExtra, NumberingTabs, nextNumber, numberAt, savedNext } from '../numbering-common';
import { NUMBERING_RULES, NumberingRule, RuleStatus } from '../numbering-common.data';
import { PADDINGS, RESET_POLICIES, insertToken, maxSequence } from '../numbering-format';
import { NumberingStore } from '../numbering-store';
import { AUTO_NUMBERING_FIGURES, BUILDER_TOKENS, MORE_TOKENS, PAGE_SIZES } from './auto-numbering.data';

type RuleForm = Omit<NumberingRule, 'id'>;

const BLANK_RULE: RuleForm = {
  name: '', module: '', format: 'WO-{SITE}-{####}', current: 0, start: 1, padding: 6, reset: 'Yearly', scope: 'By Site', status: 'Active', site: 'S03'
};

@Component({
  selector: 'sps-numbering-auto-numbering',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, NumberingTabs, NumberingExtra],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../numbering-common.css', './auto-numbering.css'],
  templateUrl: './auto-numbering.html'
})
export class AutoNumberingPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(NumberingStore);
  private readonly nameInput = viewChild<ElementRef<HTMLInputElement>>('ruleName');

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Numbering Engine', link: '/platform-services/numbering-engine' },
    { label: 'Auto Numbering' }
  ];
  protected readonly Binary = Binary;
  protected readonly Plus = Plus;
  protected readonly Search = Search;
  protected readonly ListOrdered = ListOrdered;
  protected readonly Pencil = Pencil;
  protected readonly Copy = Copy;
  protected readonly Power = Power;
  protected readonly Info = Info;
  protected readonly CircleCheck = CircleCheck;
  protected readonly CircleX = CircleX;
  protected readonly EllipsisVertical = EllipsisVertical;
  protected readonly Download = Download;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
  protected readonly SlidersHorizontal = SlidersHorizontal;
  protected readonly X = X;

  protected readonly modules = this.store.moduleNames;
  protected readonly paddings = PADDINGS;
  protected readonly resets = RESET_POLICIES;
  protected readonly scopes = this.store.scopes;
  protected readonly builderTokens = BUILDER_TOKENS;
  protected readonly moreTokens = MORE_TOKENS;
  protected readonly allTokens = [...BUILDER_TOKENS, ...MORE_TOKENS];
  protected readonly pageSizes = PAGE_SIZES;
  protected readonly savedNext = savedNext;

  protected readonly tab = signal('auto-numbering');
  protected readonly rules = this.store.api ? this.store.rules : signal<NumberingRule[]>(NUMBERING_RULES.map((r) => ({ ...r })));

  constructor() {
    if (!this.store.api) return;
    this.store.load();
    // The rules were read (again): show the selected one as it is now, but keep what is being edited
    effect(() => {
      const list = this.rules();
      untracked(() => {
        const rule = list.find((r) => r.id === this.selectedId()) ?? list[0];
        if (!rule) { this.selectedId.set(''); this.base.set(null); return; }
        if (rule.id !== this.base()?.id || !this.dirty()) { this.select(rule.id); return; }
        this.base.set(rule);
        this.draft.update((d) => ({ ...d, status: rule.status, current: rule.current, server: rule.server }));
      });
    });
  }

  // ===== KPIs =====
  protected readonly kpis = computed<Kpi[]>(() => {
    const rules = this.rules();
    return [
      { label: 'Total Rules', value: num(rules.length), icon: ListOrdered, tone: 'green' },
      { label: 'Active Rules', value: num(rules.filter((r) => r.status === 'Active').length), icon: Layers, tone: 'purple' },
      { label: 'Number Series', value: num(this.store.api ? this.store.summary().numberSeries : AUTO_NUMBERING_FIGURES.numberSeries), icon: RefreshCw, tone: 'amber' },
      { label: 'Modules Covered', value: num(new Set(rules.map((r) => r.module)).size), icon: Tag, tone: 'blue' },
      { label: 'Numbers Generated', value: num(this.store.api ? this.store.summary().numbersGenerated : AUTO_NUMBERING_FIGURES.numbersGenerated), icon: Hash, tone: 'red' }
    ];
  });

  // ===== Table: filters, paging, selection =====
  protected readonly query = signal('');
  protected readonly moduleFilter = signal('');
  protected readonly statusFilter = signal('');
  protected readonly page = signal(1);
  protected readonly pageSize = signal(8);
  protected readonly menuFor = signal<string | null>(null);
  protected readonly checked = signal<ReadonlySet<string>>(new Set());

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.rules().filter((r) =>
      (!q || `${r.name} ${r.module} ${r.format} ${savedNext(r)}`.toLowerCase().includes(q)) &&
      (!this.moduleFilter() || r.module === this.moduleFilter()) &&
      (!this.statusFilter() || r.status === this.statusFilter())
    );
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  protected readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'Showing 0 of 0';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * this.pageSize() + 1} – ${Math.min(p * this.pageSize(), total)} of ${total}`;
  });
  protected readonly allChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));

  protected setFilter(which: 'query' | 'module' | 'status', value: string): void {
    ({ query: this.query, module: this.moduleFilter, status: this.statusFilter })[which].set(value);
    this.page.set(1);
  }
  protected goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }
  protected toggleCheck(id: string): void {
    const next = new Set(this.checked());
    if (next.has(id)) next.delete(id); else next.add(id);
    this.checked.set(next);
  }
  protected toggleAll(): void {
    const next = new Set(this.checked());
    const on = !this.allChecked();
    this.pageRows().forEach((r) => (on ? next.add(r.id) : next.delete(r.id)));
    this.checked.set(next);
  }
  protected clearChecked(): void {
    this.checked.set(new Set());
  }
  protected bulkStatus(status: RuleStatus): void {
    const ids = this.checked();
    if (this.store.api) {
      this.store.setRuleStatus([...ids], status, () => { this.toast.show(`${ids.size} rule(s) set to ${status}`); this.checked.set(new Set()); });
      return;
    }
    this.rules.update((list) => list.map((r) => (ids.has(r.id) ? { ...r, status } : r)));
    this.toast.show(`${ids.size} rule(s) set to ${status}`);
    this.checked.set(new Set());
    if (ids.has(this.selectedId())) this.select(this.selectedId());
  }

  protected exportCsv(): void {
    downloadCsv('numbering-rules', ['Rule Name', 'Module / Entity', 'Format', 'Next Number', 'Padding', 'Reset Policy', 'Scope', 'Status'],
      this.filtered().map((r) => [r.name, r.module, r.format, savedNext(r), r.padding, r.reset, r.scope, r.status]));
  }

  // ===== Details panel =====
  protected readonly selectedId = signal('NR-002');
  protected readonly selected = computed(() => this.rules().find((r) => r.id === this.selectedId()) ?? null);
  protected readonly draft = signal<NumberingRule>(this.store.api ? { ...BLANK_RULE, id: '' } : { ...NUMBERING_RULES[1]! });
  /** Api mode: the saved rule the draft was made from */
  private readonly base = signal<NumberingRule | null>(null);
  protected readonly tried = signal(false);
  protected readonly moreOpen = signal(false);
  protected readonly dirty = computed(() => {
    const s = this.store.api ? this.base() : this.selected();
    return !!s && JSON.stringify(s) !== JSON.stringify(this.draft());
  });
  protected readonly preview = computed(() => (this.dirty() ? nextNumber(this.draft()) : savedNext(this.draft())));
  protected readonly example = computed(() => exampleOutput(this.draft()));
  protected readonly formatError = computed(() => formatProblem(this.draft().format));

  protected select(id: string): void {
    const rule = this.rules().find((r) => r.id === id);
    if (!rule) return;
    this.selectedId.set(id);
    this.base.set(rule);
    this.draft.set({ ...rule });
    this.tried.set(false);
    this.menuFor.set(null);
  }
  protected setDraft<K extends keyof NumberingRule>(key: K, value: NumberingRule[K]): void {
    this.draft.update((d) => ({ ...d, [key]: value }));
  }
  protected addToken(code: string): void {
    this.draft.update((d) => ({ ...d, format: addCode(d.format, code, (m) => this.toast.show(m)) }));
    this.moreOpen.set(false);
  }
  protected edit(id = this.selectedId()): void {
    if (id !== this.selectedId()) this.select(id);
    this.menuFor.set(null);
    this.tab.set('auto-numbering');
    setTimeout(() => this.nameInput()?.nativeElement.focus());
  }
  protected save(): void {
    this.tried.set(true);
    const d = this.draft();
    if (!validRule(d)) { this.toast.show('Please complete the required fields'); return; }
    if (this.store.api) {
      this.store.saveRule(d, () => { this.select(d.id); this.toast.show(`${d.name.trim()} saved`); });
      return;
    }
    this.rules.update((list) => list.map((r) => (r.id === d.id ? { ...d, name: d.name.trim() } : r)));
    this.draft.update((x) => ({ ...x, name: x.name.trim() }));
    this.toast.show(`${d.name.trim()} saved`);
  }
  protected cancel(): void {
    this.select(this.selectedId());
  }
  protected duplicate(id = this.selectedId()): void {
    const src = this.rules().find((r) => r.id === id);
    if (!src) return;
    if (this.store.api) {
      this.store.duplicateRule(id, { name: `${src.name} (Copy)`, status: 'Inactive' }, (copy) => {
        this.select(copy.id);
        this.toast.show(`Duplicated as ${copy.name}`);
      });
      return;
    }
    const copy: NumberingRule = { ...src, id: this.newId(), name: `${src.name} (Copy)`, current: src.start - 1, status: 'Inactive' };
    this.rules.update((list) => [copy, ...list]);
    this.select(copy.id);
    this.page.set(1);
    this.toast.show(`Duplicated as ${copy.name}`);
  }
  protected toggleStatus(id = this.selectedId()): void {
    const r = this.rules().find((x) => x.id === id);
    if (!r) return;
    const status: RuleStatus = r.status === 'Active' ? 'Inactive' : 'Active';
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.setRuleStatus([id], status, () => this.toast.show(`${r.name} ${status === 'Active' ? 'activated' : 'deactivated'}`));
      return;
    }
    this.rules.update((list) => list.map((x) => (x.id === id ? { ...x, status } : x)));
    if (id === this.selectedId()) this.draft.update((d) => ({ ...d, status }));
    this.menuFor.set(null);
    this.toast.show(`${r.name} ${status === 'Active' ? 'activated' : 'deactivated'}`);
  }
  protected remove(id: string): void {
    const r = this.rules().find((x) => x.id === id);
    if (this.store.api) {
      this.menuFor.set(null);
      this.store.deleteRule(id, () => {
        this.checked.update((c) => new Set([...c].filter((x) => x !== id)));
        this.toast.show(`${r?.name ?? 'Rule'} deleted`);
      });
      return;
    }
    this.rules.update((list) => list.filter((x) => x.id !== id));
    this.menuFor.set(null);
    if (id === this.selectedId()) this.select(this.rules()[0]?.id ?? '');
    this.toast.show(`${r?.name ?? 'Rule'} deleted`);
  }

  // ===== Create drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly form = signal<RuleForm>({ ...BLANK_RULE });
  protected readonly formTried = signal(false);
  protected readonly formPreview = computed(() => nextNumber(this.form()));
  protected readonly formExample = computed(() => exampleOutput(this.form()));
  protected readonly formFormatError = computed(() => formatProblem(this.form().format));

  protected openCreate(): void {
    const s = this.store.settings();
    this.form.set(this.store.api
      // A yearly reset needs the year in the number, or numbers repeat
      ? { ...BLANK_RULE, format: 'WO-{SITE}-{YYYY}-{####}', site: '', padding: s.padding, reset: s.reset, scope: s.scope, manual: s.manual, lock: s.lock, server: FRESH }
      : { ...BLANK_RULE });
    this.formTried.set(false);
    this.drawerOpen.set(true);
  }
  protected setForm<K extends keyof RuleForm>(key: K, value: RuleForm[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }
  protected addFormToken(code: string): void {
    this.form.update((f) => ({ ...f, format: addCode(f.format, code, (m) => this.toast.show(m)) }));
  }
  protected create(): void {
    this.formTried.set(true);
    const f = this.form();
    if (!validRule(f)) return;
    if (this.store.api) {
      this.store.createRule(f, (saved) => {
        this.drawerOpen.set(false);
        this.select(saved.id);
        this.toast.show(`Numbering rule ${saved.name} created`);
      });
      return;
    }
    const rule: NumberingRule = { ...f, id: this.newId(), name: f.name.trim(), current: f.start - 1 };
    this.rules.update((list) => [rule, ...list]);
    this.drawerOpen.set(false);
    this.page.set(1);
    this.select(rule.id);
    this.toast.show(`Numbering rule ${rule.name} created`);
  }

  private newId(): string {
    const max = this.rules().reduce((m, r) => Math.max(m, Number(r.id.slice(3)) || 0), 0);
    return `NR-${String(max + 1).padStart(3, '0')}`;
  }
}

function formatProblem(format: string): string {
  if (!format.trim()) return 'Number format is required';
  if (!/\{#+\}/.test(format)) return 'Format needs a sequence token {####}';
  return '';
}

function validRule(r: RuleForm): boolean {
  return !!r.name.trim() && !!r.module && !formatProblem(r.format) && r.start >= 0 && r.padding > 0;
}

function addCode(format: string, code: string, warn: (m: string) => void): string {
  if (code.startsWith('{#')) {
    if (/\{#+\}/.test(format)) { warn('The format already has a sequence token'); return format; }
    return format ? `${format.replace(/-$/, '')}-${code}` : code;
  }
  return insertToken(format, code);
}

/** "WO-S03-000001, WO-S03-000002, …, WO-S03-999999" */
function exampleOutput(r: Pick<NumberingRule, 'format' | 'start' | 'padding' | 'site' | 'zeros' | 'server'>): string {
  const at = (n: number) => numberAt(r, n);
  const start = Math.max(0, Number(r.start) || 0);
  return `${at(start)}, ${at(start + (r.server?.step ?? 1))}, …, ${at(maxSequence(r.padding))}`;
}
