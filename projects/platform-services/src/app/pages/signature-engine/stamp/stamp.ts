import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  BadgeCheck, Calendar, ChevronLeft, ChevronRight, CircleCheck, CircleX, Download, EllipsisVertical, FilePen, FileText, Library, LucideAngularModule, Maximize,
  Minimize, PenLine, Plus, Search, Stamp, ZoomIn, Info
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, downloadCsv, num } from '../../../kit';
import { DocPreview } from '../../document-engine/document-engine-parts';
import { MockDoc, SignatureExtra, SignatureTabs, StampView } from '../signature-common';
import { SIG_API, SignatureStore, at, copyName } from '../signature-store';
import { BORDER_STYLES, FONTS, FONT_SIZES, SAMPLE_SIGNER, STAMPS, STAMP_CATEGORIES, STAMP_FIGURES, ApiStamp, ApiStampRow, StampDef, stampFromApi, stampToApi } from './stamp.data';

const HEX = /^#[0-9a-f]{6}$/i;
const PAGE_SIZE = 6;
const BLANK: StampDef = {
  id: 0, name: '', category: 'Approval', type: 'text', text: '', textColor: '#4318FF', borderColor: '#4318FF', borderStyle: 'solid',
  font: 'Segoe UI', fontSize: 28, includeName: true, includeDate: true, status: 'Active'
};

interface ApiSummary { totalStamps: number; activeStamps: number; usedThisMonth: number; documentsStamped: number; lastUsedAt: string | null }
interface ApiOptions { categories: string[]; fonts: string[]; fontSizes: number[] }
interface ApiImpression { id: string; number: string; text: string; page: number | null; appliedBy: string; appliedAt: string; status: string }
/** GET stamp-impressions/{id}/verify */
interface ApiSealCheck { id: string; number: string; valid: boolean; status: string; sealIntact: boolean; keyAvailable: boolean; content: string; notes: string[] }
const MAX_IMAGE_KB = 200;

@Component({
  selector: 'sps-signature-stamp',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, SignatureTabs, SignatureExtra, MockDoc, StampView, DocPreview],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../signature-common.css', './stamp.css'],
  templateUrl: './stamp.html'
})
export class StampPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(SignatureStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Signature Engine', link: '/platform-services/signature-engine' },
    { label: 'Stamp' }
  ];
  protected readonly PenLine = PenLine;
  protected readonly Plus = Plus;
  protected readonly Search = Search;
  protected readonly Library = Library;
  protected readonly FileText = FileText;
  protected readonly FilePen = FilePen;
  protected readonly CircleCheck = CircleCheck;
  protected readonly CircleX = CircleX;
  protected readonly EllipsisVertical = EllipsisVertical;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Download = Download;
  protected readonly Maximize = Maximize;
  protected readonly Minimize = Minimize;
  protected readonly ZoomIn = ZoomIn;
  protected readonly BadgeCheck = BadgeCheck;
  protected readonly Stamp = Stamp;
  protected readonly Info = Info;

  private readonly options = signal<ApiOptions | null>(null);
  /** With the category, font and size of the chosen stamp, whatever they are */
  protected readonly categories = computed(() => [...new Set([...(this.options()?.categories ?? STAMP_CATEGORIES), this.draft().category])]);
  protected readonly borderStyles = BORDER_STYLES;
  protected readonly fonts = computed(() => [...new Set([...(this.options()?.fonts ?? FONTS), this.draft().font])]);
  protected readonly fontSizes = computed(() => [...new Set([...(this.options()?.fontSizes ?? FONT_SIZES), this.draft().fontSize])].sort((a, b) => a - b));
  protected readonly signer = this.api ? { name: 'Your name', date: at(new Date().toISOString()) } : SAMPLE_SIGNER;
  protected readonly zooms = [50, 75, 100, 125, 150];
  protected readonly tab = signal('stamp');

  protected readonly stamps = signal<StampDef[]>(this.api ? [] : STAMPS.map((s) => ({ ...s })));

  // ===== Server (api mode) =====
  constructor() {
    if (!this.api) return;
    this.reload();
    this.store.read<ApiOptions>('options', 'stamps/options', (o) => this.options.set(o));
    this.store.readDocuments();
  }
  private readonly summary = signal<ApiSummary | null>(null);
  private reload(): void {
    this.store.read<ApiSummary>('summary', 'stamps/summary', (s) => this.summary.set(s));
    this.store.read<ApiStampRow[]>('stamps', 'stamps', (rows) => {
      this.stamps.set(rows.map(stampFromApi));
      const id = this.selectedId();
      // What is being typed stays; a stamp that is gone gives way to the first one
      if (id !== 0 && (!this.stamps().some((s) => s.id === id) || !this.changed())) this.select(this.stamps().some((s) => s.id === id) ? id : this.stamps()[0]?.id ?? 0);
    });
  }
  /** The stamp in the editor isn't as it is stored */
  protected readonly changed = computed(() => {
    const d = this.draft();
    const plain = (x: StampDef) => JSON.stringify({ ...stampToApi(x), imageData: null });
    return !d.stored || plain(d) !== plain(stampFromApi({ stamp: d.stored })) || (d.type === 'image' && d.image !== this.storedImage());
  });
  private readonly storedImage = signal<string | undefined>(undefined);
  private readImage(id: string | number): void {
    this.store.read<{ stamp: ApiStamp; imageData: string | null }>('image', `stamps/${id}`, (r) => {
      if (this.selectedId() !== id || !r.imageData) return;
      this.storedImage.set(r.imageData);
      this.draft.update((d) => ({ ...d, image: d.image ?? r.imageData! }));
    });
  }
  protected onImage(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (file.type !== 'image/png' || file.size > MAX_IMAGE_KB * 1024) { this.toast.show(`Choose a PNG picture of at most ${MAX_IMAGE_KB} KB`); return; }
    const reader = new FileReader();
    reader.onload = () => this.set('image', reader.result as string);
    reader.readAsDataURL(file);
  }

  // Document to stamp
  protected readonly docId = signal('');
  protected readonly doc = computed(() => this.store.documents().find((d) => d.id === this.docId()) ?? null);
  protected readonly impressions = signal<ApiImpression[]>([]);
  protected readonly isPdf = computed(() => /\.pdf$/i.test(this.doc()?.fileName ?? ''));
  /** With its stamps drawn on it when it is a PDF; the count makes it load again after stamping */
  protected readonly fileFrom = computed(() => (this.isPdf() && this.impressions().length ? `${SIG_API}/stamps/stamped-copy?documentId=${this.docId()}&n=${this.impressions().length}` : ''));
  protected chooseDoc(id: string): void {
    this.docId.set(id);
    this.docPage.set(1);
    this.impressions.set([]);
    this.readImpressions();
  }
  private readImpressions(): void {
    const id = this.docId();
    if (id) this.store.read<ApiImpression[]>('impressions', 'stamp-impressions', (rows) => { if (this.docId() === id) this.impressions.set(rows.filter((r) => r.status !== 'Revoked')); }, { documentId: id });
  }
  protected stampedLine(i: ApiImpression): string {
    return `${i.text} on page ${i.page ?? 1} by ${i.appliedBy}, ${at(i.appliedAt)}`;
  }

  /** Seal check of each stamp on the document, by impression id */
  protected readonly checks = signal<Record<string, string>>({});
  protected verifyImpression(i: ApiImpression): void {
    this.store.read<ApiSealCheck>('verify', `stamp-impressions/${i.id}/verify`, (v) =>
      this.checks.update((all) => ({ ...all, [i.id]: (v.valid ? 'Seal valid' : 'Not valid') + (v.notes.length ? ` – ${v.notes.join('; ')}` : '') })));
  }

  /** The impression being revoked (its reason is asked for in line) */
  protected readonly revokingId = signal('');
  protected readonly revokeReason = signal('');
  protected startRevoke(i: ApiImpression): void {
    this.revokingId.set(this.revokingId() === i.id ? '' : i.id);
    this.revokeReason.set('');
  }
  protected revokeImpression(i: ApiImpression): void {
    const reason = this.revokeReason().trim();
    if (!reason || reason.length > 500) { this.toast.show('Give the reason (at most 500 characters)'); return; }
    this.store.save(this.store.post(`stamp-impressions/${i.id}/revoke`, { reason }), () => { this.revokingId.set(''); this.toast.show(`${i.number} revoked`); }, () => this.readImpressions());
  }

  // ===== KPIs =====
  protected readonly used = signal(STAMP_FIGURES.usedThisMonth);
  protected readonly stamped = signal(STAMP_FIGURES.documentsStamped);
  protected readonly lastUsed = signal(STAMP_FIGURES.lastUsed);
  protected readonly kpis = computed<Kpi[]>(() => this.api ? this.apiKpis() : [
    { label: 'Total Stamps', value: num(this.stamps().length), icon: Stamp, tone: 'purple' },
    { label: 'Active Stamps', value: num(this.stamps().filter((s) => s.status === 'Active').length), icon: CircleCheck, tone: 'green' },
    { label: 'Used (This Month)', value: num(this.used()), icon: PenLine, tone: 'amber' },
    { label: 'Documents Stamped', value: num(this.stamped()), icon: FilePen, tone: 'purple' },
    { label: 'Last Used', value: this.lastUsed(), icon: Calendar, tone: 'blue' }
  ]);

  private apiKpis(): Kpi[] {
    const s = this.summary();
    const of = (n: number | undefined) => (n === undefined ? '–' : num(n));
    return [
      { label: 'Total Stamps', value: of(s?.totalStamps), icon: Stamp, tone: 'purple' },
      { label: 'Active Stamps', value: of(s?.activeStamps), icon: CircleCheck, tone: 'green' },
      { label: 'Used (This Month)', value: of(s?.usedThisMonth), icon: PenLine, tone: 'amber' },
      { label: 'Documents Stamped', value: of(s?.documentsStamped), icon: FilePen, tone: 'purple' },
      { label: 'Last Used', value: at(s?.lastUsedAt) || '–', icon: Calendar, tone: 'blue' }
    ];
  }

  // ===== Library =====
  protected readonly query = signal('');
  protected readonly category = signal('');
  protected readonly page = signal(1);
  protected readonly menuFor = signal<number | string | null>(null);
  /** Delete asks once more (api mode) */
  protected readonly confirmDelete = signal(false);
  protected toggleMenu(id: number | string): void {
    this.menuFor.set(this.menuFor() === id ? null : id);
    this.confirmDelete.set(false);
  }
  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.stamps().filter((s) => (!q || `${s.name} ${s.text} ${s.category}`.toLowerCase().includes(q)) && (!this.category() || s.category === this.category()));
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    const p = Math.min(this.page(), this.pageCount());
    return total ? `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, total)} of ${total}` : 'Showing 0 of 0';
  });
  protected setQuery(v: string): void { this.query.set(v); this.page.set(1); }
  protected setCategory(v: string): void { this.category.set(v); this.page.set(1); }
  protected goPage(p: number): void { this.page.set(Math.min(Math.max(1, p), this.pageCount())); }

  protected exportCsv(): void {
    if (this.api) { const params: Record<string, string> = { search: this.query().trim() }; if (this.category()) params['category'] = this.category(); this.store.download('stamps/export', 'stamps.csv', params); return; }
    downloadCsv('stamp-library', ['Stamp Name', 'Category', 'Type', 'Text', 'Text Color', 'Border Color', 'Border Style', 'Font', 'Font Size', 'Status'],
      this.filtered().map((s) => [s.name, s.category, s.type, s.text, s.textColor, s.borderColor, s.borderStyle, s.font, s.fontSize, s.status]));
  }

  // ===== Editor =====
  protected readonly selectedId = signal<number | string>(this.api ? '' : 2);
  protected readonly draft = signal<StampDef>(this.api ? { ...BLANK } : { ...STAMPS[1]! });
  protected readonly isNew = computed(() => this.draft().id === 0);
  protected readonly tried = signal(false);
  protected readonly errors = computed(() => {
    const d = this.draft();
    return {
      name: !d.name.trim() ? 'Stamp name is required' : '',
      text: d.type === 'text' && !d.text.trim() ? 'Stamp text is required' : '',
      image: this.api && d.type === 'image' && !d.image && d.stored?.stampKind !== 'Image' ? 'An image stamp needs its picture (PNG)' : '',
      textColor: !HEX.test(d.textColor) ? 'Use a hex colour like #0B5ED7' : '',
      borderColor: !HEX.test(d.borderColor) ? 'Use a hex colour like #0B5ED7' : ''
    };
  });
  protected readonly valid = computed(() => Object.values(this.errors()).every((e) => !e));

  protected select(id: number | string): void {
    const s = this.stamps().find((x) => x.id === id);
    if (!s) { if (this.api) this.createNew(); return; }
    this.selectedId.set(id);
    this.draft.set({ ...s });
    this.storedImage.set(undefined);
    if (this.api && s.type === 'image') this.readImage(id);
    this.tried.set(false);
    this.menuFor.set(null);
  }
  protected set<K extends keyof StampDef>(key: K, value: StampDef[K]): void {
    this.draft.update((d) => ({ ...d, [key]: value }));
  }
  /** Keeps the stamp text in step with the name while they match (typing a new name) */
  protected setName(name: string): void {
    this.draft.update((d) => ({ ...d, name, text: d.text === d.name ? name.toUpperCase() : d.text }));
  }
  protected createNew(): void {
    this.selectedId.set(0);
    this.draft.set({ ...BLANK });
    this.tried.set(false);
    this.tab.set('stamp');
  }
  protected save(): void {
    this.tried.set(true);
    if (!this.valid()) { this.toast.show('Please fix the highlighted fields'); return; }
    if (this.api) {
      const body = stampToApi(this.draft());
      const id = this.draft().id;
      this.store.save(id === 0 ? this.store.post<ApiStamp>('stamps', body) : this.store.put<ApiStamp>(`stamps/${id}`, body), (saved) => this.stored(saved, `Stamp ${saved.name} ${id === 0 ? 'created' : 'saved'}`), () => this.reload());
      return;
    }
    const d = { ...this.draft(), name: this.draft().name.trim(), text: this.draft().text.trim() };
    if (d.id === 0) {
      d.id = this.stamps().reduce((m, s) => Math.max(m, Number(s.id)), 0) + 1;
      this.stamps.update((list) => [d, ...list]);
      this.page.set(1);
      this.toast.show(`Stamp ${d.name} created`);
    } else {
      this.stamps.update((list) => list.map((s) => (s.id === d.id ? d : s)));
      this.toast.show(`Stamp ${d.name} saved`);
    }
    this.selectedId.set(d.id);
    this.draft.set(d);
    this.tried.set(false);
  }
  /** The editor shows a stamp that was just saved */
  private stored(s: ApiStamp, did: string): void {
    const def = stampFromApi({ stamp: s, canApply: true, canChange: true });
    this.stamps.update((list) => (list.some((x) => x.id === s.id) ? list.map((x) => (x.id === s.id ? def : x)) : [def, ...list]));
    this.select(s.id);
    this.tried.set(false);
    this.toast.show(did);
  }
  protected cancel(): void {
    if (this.isNew()) { this.draft.set({ ...BLANK }); this.tried.set(false); return; }
    this.select(this.selectedId());
  }
  protected duplicate(id: number | string): void {
    const s = this.stamps().find((x) => x.id === id);
    if (!s) return;
    if (this.api) {
      this.menuFor.set(null);
      const copy = (image?: string) => this.store.save(this.store.post<ApiStamp>('stamps', { ...stampToApi({ ...s, image }), name: `${s.name} COPY` }), (saved) => this.stored(saved, `Duplicated as ${saved.name}`), () => this.reload());
      if (s.type === 'image') this.store.read<{ imageData: string | null }>('copy', `stamps/${id}`, (r) => copy(r.imageData ?? undefined));
      else copy();
      return;
    }
    const copy = { ...s, id: this.stamps().reduce((m, x) => Math.max(m, Number(x.id)), 0) + 1, name: `${s.name} COPY` };
    this.stamps.update((list) => [copy, ...list]);
    this.page.set(1);
    this.select(copy.id);
    this.toast.show(`Duplicated as ${copy.name}`);
  }
  protected toggleStatus(id: number | string): void {
    const s = this.stamps().find((x) => x.id === id);
    if (!s) return;
    const status = s.status === 'Active' ? 'Inactive' : 'Active';
    if (this.api) { this.bulk(s, status === 'Active' ? 'Activate' : 'Deactivate', status === 'Active' ? 'activated' : 'deactivated'); return; }
    this.stamps.update((list) => list.map((x) => (x.id === id ? { ...x, status } : x)));
    if (id === this.selectedId()) this.set('status', status);
    this.menuFor.set(null);
    this.toast.show(`${s.name} ${status === 'Active' ? 'activated' : 'deactivated'}`);
  }
  private bulk(s: StampDef, action: string, did: string): void {
    this.menuFor.set(null);
    this.store.save(this.store.post<{ done: string[]; failed: { error: string }[] }>('stamps/bulk', { ids: [s.id], action }),
      (r) => this.toast.show(r.failed[0]?.error ?? `${s.name} ${did}`), () => this.reload());
  }
  protected remove(id: number | string): void {
    const s = this.stamps().find((x) => x.id === id);
    if (this.api) {
      if (!s) return;
      if (!this.confirmDelete()) { this.confirmDelete.set(true); return; }
      this.bulk(s, 'Delete', 'deleted');
      return;
    }
    this.stamps.update((list) => list.filter((x) => x.id !== id));
    this.menuFor.set(null);
    if (id === this.selectedId()) this.select(this.stamps()[0]?.id ?? 0);
    this.toast.show(`${s?.name} deleted`);
  }

  // ===== Document viewer =====
  protected readonly docPage = signal(1);
  protected readonly docPages = 12;
  protected readonly zoom = signal(100);
  protected readonly fullscreen = signal(false);
  protected zoomIn(): void {
    this.zoom.update((z) => Math.min(150, z + 25));
  }
  protected applyStamp(): void {
    if (this.api) {
      const [d, doc] = [this.draft(), this.doc()];
      if (!doc) { this.toast.show('Choose the document to stamp'); return; }
      if (this.changed()) { this.toast.show('Save the stamp before applying it'); return; }
      if (!(this.docPage() >= 1)) { this.toast.show('Enter the page to stamp'); return; }
      this.store.save(this.store.post('stamps/apply', { stampId: d.id, documentId: doc.id, page: this.docPage() }), () => this.toast.show(`${d.name} applied to ${doc.fileName} (page ${this.docPage()})`),
        () => { this.readImpressions(); this.reload(); });
      return;
    }
    if (!this.valid()) { this.tried.set(true); this.toast.show('Fix the stamp details before applying'); return; }
    this.used.update((n) => n + 1);
    this.stamped.update((n) => n + 1);
    this.lastUsed.set(`Today, ${dateLabel()}`);
    this.toast.show(`${this.draft().name || 'Stamp'} applied to AMC_Agreement.pdf (page ${this.docPage()})`);
  }
  protected download(): void {
    if (this.api) {
      const doc = this.doc();
      if (!doc) { this.toast.show('Choose a document first'); return; }
      if (this.isPdf() && this.impressions().length) this.store.download('stamps/stamped-copy', copyName(doc.fileName, 'stamped'), { documentId: doc.id });
      else this.store.download(`/documents/${doc.id}/download`, doc.fileName);
      return;
    }
    this.toast.show('Downloading AMC_Agreement_stamped.pdf');
  }
}
