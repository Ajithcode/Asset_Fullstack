import { Component, ElementRef, SecurityContext, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { DomSanitizer } from '@angular/platform-browser';
import { FormsModule } from '@angular/forms';
import {
  Bell, Bold, ClipboardList, Copy, Download, EllipsisVertical, FilePen, Italic, LayoutGrid, Layers, Link, List, LucideAngularModule, Mail,
  MessageSquareText, Pencil, Plus, Search, TextAlignCenter, TextAlignStart, Underline, Upload, X, CircleCheck
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, downloadCsv, nextId, num } from '../../../kit';
import { batchText } from '../../../shared/platform-api';
import { CHANNELS, Channel } from '../common/notification-common.data';
import {
  NeChannels, NePager, NeTabs, TEMPLATE_PAGE_TABS, matches, modulePill, neCrumbs, pageSlice, parseChannels, parseCsv, readFileInput, statusPill, stripTags
} from '../common/notification-common';
import { templateToApi } from '../notification-api';
import { NotificationStore } from '../notification-store';
import {
  CATEGORIES, CSV_SAMPLE, FONTS, FONT_SIZES, HEADLINE, LIBRARY, LibraryItem, NotificationTemplate, PLACEHOLDERS, Placeholder, TEMPLATES,
  TemplateCategory, TemplateStatus, VERSIONS, VersionEntry
} from './templates.data';

type PageTab = 'templates' | 'library' | 'categories' | 'placeholders' | 'versions' | 'import';
type DetailTab = 'General' | 'Content' | 'Placeholders' | 'Usage';

interface TemplateForm {
  name: string;
  channel: Channel;
  category: string;
  subject: string;
  body: string;
  status: TemplateStatus;
}

const USER = 'Demo Admin';
const CODE_PREFIX: Record<Channel, string> = { Email: 'EMAIL', SMS: 'SMS', 'In-App': 'APP' };
/** Recipient names are greeting text, not detail rows in the email preview table */
const GREETING_TOKENS = ['Assignee_Name', 'Requestor_Name'];

const seed = {
  total: TEMPLATES.length,
  active: TEMPLATES.filter((t) => t.status === 'Active').length,
  draft: TEMPLATES.filter((t) => t.status === 'Draft').length,
  Email: TEMPLATES.filter((t) => t.channel === 'Email').length,
  SMS: TEMPLATES.filter((t) => t.channel === 'SMS').length,
  'In-App': TEMPLATES.filter((t) => t.channel === 'In-App').length
};

/** "{{WO_No}} and {{Qty}}" → ['WO_No', 'Qty'] */
function tokensOf(text: string): string[] {
  return [...new Set([...text.matchAll(/\{\{\s*([A-Za-z0-9_]+)\s*\}\}/g)].map((m) => m[1]!))];
}

function escapeHtml(text: string): string {
  return text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
}

@Component({
  selector: 'sps-notification-templates',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, NeTabs, NePager, NeChannels],
  templateUrl: './templates.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/notification-common.css', './templates.css']
})
export class NotificationTemplatesPage {
  private readonly toast = inject(Toast);
  private readonly sanitizer = inject(DomSanitizer);
  protected readonly store = inject(NotificationStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = neCrumbs('Templates');
  protected readonly tabs = TEMPLATE_PAGE_TABS;
  protected readonly icons = {
    ClipboardList, Search, List, LayoutGrid, Pencil, EllipsisVertical, Plus, Download, Upload, X, CircleCheck, Bold, Italic, Underline,
    TextAlignStart, TextAlignCenter, Link, Copy, FilePen
  };
  protected readonly channelList = CHANNELS;
  protected readonly fonts = FONTS;
  protected readonly fontSizes = FONT_SIZES;
  protected readonly library = LIBRARY;
  protected readonly csvSample = CSV_SAMPLE;
  protected readonly detailTabs: DetailTab[] = ['General', 'Content', 'Placeholders', 'Usage'];
  protected readonly statusPill = statusPill;
  protected readonly modulePill = modulePill;
  protected readonly stripTags = stripTags;

  protected readonly tab = signal<PageTab>('templates');
  private readonly mine = signal<NotificationTemplate[]>(TEMPLATES.map((t) => ({ ...t, usedBy: [...t.usedBy] })));
  private readonly mineCategories = signal<TemplateCategory[]>(CATEGORIES.map((c) => ({ ...c })));
  private readonly mineVersions = signal<VersionEntry[]>(VERSIONS.map((v) => ({ ...v })));
  protected readonly templates = computed(() => (this.api ? this.store.templates() : this.mine()));
  protected readonly categories = computed<TemplateCategory[]>(() =>
    this.api ? (this.store.options()?.categories.map((c) => ({ name: c.name, description: c.description ?? '' })) ?? []) : this.mineCategories());
  protected readonly versions = computed(() => (this.api ? this.store.versions() : this.mineVersions()));
  private readonly allPlaceholders = computed<Placeholder[]>(() => (this.api ? (this.store.options()?.placeholders ?? []) : PLACEHOLDERS));

  protected readonly query = signal('');
  protected readonly channel = signal('All');
  protected readonly category = signal('All');
  protected readonly status = signal('All');
  protected readonly view = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly selectedCode = signal(TEMPLATES[0]?.code ?? '');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly confirmId = signal<string | null>(null);
  protected readonly detailTab = signal<DetailTab>('Content');

  protected readonly filtered = computed(() =>
    this.templates().filter(
      (t) =>
        matches(this.query(), t.code, t.name, t.subject, stripTags(t.body)) &&
        (this.channel() === 'All' || t.channel === this.channel()) &&
        (this.category() === 'All' || t.category === this.category()) &&
        (this.status() === 'All' || t.status === this.status())
    )
  );
  protected readonly rows = computed(() => pageSlice(this.filtered(), this.page(), this.size()));
  protected readonly selected = computed<NotificationTemplate | null>(() => this.templates().find((t) => t.code === this.selectedCode()) ?? this.templates()[0] ?? null);
  protected readonly allChecked = computed(() => this.rows().length > 0 && this.rows().every((t) => this.checked().has(t.code)));

  protected readonly kpis = computed<Kpi[]>(() => {
    const list = this.templates();
    if (this.api) {
      const count = (of: (t: NotificationTemplate) => boolean) => (this.store.options() ? num(list.filter(of).length) : '–');
      return [
        { label: 'Total Templates', value: count(() => true), icon: Layers, tone: 'purple' },
        { label: 'Active Templates', value: count((t) => t.status === 'Active'), icon: CircleCheck, tone: 'green' },
        { label: 'Draft Templates', value: count((t) => t.status === 'Draft'), icon: FilePen, tone: 'amber' },
        { label: 'Email Templates', value: count((t) => t.channel === 'Email'), icon: Mail, tone: 'purple' },
        { label: 'SMS Templates', value: count((t) => t.channel === 'SMS'), icon: MessageSquareText, tone: 'blue' },
        { label: 'In-App Templates', value: count((t) => t.channel === 'In-App'), icon: Bell, tone: 'purple' }
      ];
    }
    // Design figures cover the whole library; shift them by the changes made on this page
    const adj = (base: number, seedCount: number, now: number) => num(base - seedCount + now);
    const by = (c: Channel) => list.filter((t) => t.channel === c).length;
    return [
      { label: 'Total Templates', value: adj(HEADLINE.total, seed.total, list.length), icon: Layers, tone: 'purple' },
      { label: 'Active Templates', value: adj(HEADLINE.active, seed.active, list.filter((t) => t.status === 'Active').length), icon: CircleCheck, tone: 'green' },
      { label: 'Draft Templates', value: adj(HEADLINE.draft, seed.draft, list.filter((t) => t.status === 'Draft').length), icon: FilePen, tone: 'amber' },
      { label: 'Email Templates', value: adj(HEADLINE.email, seed.Email, by('Email')), icon: Mail, tone: 'purple' },
      { label: 'SMS Templates', value: adj(HEADLINE.sms, seed.SMS, by('SMS')), icon: MessageSquareText, tone: 'blue' },
      { label: 'In-App Templates', value: adj(HEADLINE.inApp, seed['In-App'], by('In-App')), icon: Bell, tone: 'purple' }
    ];
  });

  constructor() {
    if (!this.api) return;
    this.store.open('templates');
    // The editor follows the selected template until its text is edited
    effect(() => {
      const t = this.selected();
      untracked(() => { if (t && (t.code !== this.shown.code || !this.contentChanged())) this.loadContent(t); });
    });
  }

  protected selectTab(key: string): void {
    this.tab.set(key as PageTab);
  }

  protected setFilter(sig: 'query' | 'channel' | 'category' | 'status', value: string): void {
    this[sig].set(value);
    this.page.set(1);
  }

  /** Text shown in the "Subject / Message (Preview)" column */
  protected previewOf(t: NotificationTemplate): string {
    return t.channel === 'Email' ? t.subject : stripTags(t.body);
  }

  // ----- selection, row actions -----
  protected select(t: NotificationTemplate): void {
    this.selectedCode.set(t.code);
    this.menuId.set(null);
    this.loadContent(t);
  }

  protected toggleCheck(code: string, on: boolean): void {
    this.checked.update((s) => {
      const next = new Set(s);
      if (on) next.add(code);
      else next.delete(code);
      return next;
    });
  }

  protected toggleAll(on: boolean): void {
    this.checked.update((s) => {
      const next = new Set(s);
      this.rows().forEach((t) => (on ? next.add(t.code) : next.delete(t.code)));
      return next;
    });
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected bulk(action: 'Active' | 'Archived' | 'delete'): void {
    const ids = this.checked();
    if (this.api) {
      const rows = this.templates().filter((t) => ids.has(t.code));
      const done = (refused: string[]) => {
        this.toast.show(batchText(rows.length, refused, `template(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'archived'}`));
        this.clearChecked();
      };
      if (action === 'delete') this.store.remove('templates', rows, done);
      else this.store.setStatus('templates', rows, action, done);
      return;
    }
    if (action === 'delete') this.mine.update((list) => list.filter((t) => !ids.has(t.code)));
    else this.mine.update((list) => list.map((t) => (ids.has(t.code) ? { ...t, status: action } : t)));
    this.toast.show(`${ids.size} template(s) ${action === 'delete' ? 'deleted' : action === 'Active' ? 'activated' : 'archived'}`);
    this.clearChecked();
    this.ensureSelection();
  }

  protected setStatus(t: NotificationTemplate, status: TemplateStatus): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.setStatus('templates', [t], status, () => this.toast.show(`${t.code} is now ${status}`));
      return;
    }
    this.patch(t.code, { status });
    this.menuId.set(null);
    this.toast.show(`${t.code} is now ${status}`);
  }

  protected duplicate(t: NotificationTemplate): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.save('templates', null, templateToApi({ ...t, name: `${t.name} (Copy)`, status: 'Draft' }), (saved) => {
        this.selectedCode.set(saved.code!);
        this.toast.show(`${t.code} duplicated as ${saved.code}`);
      });
      return;
    }
    const copy: NotificationTemplate = { ...t, code: this.newCode(t.channel), name: `${t.name} (Copy)`, status: 'Draft', version: 1, usedBy: [], sentLast30: 0, lastUpdated: this.now() };
    this.mine.update((list) => [copy, ...list]);
    this.select(copy);
    this.toast.show(`${t.code} duplicated as ${copy.code}`);
  }

  protected remove(code: string): void {
    if (this.api) {
      const t = this.templates().find((x) => x.code === code);
      this.confirmId.set(null);
      if (t) this.store.remove('templates', [t], () => this.toast.show(`${code} deleted`));
      return;
    }
    this.mine.update((list) => list.filter((t) => t.code !== code));
    this.confirmId.set(null);
    this.ensureSelection();
    this.toast.show(`${code} deleted`);
  }

  private ensureSelection(): void {
    if (!this.selected()) {
      const first = this.templates()[0];
      this.selectedCode.set(first?.code ?? '');
      if (first) this.loadContent(first);
    }
  }

  private patch(code: string, changes: Partial<NotificationTemplate>): void {
    this.mine.update((list) => list.map((t) => (t.code === code ? { ...t, ...changes } : t)));
  }

  private newCode(channel: Channel): string {
    const n = nextId(this.templates().map((t) => t.code), '', 3);
    return `TPL-${CODE_PREFIX[channel]}-${n}`;
  }

  private now(): string {
    return dateTimeLabel().replace(',', '');
  }

  // ----- Content tab (editor) -----
  private readonly editor = viewChild<ElementRef<HTMLDivElement>>('editor');
  protected contentSubject = TEMPLATES[0]?.subject ?? '';
  /** Live body text; for Email it mirrors the editor's HTML */
  protected readonly contentBody = signal(TEMPLATES[0]?.body ?? '');
  /** HTML pushed into the contenteditable when it is (re)created */
  protected readonly editorSeed = signal(TEMPLATES[0]?.body ?? '');
  /** What the editor was filled with */
  private shown = { code: TEMPLATES[0]?.code ?? '', subject: this.contentSubject, body: TEMPLATES[0]?.body ?? '' };
  protected readonly contentSubmitted = signal(false);
  protected font = FONTS[0]!;
  protected fontSize = 14;

  protected readonly previewRows = computed(() => {
    const s = this.selected();
    if (!s) return [];
    return tokensOf(`${this.contentSubject} ${this.contentBody()}`)
      .filter((t) => !GREETING_TOKENS.includes(t))
      .map((t) => ({ token: t, label: this.allPlaceholders().find((p) => p.token === t)?.label ?? t.replace(/_/g, ' ') }));
  });
  protected readonly bodyLength = computed(() => stripTags(this.contentBody()).length);

  private contentChanged(): boolean {
    return this.contentSubject !== this.shown.subject || this.contentBody() !== this.shown.body;
  }

  /** Templates are shared: only harmless HTML goes into the page */
  private safe(html: string): string {
    return this.sanitizer.sanitize(SecurityContext.HTML, html) ?? '';
  }

  /** The editor's HTML; alignment as an attribute, which survives cleaning */
  private htmlOf(el: HTMLElement): string {
    return el.innerHTML.replace(/style="text-align: (left|center|right|justify);?"/g, 'align="$1"');
  }

  private loadContent(t: NotificationTemplate): void {
    this.shown = { code: t.code, subject: t.subject, body: t.body };
    this.contentSubject = t.subject;
    this.contentBody.set(t.body);
    this.editorSeed.set(t.body);
    this.contentSubmitted.set(false);
    const el = this.editor()?.nativeElement;
    if (el) el.innerHTML = this.safe(t.body);
  }

  protected onEditorInput(el: HTMLDivElement): void {
    this.contentBody.set(this.htmlOf(el));
  }

  /** Toolbar formatting on the current selection in the editor */
  protected format(command: string, value?: string): void {
    const el = this.editor()?.nativeElement;
    if (!el) return;
    el.focus();
    document.execCommand(command, false, value);
    this.contentBody.set(this.htmlOf(el));
  }

  protected addLink(): void {
    const url = prompt('Link URL', 'https://');
    if (url && url !== 'https://') this.format('createLink', url);
  }

  protected insertToken(token: string): void {
    const s = this.selected();
    if (!s) return;
    const text = `{{${token}}}`;
    const body = `${this.contentBody()} ${text}`.trim();
    this.contentBody.set(body);
    this.editorSeed.set(body);
    const el = this.editor()?.nativeElement;
    if (el) el.innerHTML = this.safe(body);
    this.detailTab.set('Content');
    this.toast.show(`${text} added to the message`);
  }

  protected contentErrors(): { subject: boolean; body: boolean } {
    const s = this.selected();
    return { subject: !!s && s.channel !== 'SMS' && !this.contentSubject.trim(), body: !stripTags(this.contentBody()) };
  }

  protected saveContent(): void {
    const s = this.selected();
    if (!s) return;
    this.contentSubmitted.set(true);
    const e = this.contentErrors();
    if (e.subject || e.body) return;
    if (this.api) {
      this.store.save('templates', s.id, templateToApi({ ...s, subject: this.contentSubject.trim(), body: this.contentBody() }), () => {
        const saved = this.templates().find((t) => t.code === s.code);
        if (saved) this.loadContent(saved);
        this.toast.show(`${s.code} saved as version ${saved?.version ?? s.version + 1}`);
      });
      return;
    }
    const version = s.version + 1;
    const date = this.now();
    this.patch(s.code, { subject: this.contentSubject.trim(), body: this.contentBody(), version, lastUpdated: date });
    this.mineVersions.update((list) => [{ code: s.code, version, changedBy: USER, date, note: 'Content updated' }, ...list]);
    this.contentSubmitted.set(false);
    this.toast.show(`${s.code} saved as version ${version}`);
  }

  protected cancelContent(): void {
    const s = this.selected();
    if (s) this.loadContent(s);
  }

  protected sendTest(): void {
    const s = this.selected();
    if (s && this.api) {
      if (this.contentChanged()) this.toast.show('Save the message first: the test sends what is saved');
      else this.store.test('templates', s.id!);
      return;
    }
    if (s) this.toast.show(`Test ${s.channel} for ${s.code} sent to ${USER}`);
  }

  // ----- Placeholders -----
  protected readonly placeholderQuery = signal('');
  protected readonly placeholders = computed(() =>
    this.allPlaceholders().filter((p) => matches(this.placeholderQuery(), p.token, p.label, p.description, p.module))
  );
  protected readonly usedTokens = computed(() => {
    const s = this.selected();
    return s ? tokensOf(`${s.subject} ${s.body}`) : [];
  });
  protected placeholderOf(token: string): Placeholder | undefined {
    return this.allPlaceholders().find((p) => p.token === token);
  }

  protected copyToken(token: string): void {
    const text = `{{${token}}}`;
    navigator.clipboard?.writeText(text).then(
      () => this.toast.show(`${text} copied`),
      () => this.toast.show('Copy failed – select the text instead')
    );
  }

  // ----- Categories -----
  protected newCategory = { name: '', description: '' };
  protected readonly categorySubmitted = signal(false);
  protected readonly categoryRows = computed(() =>
    this.categories().map((c) => {
      const list = this.templates().filter((t) => t.category === c.name);
      return { ...c, total: list.length, active: list.filter((t) => t.status === 'Active').length };
    })
  );

  protected categoryError(): string {
    const name = this.newCategory.name.trim();
    if (!name) return 'Category name is required';
    if (this.categories().some((c) => c.name.toLowerCase() === name.toLowerCase())) return 'This category already exists';
    return '';
  }

  protected addCategory(): void {
    this.categorySubmitted.set(true);
    if (this.categoryError()) return;
    const cat = { name: this.newCategory.name.trim(), description: this.newCategory.description.trim() };
    if (this.api) {
      this.store.addCategory(cat, () => {
        this.newCategory = { name: '', description: '' };
        this.categorySubmitted.set(false);
        this.toast.show(`Category "${cat.name}" added`);
      });
      return;
    }
    this.mineCategories.update((list) => [...list, cat]);
    this.newCategory = { name: '', description: '' };
    this.categorySubmitted.set(false);
    this.toast.show(`Category "${cat.name}" added`);
  }

  protected removeCategory(name: string): void {
    if (this.templates().some((t) => t.category === name)) {
      this.toast.show(`"${name}" is used by templates and cannot be removed`);
      return;
    }
    if (this.api) {
      this.store.removeCategory(name, () => this.toast.show(`Category "${name}" removed`));
      return;
    }
    this.mineCategories.update((list) => list.filter((c) => c.name !== name));
    this.toast.show(`Category "${name}" removed`);
  }

  protected filterByCategory(name: string): void {
    this.setFilter('category', name);
    this.tab.set('templates');
  }

  // ----- Version history -----
  protected readonly versionQuery = signal('');
  protected readonly versionRows = computed(() =>
    this.versions().filter((v) => matches(this.versionQuery(), v.code, v.changedBy, v.note))
  );
  protected isCurrent(v: VersionEntry): boolean {
    return this.templates().find((t) => t.code === v.code)?.version === v.version;
  }

  protected restore(v: VersionEntry): void {
    const t = this.templates().find((x) => x.code === v.code);
    if (!t) {
      this.toast.show(`${v.code} no longer exists`);
      return;
    }
    if (this.api) {
      this.store.restore(v, (saved) => this.toast.show(`${v.code} v${v.version} restored as draft v${saved.revision}`));
      return;
    }
    const version = t.version + 1;
    const date = this.now();
    this.patch(t.code, { version, lastUpdated: date, status: 'Draft' });
    this.mineVersions.update((list) => [{ code: t.code, version, changedBy: USER, date, note: `Restored from v${v.version}` }, ...list]);
    this.toast.show(`${t.code} v${v.version} restored as draft v${version}`);
  }

  // ----- Create / edit drawer -----
  protected readonly drawerOpen = signal(false);
  protected readonly editingCode = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: TemplateForm = this.blankForm();

  private blankForm(): TemplateForm {
    return { name: '', channel: 'Email', category: '', subject: '', body: '', status: 'Draft' };
  }

  protected openCreate(from?: LibraryItem): void {
    this.form = from
      ? { name: from.name, channel: from.channel, category: from.category, subject: from.subject, body: stripTags(from.body), status: 'Draft' }
      : this.blankForm();
    this.editingCode.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  protected openEdit(t: NotificationTemplate): void {
    this.form = { name: t.name, channel: t.channel, category: t.category, subject: t.subject, body: t.channel === 'Email' ? stripTags(t.body) : t.body, status: t.status };
    this.editingCode.set(t.code);
    this.submitted.set(false);
    this.menuId.set(null);
    this.drawerOpen.set(true);
  }

  protected formErrors(): Record<'name' | 'category' | 'subject' | 'body', boolean> {
    const f = this.form;
    return { name: !f.name.trim(), category: !f.category, subject: f.channel !== 'SMS' && !f.subject.trim(), body: !f.body.trim() };
  }

  protected formInvalid(): boolean {
    return Object.values(this.formErrors()).some(Boolean);
  }

  protected saveTemplate(): void {
    this.submitted.set(true);
    if (this.formInvalid()) return;
    const f = this.form;
    const code = this.editingCode();
    const existing = code ? this.templates().find((t) => t.code === code) : undefined;
    // Keep rich Email HTML when the plain text was not changed in the drawer
    const body = f.channel === 'Email' ? (existing && stripTags(existing.body) === f.body.trim() ? existing.body : escapeHtml(f.body.trim())) : f.body.trim();
    const data = { name: f.name.trim(), channel: f.channel, category: f.category, subject: f.channel === 'SMS' ? '' : f.subject.trim(), body, status: f.status, lastUpdated: this.now() };
    if (this.api) {
      this.store.save('templates', existing?.id, templateToApi(data), (saved) => {
        const t = this.templates().find((x) => x.code === saved.code);
        if (t) this.select(t);
        this.tab.set('templates');
        this.drawerOpen.set(false);
        this.toast.show(`${saved.code} ${existing ? 'updated' : 'created'}`);
      });
      return;
    }
    if (existing) {
      this.patch(existing.code, { ...data, version: existing.version + 1 });
      this.mineVersions.update((list) => [{ code: existing.code, version: existing.version + 1, changedBy: USER, date: data.lastUpdated, note: 'Details edited' }, ...list]);
      this.loadContent({ ...existing, ...data });
      this.toast.show(`${existing.code} updated`);
    } else {
      const t: NotificationTemplate = { ...data, code: this.newCode(f.channel), version: 1, usedBy: [], sentLast30: 0 };
      this.mine.update((list) => [t, ...list]);
      this.mineVersions.update((list) => [{ code: t.code, version: 1, changedBy: USER, date: t.lastUpdated, note: 'Initial version' }, ...list]);
      this.select(t);
      this.tab.set('templates');
      this.toast.show(`${t.code} created`);
    }
    this.drawerOpen.set(false);
  }

  // ----- Import / export -----
  protected exportChannel = 'All';
  protected readonly lastImport = signal('');

  protected exportCsv(channel = 'All'): void {
    const rows = this.templates().filter((t) => channel === 'All' || t.channel === channel);
    downloadCsv(
      'notification-templates',
      ['Template Code', 'Template Name', 'Channel', 'Category', 'Subject', 'Message', 'Status', 'Last Updated', 'Version'],
      rows.map((t) => [t.code, t.name, t.channel, t.category, t.subject, stripTags(t.body), t.status, t.lastUpdated, t.version])
    );
  }

  protected importCsv(event: Event): void {
    readFileInput(event, (text) => {
      const added: NotificationTemplate[] = [];
      const existing = () => [...this.templates(), ...added].map((t) => t.code);
      for (const row of parseCsv(text)) {
        const name = row['template name'] ?? '';
        const channel = parseChannels(row['channel'] ?? '')[0];
        const body = row['message'] ?? '';
        if (!name || !channel || !body) continue;
        const status = (['Active', 'Draft', 'Archived'] as TemplateStatus[]).find((s) => s === row['status']) ?? 'Draft';
        const code = `TPL-${CODE_PREFIX[channel]}-${nextId(existing(), '', 3)}`;
        added.push({
          code, name, channel, category: row['category'] || 'Operations', subject: channel === 'SMS' ? '' : row['subject'] || name,
          body: channel === 'Email' ? escapeHtml(body) : body, status, lastUpdated: this.now(), version: 1, usedBy: [], sentLast30: 0
        });
      }
      if (this.api && added.length) {
        this.store.create('templates', added.map((t) => ({ name: t.name, body: templateToApi(t) })), (refused) => {
          const done = batchText(added.length, refused, 'template(s) imported');
          this.lastImport.set(done);
          this.toast.show(done);
        });
        return;
      }
      this.mine.update((list) => [...added, ...list]);
      const msg = added.length ? `${added.length} template(s) imported` : 'No valid rows found (needs Template Name, Channel and Message)';
      this.lastImport.set(msg);
      this.toast.show(msg);
    });
  }

  protected copySample(): void {
    navigator.clipboard?.writeText(CSV_SAMPLE).then(
      () => this.toast.show('Sample CSV copied'),
      () => this.toast.show('Copy failed – select the text instead')
    );
  }
}
