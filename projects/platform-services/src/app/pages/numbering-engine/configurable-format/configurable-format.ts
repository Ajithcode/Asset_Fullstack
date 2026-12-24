import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CalendarCog, ChevronLeft, ChevronRight, CircleCheck, CircleX, EllipsisVertical, Eye, GripVertical, LucideAngularModule, Plus, RotateCcw, Save, Search,
  Settings, SlidersHorizontal, Tag, Tags, X, Wand
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast } from '../../../kit';
import { NumberingExtra, NumberingTabs } from '../numbering-common';
import { NumberingRule } from '../numbering-common.data';
import {
  FmtToken, RESET_POLICIES, SAMPLE_DATE, SITE_CODES, TokenKind, fromIsoDate, isoDate, newToken, parseFormat, renderTokens, tokenCode, tokensToFormat
} from '../numbering-format';
import { NumberingStore } from '../numbering-store';
import { FORMAT_TEMPLATES, FormatTemplate, SAMPLE_ORG, TOKEN_CATALOG } from './configurable-format.data';

type FormatSettings = Omit<FormatTemplate, 'id' | 'format'>;

const BLANK_FORMAT: FormatTemplate = {
  id: '', name: '', module: '', description: '', format: 'NEW-{YYYY}-{####}', start: 1, padding: 6, reset: 'Yearly', scope: 'Global', zeros: true, manual: false, lock: true, status: 'Active'
};

/** A numbering rule as a format: the same record on the server */
const templateOf = (r: NumberingRule): FormatTemplate => ({
  id: r.id, name: r.name, module: r.module, description: r.description ?? '', format: tokensToFormat(parseFormat(r.format), r.padding), start: r.start, padding: r.padding, reset: r.reset,
  scope: r.scope, zeros: r.zeros !== false, manual: !!r.manual, lock: !!r.lock, status: r.status
});

interface NewFormat {
  name: string;
  module: string;
  description: string;
  base: string;
}

@Component({
  selector: 'sps-numbering-configurable-format',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, NumberingTabs, NumberingExtra],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../numbering-common.css', './configurable-format.css'],
  templateUrl: './configurable-format.html'
})
export class ConfigurableFormatPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(NumberingStore);

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Numbering Engine', link: '/platform-services/numbering-engine' },
    { label: 'Configurable Format' }
  ];
  protected readonly Settings = Settings;
  protected readonly Plus = Plus;
  protected readonly Search = Search;
  protected readonly Tag = Tag;
  protected readonly Tags = Tags;
  protected readonly CircleCheck = CircleCheck;
  protected readonly CircleX = CircleX;
  protected readonly Save = Save;
  protected readonly RotateCcw = RotateCcw;
  protected readonly EllipsisVertical = EllipsisVertical;
  protected readonly GripVertical = GripVertical;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
  protected readonly X = X;
  protected readonly Eye = Eye;
  protected readonly Wand = Wand;
  protected readonly CalendarCog = CalendarCog;
  protected readonly SlidersHorizontal = SlidersHorizontal;

  protected readonly modules = this.store.moduleNames;
  protected readonly paddings = Array.from({ length: 10 }, (_, i) => i + 1);
  protected readonly resets = RESET_POLICIES;
  protected readonly scopes = this.store.scopes;
  protected readonly sites = [...new Set(SITE_CODES)];
  protected readonly catalog = TOKEN_CATALOG;
  protected readonly tab = signal('configurable-format');

  // ===== Template list =====
  protected readonly templates = signal<FormatTemplate[]>(this.store.api ? [] : FORMAT_TEMPLATES.map((t) => ({ ...t })));

  constructor() {
    if (!this.store.api) return;
    this.store.load();
    // The formats were read (again): show the selected one as it is now, but keep what is being edited
    effect(() => {
      const list = this.store.rules().map(templateOf).sort((a, b) => a.name.localeCompare(b.name));
      untracked(() => {
        const dirty = this.dirty();
        this.templates.set(list);
        const t = list.find((x) => x.id === this.selectedId()) ?? list[0];
        if (!t) { this.selectedId.set(''); this.base.set(null); this.draft.set(settingsOf(BLANK_FORMAT)); this.tokens.set([]); return; }
        if (t.id !== this.base()?.id || !dirty) { this.select(t.id); return; }
        this.base.set(t);
        this.draft.update((d) => ({ ...d, status: t.status }));
      });
    });
  }
  protected readonly query = signal('');
  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.templates().filter((t) => !q || `${t.name} ${t.module}`.toLowerCase().includes(q));
  });
  protected readonly selectedId = signal('FT-01');
  protected readonly selected = computed(() => this.templates().find((t) => t.id === this.selectedId()) ?? null);

  // ===== Editor =====
  protected readonly draft = signal<FormatSettings>(settingsOf(this.store.api ? BLANK_FORMAT : FORMAT_TEMPLATES[0]!));
  /** Api mode: the saved format the draft was made from */
  private readonly base = signal<FormatTemplate | null>(null);
  protected readonly tokens = signal<FmtToken[]>(this.store.api ? [] : parseFormat(FORMAT_TEMPLATES[0]!.format));
  protected readonly tried = signal(false);
  protected readonly menuOpen = signal(false);
  protected readonly editingText = signal<number | null>(null);

  // Sample values for the preview
  protected readonly sampleSite = signal('S03');
  protected readonly sampleDate = signal(isoDate(this.store.api ? new Date() : SAMPLE_DATE));
  protected readonly sampleSeq = signal(1);
  protected readonly showNext = signal(false);

  protected readonly formatString = computed(() => tokensToFormat(this.tokens(), this.draft().padding));
  protected readonly preview = computed(() => this.render(this.sampleSeq()));
  protected readonly nextFive = computed(() => Array.from({ length: 5 }, (_, i) => this.render(this.sampleSeq() + i)));
  protected readonly hasSeq = computed(() => this.tokens().some((t) => t.kind === 'SEQ'));
  protected readonly dirty = computed(() => {
    const s = this.store.api ? this.base() : this.selected();
    return !!s && (JSON.stringify(settingsOf(s)) !== JSON.stringify(this.draft()) || s.format !== this.formatString());
  });

  private render(seq: number): string {
    const d = this.draft();
    return renderTokens(this.tokens(), { site: this.sampleSite(), date: fromIsoDate(this.sampleDate()), seq, padding: d.padding, zeros: d.zeros, ...SAMPLE_ORG });
  }

  protected chipCode(t: FmtToken): string {
    return t.kind === 'TEXT' ? t.text || '(empty)' : tokenCode(t, this.draft().padding);
  }
  protected chipLabel(t: FmtToken): string {
    return t.kind === 'TEXT' ? 'Text' : TOKEN_CATALOG.find((c) => c.kind === t.kind)?.short ?? t.kind;
  }

  protected select(id: string): void {
    const t = this.templates().find((x) => x.id === id);
    if (!t) return;
    this.selectedId.set(id);
    this.base.set(t);
    this.draft.set(settingsOf(t));
    this.tokens.set(parseFormat(t.format));
    this.sampleSeq.set(t.start);
    this.tried.set(false);
    this.editingText.set(null);
    this.menuOpen.set(false);
  }
  protected setField<K extends keyof FormatSettings>(key: K, value: FormatSettings[K]): void {
    this.draft.update((d) => ({ ...d, [key]: value }));
    if (key === 'start') this.sampleSeq.set(Number(value) || 0);
  }

  // ===== Token builder: add / remove / reorder / edit =====
  protected addToken(kind: TokenKind, at?: number): void {
    if (kind === 'SEQ' && this.hasSeq()) { this.toast.show('The format already has a sequence token'); return; }
    const token = newToken(kind, kind === 'TEXT' ? '-' : undefined);
    this.tokens.update((list) => {
      const next = [...list];
      if (at !== undefined) { next.splice(at, 0, token); return next; }
      // Clicked tokens go before a trailing sequence, with "-" separators around them
      const seqLast = next.length > 0 && next[next.length - 1]!.kind === 'SEQ';
      const pos = seqLast ? next.length - 1 : next.length;
      const before = next[pos - 1];
      const insert = kind !== 'TEXT' && before && before.kind !== 'TEXT' ? [newToken('TEXT', '-'), token] : [token];
      if (seqLast && kind !== 'TEXT') insert.push(newToken('TEXT', '-'));
      next.splice(pos, 0, ...insert);
      return next;
    });
    if (kind === 'TEXT') this.editingText.set(token.id);
  }
  protected removeToken(id: number): void {
    this.tokens.update((list) => list.filter((t) => t.id !== id));
  }
  protected moveToken(index: number, delta: number): void {
    const to = index + delta;
    this.tokens.update((list) => {
      if (to < 0 || to >= list.length) return list;
      const next = [...list];
      const [t] = next.splice(index, 1);
      next.splice(to, 0, t!);
      return next;
    });
  }
  protected setText(id: number, text: string): void {
    this.tokens.update((list) => list.map((t) => (t.id === id ? { ...t, text } : t)));
  }

  // Native drag & drop: "new:<KIND>" from the palette, "move:<index>" within the builder
  protected readonly dropAt = signal<number | null>(null);
  protected dragStart(ev: DragEvent, payload: string): void {
    ev.dataTransfer?.setData('text/plain', payload);
    if (ev.dataTransfer) ev.dataTransfer.effectAllowed = 'copyMove';
  }
  protected dragOver(ev: DragEvent, index: number): void {
    ev.preventDefault();
    ev.stopPropagation();
    this.dropAt.set(index);
  }
  protected drop(ev: DragEvent, index: number): void {
    ev.preventDefault();
    ev.stopPropagation();
    this.dropAt.set(null);
    const data = ev.dataTransfer?.getData('text/plain') ?? '';
    if (data.startsWith('new:')) {
      this.addToken(data.slice(4) as TokenKind, index);
    } else if (data.startsWith('move:')) {
      const from = Number(data.slice(5));
      this.tokens.update((list) => {
        const next = [...list];
        const [t] = next.splice(from, 1);
        if (!t) return list;
        next.splice(from < index ? index - 1 : index, 0, t);
        return next;
      });
    }
  }

  // ===== Save / cancel / menu =====
  protected save(): void {
    this.tried.set(true);
    const d = this.draft();
    if (!this.selected()) { this.toast.show('Create a format first'); return; }
    if (!d.name.trim() || !d.module || !this.hasSeq() || !(d.start >= 0)) {
      this.toast.show(!this.hasSeq() ? 'Add a sequence token {####} to the format' : 'Please complete the required fields');
      return;
    }
    const format = this.formatString();
    if (this.store.api) {
      const id = this.selectedId();
      const rule = this.store.rules().find((r) => r.id === id);
      if (rule) this.store.saveRule({ ...rule, ...d, format }, () => { this.select(id); this.toast.show(`${d.name.trim()} saved – ${format}`); });
      return;
    }
    this.templates.update((list) => list.map((t) => (t.id === this.selectedId() ? { ...t, ...d, name: d.name.trim(), format } : t)));
    this.draft.update((x) => ({ ...x, name: x.name.trim() }));
    this.toast.show(`${d.name.trim()} saved – ${format}`);
  }
  protected cancel(): void {
    this.select(this.selectedId());
  }
  protected toggleStatus(): void {
    const status = this.draft().status === 'Active' ? 'Inactive' : 'Active';
    if (this.store.api) {
      this.menuOpen.set(false);
      const saved = this.selected();
      if (!saved) return;
      const to = saved.status === 'Active' ? 'Inactive' : 'Active';
      this.store.setRuleStatus([saved.id], to, () => this.toast.show(`Format ${to === 'Active' ? 'activated' : 'deactivated'}`));
      return;
    }
    this.templates.update((list) => list.map((t) => (t.id === this.selectedId() ? { ...t, status } : t)));
    this.draft.update((d) => ({ ...d, status }));
    this.menuOpen.set(false);
    this.toast.show(`Format ${status === 'Active' ? 'activated' : 'deactivated'}`);
  }
  protected duplicate(): void {
    const s = this.selected();
    if (!s) return;
    if (this.store.api) {
      this.store.duplicateRule(s.id, { name: `${s.name} (Copy)`, status: 'Inactive' }, (copy) => { this.select(copy.id); this.toast.show(`Duplicated as ${copy.name}`); });
      return;
    }
    const copy: FormatTemplate = { ...s, ...this.draft(), format: this.formatString(), id: this.newId(), name: `${this.draft().name} (Copy)`, status: 'Inactive' };
    this.templates.update((list) => [...list, copy]);
    this.select(copy.id);
    this.toast.show(`Duplicated as ${copy.name}`);
  }
  protected remove(): void {
    const name = this.selected()?.name;
    if (this.store.api) {
      this.menuOpen.set(false);
      if (this.selected()) this.store.deleteRule(this.selectedId(), () => this.toast.show(`${name} deleted`));
      return;
    }
    this.templates.update((list) => list.filter((t) => t.id !== this.selectedId()));
    const first = this.templates()[0];
    if (first) this.select(first.id);
    this.menuOpen.set(false);
    this.toast.show(`${name} deleted`);
  }
  protected previewNow(): void {
    this.showNext.set(true);
    this.toast.show(`Preview: ${this.preview()}`);
  }

  // ===== Create drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly form = signal<NewFormat>({ name: '', module: '', description: '', base: '' });
  protected readonly formTried = signal(false);
  protected setForm<K extends keyof NewFormat>(key: K, value: NewFormat[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }
  protected openCreate(): void {
    this.form.set({ name: '', module: '', description: '', base: '' });
    this.formTried.set(false);
    this.drawerOpen.set(true);
  }
  protected create(): void {
    this.formTried.set(true);
    const f = this.form();
    if (!f.name.trim() || !f.module) return;
    const base = this.templates().find((t) => t.id === f.base);
    if (this.store.api) {
      const from = this.store.rules().find((r) => r.id === f.base);
      const s = this.store.settings();
      const start = from ?? { ...BLANK_FORMAT, padding: s.padding, manual: s.manual, lock: s.lock, current: 0, site: '' };
      this.store.createRule({ ...start, name: f.name.trim(), module: f.module, description: f.description.trim(), status: undefined }, (saved) => {
        this.drawerOpen.set(false);
        this.select(saved.id);
        this.toast.show(`Format ${saved.name} created${saved.status === 'Active' ? '' : ' (inactive: another format numbers the same records)'}`);
      });
      return;
    }
    const created: FormatTemplate = {
      ...(base ?? FORMAT_TEMPLATES[0]!),
      id: this.newId(), name: f.name.trim(), module: f.module, description: f.description.trim(),
      format: base?.format ?? 'NEW-{YYYY}-{####}', status: 'Active'
    };
    this.templates.update((list) => [...list, created]);
    this.drawerOpen.set(false);
    this.select(created.id);
    this.toast.show(`Format ${created.name} created`);
  }

  private newId(): string {
    const max = this.templates().reduce((m, t) => Math.max(m, Number(t.id.slice(3)) || 0), 0);
    return `FT-${String(max + 1).padStart(2, '0')}`;
  }
}

function settingsOf(t: FormatTemplate): FormatSettings {
  const { id: _id, format: _format, ...rest } = t;
  return { ...rest };
}

