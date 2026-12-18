import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  BadgeCheck, Calendar, ChevronLeft, ChevronRight, CircleCheck, CircleX, Download, EllipsisVertical, FilePen, FileText, Library, LucideAngularModule, Maximize,
  Minimize, PenLine, Plus, Search, Stamp, ZoomIn, Info
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, downloadCsv, num } from '../../../kit';
import { MockDoc, SignatureExtra, SignatureTabs, StampView } from '../signature-common';
import { BORDER_STYLES, FONTS, FONT_SIZES, SAMPLE_SIGNER, STAMPS, STAMP_CATEGORIES, STAMP_FIGURES, StampDef } from './stamp.data';

const HEX = /^#[0-9a-f]{6}$/i;
const PAGE_SIZE = 6;
const BLANK: StampDef = {
  id: 0, name: '', category: 'Approval', type: 'text', text: '', textColor: '#4318FF', borderColor: '#4318FF', borderStyle: 'solid',
  font: 'Segoe UI', fontSize: 28, includeName: true, includeDate: true, status: 'Active'
};

@Component({
  selector: 'sps-signature-stamp',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, SignatureTabs, SignatureExtra, MockDoc, StampView],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../signature-common.css', './stamp.css'],
  templateUrl: './stamp.html'
})
export class StampPage {
  private readonly toast = inject(Toast);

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

  protected readonly categories = STAMP_CATEGORIES;
  protected readonly borderStyles = BORDER_STYLES;
  protected readonly fonts = FONTS;
  protected readonly fontSizes = FONT_SIZES;
  protected readonly signer = SAMPLE_SIGNER;
  protected readonly zooms = [50, 75, 100, 125, 150];
  protected readonly tab = signal('stamp');

  protected readonly stamps = signal<StampDef[]>(STAMPS.map((s) => ({ ...s })));

  // ===== KPIs =====
  protected readonly used = signal(STAMP_FIGURES.usedThisMonth);
  protected readonly stamped = signal(STAMP_FIGURES.documentsStamped);
  protected readonly lastUsed = signal(STAMP_FIGURES.lastUsed);
  protected readonly kpis = computed<Kpi[]>(() => [
    { label: 'Total Stamps', value: num(this.stamps().length), icon: Stamp, tone: 'purple' },
    { label: 'Active Stamps', value: num(this.stamps().filter((s) => s.status === 'Active').length), icon: CircleCheck, tone: 'green' },
    { label: 'Used (This Month)', value: num(this.used()), icon: PenLine, tone: 'amber' },
    { label: 'Documents Stamped', value: num(this.stamped()), icon: FilePen, tone: 'purple' },
    { label: 'Last Used', value: this.lastUsed(), icon: Calendar, tone: 'blue' }
  ]);

  // ===== Library =====
  protected readonly query = signal('');
  protected readonly category = signal('');
  protected readonly page = signal(1);
  protected readonly menuFor = signal<number | null>(null);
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
    downloadCsv('stamp-library', ['Stamp Name', 'Category', 'Type', 'Text', 'Text Color', 'Border Color', 'Border Style', 'Font', 'Font Size', 'Status'],
      this.filtered().map((s) => [s.name, s.category, s.type, s.text, s.textColor, s.borderColor, s.borderStyle, s.font, s.fontSize, s.status]));
  }

  // ===== Editor =====
  protected readonly selectedId = signal(2);
  protected readonly draft = signal<StampDef>({ ...STAMPS[1]! });
  protected readonly isNew = computed(() => this.draft().id === 0);
  protected readonly tried = signal(false);
  protected readonly errors = computed(() => {
    const d = this.draft();
    return {
      name: !d.name.trim() ? 'Stamp name is required' : '',
      text: d.type === 'text' && !d.text.trim() ? 'Stamp text is required' : '',
      textColor: !HEX.test(d.textColor) ? 'Use a hex colour like #0B5ED7' : '',
      borderColor: !HEX.test(d.borderColor) ? 'Use a hex colour like #0B5ED7' : ''
    };
  });
  protected readonly valid = computed(() => Object.values(this.errors()).every((e) => !e));

  protected select(id: number): void {
    const s = this.stamps().find((x) => x.id === id);
    if (!s) return;
    this.selectedId.set(id);
    this.draft.set({ ...s });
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
    const d = { ...this.draft(), name: this.draft().name.trim(), text: this.draft().text.trim() };
    if (d.id === 0) {
      d.id = this.stamps().reduce((m, s) => Math.max(m, s.id), 0) + 1;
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
  protected cancel(): void {
    if (this.isNew()) { this.draft.set({ ...BLANK }); this.tried.set(false); return; }
    this.select(this.selectedId());
  }
  protected duplicate(id: number): void {
    const s = this.stamps().find((x) => x.id === id);
    if (!s) return;
    const copy = { ...s, id: this.stamps().reduce((m, x) => Math.max(m, x.id), 0) + 1, name: `${s.name} COPY` };
    this.stamps.update((list) => [copy, ...list]);
    this.page.set(1);
    this.select(copy.id);
    this.toast.show(`Duplicated as ${copy.name}`);
  }
  protected toggleStatus(id: number): void {
    const s = this.stamps().find((x) => x.id === id);
    if (!s) return;
    const status = s.status === 'Active' ? 'Inactive' : 'Active';
    this.stamps.update((list) => list.map((x) => (x.id === id ? { ...x, status } : x)));
    if (id === this.selectedId()) this.set('status', status);
    this.menuFor.set(null);
    this.toast.show(`${s.name} ${status === 'Active' ? 'activated' : 'deactivated'}`);
  }
  protected remove(id: number): void {
    const s = this.stamps().find((x) => x.id === id);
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
    if (!this.valid()) { this.tried.set(true); this.toast.show('Fix the stamp details before applying'); return; }
    this.used.update((n) => n + 1);
    this.stamped.update((n) => n + 1);
    this.lastUsed.set(`Today, ${dateLabel()}`);
    this.toast.show(`${this.draft().name || 'Stamp'} applied to AMC_Agreement.pdf (page ${this.docPage()})`);
  }
  protected download(): void {
    this.toast.show('Downloading AMC_Agreement_stamped.pdf');
  }
}
