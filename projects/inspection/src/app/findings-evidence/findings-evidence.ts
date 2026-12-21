import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule, ChevronLeft, ChevronRight, CircleAlert, Clock, Cloud, Database, Download, Ellipsis, FileText,
  Image, LayoutGrid, List, MapPin, Pencil, Play, Plus, Search, Settings, Share2, SquareCheckBig, Tag, User, Video, X, Camera
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { InspectionApi } from '../shared/inspection-api';
import { InspectionFinding } from '../shared/inspection.models';
import { Pager, downloadCsv, fmtDate, fmtDateTime, isoDay, pillClass } from '../shared/insp-utils';

export type EvKind = 'photo' | 'video';
export interface EvItem { src: string; kind: EvKind; name: string; bytes: number; local: boolean; }

const VIDEO_EXT = /\.(mp4|mov|avi|mkv|webm|m4v)(\?.*)?$/i;

/** Photo vs video from data-URI mime type or file extension. */
export function evidenceKind(src: string): EvKind {
  if (src.startsWith('data:')) return /^data:video\//i.test(src) ? 'video' : 'photo';
  return VIDEO_EXT.test(src) ? 'video' : 'photo';
}

/** Approximate size in bytes: decoded length for data URIs, otherwise a typical size per kind. */
export function evidenceBytes(src: string, kind: EvKind): number {
  // Demo placeholder photos (inline SVG) stand in for real camera shots: spread 5.2-8.4 MB (mean 6.8 MB), stable per image.
  if (kind === 'photo' && src.startsWith('data:image/svg')) {
    let h = 0;
    for (let i = 0; i < src.length; i++) h = (h * 31 + src.charCodeAt(i)) >>> 0;
    return Math.round((5.2 + (h % 33) * 0.1) * 1e6);
  }
  if (src.startsWith('data:')) {
    const body = src.slice(src.indexOf(',') + 1);
    return src.includes(';base64,') ? Math.floor(body.length * 0.75) : decodeURIComponent(body).length;
  }
  return kind === 'video' ? 24_700_000 : 4_100_000;
}

export function fmtSize(bytes: number): string {
  if (bytes >= 1e9) return `${(bytes / 1e9).toFixed(1)} GB`;
  if (bytes >= 1e6) return `${(bytes / 1e6).toFixed(1)} MB`;
  if (bytes >= 1e3) return `${Math.round(bytes / 1e3)} KB`;
  return `${bytes} B`;
}

/** Module severities (Critical/High/Medium/Low) -> display severities. */
export function displaySeverity(s: string | null | undefined): string {
  switch (s) {
    case 'Critical': return 'Critical';
    case 'High': return 'Major';
    case 'Medium': return 'Minor';
    default: return 'Trivial';
  }
}

export function toEvidence(src: string, index: number): EvItem {
  const kind = evidenceKind(src);
  return { src, kind, name: `${kind === 'video' ? 'VID' : 'IMG'}_${String(index + 1).padStart(3, '0')}`, bytes: evidenceBytes(src, kind), local: false };
}

type MainTab = 'list' | 'gallery';
type PanelTab = 'details' | 'evidence' | 'action' | 'history';

/** Inspection Findings - Evidence (Photo/Video). */
@Component({
  selector: 'app-insp-findings-evidence',
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './findings-evidence.html',
  styleUrls: ['../shared/insp-page.css', './findings-evidence.css']
})
export class FindingEvidencePage {
  private readonly api = inject(InspectionApi);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Date range chosen in the header: findings raised in it. */
  private readonly dateScope = inject(DateScopeService);
  readonly icons = {
    ChevronLeft, ChevronRight, CircleAlert, Clock, Cloud, Database, Download, Ellipsis, FileText, Image, LayoutGrid, List, MapPin,
    Pencil, Play, Plus, Search, Settings, Share2, SquareCheckBig, Tag, User, Video, X, Camera
  };
  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;
  readonly fmtSize = fmtSize;
  readonly pillClass = pillClass;
  readonly displaySeverity = displaySeverity;
  readonly severities = ['Critical', 'Major', 'Minor', 'Trivial'];
  readonly statuses = ['Open', 'In Progress', 'Pending Verification', 'Overdue', 'Closed'];
  readonly pageSizes = [8, 10, 20];

  readonly pager = new Pager(8);
  readonly tab = signal<MainTab>('list');
  readonly panelTab = signal<PanelTab>('evidence');
  readonly search = signal('');
  readonly severity = signal('');
  readonly status = signal('');
  readonly page = signal(1);
  readonly size = signal(8);
  readonly selectedId = signal<string | null>(null);
  readonly checked = signal<Set<string>>(new Set());
  readonly panelOpen = signal(true);
  readonly dragOver = signal(false);
  readonly preview = signal<EvItem | null>(null);
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;
  /** Evidence added in this session (local state only). */
  readonly uploads = signal<Record<string, EvItem[]>>({});

  /** Findings at the header's site + their evidence items (stored + local uploads). */
  readonly entries = computed(() =>
    this.api.scopedFindings().map((f) => {
      const items = [...f.evidence.map(toEvidence), ...(this.uploads()[f.id] ?? [])];
      return { f, items, photos: items.filter((i) => i.kind === 'photo').length, videos: items.filter((i) => i.kind === 'video').length };
    })
  );

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const sev = this.severity();
    const st = this.status();
    return this.entries().filter(({ f, items }) => {
      if (!items.length) return false;
      if (sev && displaySeverity(f.severity) !== sev) return false;
      if (st && f.status !== st) return false;
      return !q || [f.findingCode, f.title, f.assetCode, f.assetName, f.inspectionCode].some((v) => (v ?? '').toLowerCase().includes(q));
    });
  });

  readonly rows = computed(() => {
    const all = this.filtered();
    this.pager.page = Math.min(this.page(), this.pager.pages(all.length));
    return this.pager.slice(all);
  });

  readonly gallery = computed(() => this.filtered().flatMap((e) => e.items.map((item) => ({ item, f: e.f }))));

  readonly kpis = computed(() => {
    const all = this.entries();
    const items = all.flatMap((e) => e.items);
    const bytes = items.reduce((s, i) => s + i.bytes, 0);
    const withEv = all.filter((e) => e.items.length).length;
    return {
      total: all.length,
      withEv,
      pct: all.length ? Math.round((withEv / all.length) * 1000) / 10 : 0,
      photos: items.filter((i) => i.kind === 'photo').length,
      videos: items.filter((i) => i.kind === 'video').length,
      avg: items.length ? bytes / items.length : 0,
      bytes
    };
  });

  readonly selected = computed(() => this.entries().find((e) => e.f.id === this.selectedId()) ?? null);
  readonly selectedInfo = computed(() => {
    const s = this.selected();
    if (!s) return null;
    const ph = s.items.filter((i) => i.kind === 'photo');
    const vi = s.items.filter((i) => i.kind === 'video');
    const sum = (a: EvItem[]) => a.reduce((t, i) => t + i.bytes, 0);
    return { photos: ph.length, videos: vi.length, photoSize: fmtSize(sum(ph)), videoSize: fmtSize(sum(vi)) };
  });

  constructor() {
    this.api.findings.load();
    // a new header site starts on page 1 with no finding selected
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.selectedId.set(null);
      });
    });
  }

  select(id: string): void {
    this.selectedId.set(id);
    this.panelOpen.set(true);
  }

  isSelected(id: string): boolean {
    return (this.selectedId() ?? this.rows()[0]?.f.id) === id;
  }

  setFilter(kind: 'search' | 'severity' | 'status', v: string): void {
    this[kind].set(v);
    this.page.set(1);
  }

  setSize(n: number | string): void {
    this.size.set(+n);
    this.pager.size = +n;
    this.page.set(1);
  }

  pageCount(): number {
    return this.pager.pages(this.filtered().length);
  }

  goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  pageButtons(): (number | null)[] {
    const n = this.pageCount();
    const cur = this.page();
    if (n <= 6) return Array.from({ length: n }, (_, i) => i + 1);
    const start = Math.max(1, Math.min(cur - 2, n - 5));
    const mid = Array.from({ length: Math.min(5, n - 1) }, (_, i) => start + i).filter((p) => p < n);
    return [...mid, ...(mid[mid.length - 1]! < n - 1 ? [null] : []), n];
  }

  toggleCheck(id: string): void {
    this.checked.update((s) => {
      const c = new Set(s);
      c.has(id) ? c.delete(id) : c.add(id);
      return c;
    });
  }

  toggleAll(on: boolean): void {
    this.checked.set(on ? new Set(this.rows().map((r) => r.f.id)) : new Set());
  }

  allChecked(): boolean {
    return this.rows().length > 0 && this.rows().every((r) => this.checked().has(r.f.id));
  }

  duration(i: EvItem): string {
    return i.kind === 'video' ? '00:18' : '';
  }

  addFiles(files: FileList | File[] | null, id?: string): void {
    const target = id ?? this.selected()?.f.id ?? this.rows()[0]?.f.id;
    if (!files || !target) return this.flash('Select a finding first.');
    const added: EvItem[] = [];
    for (const file of Array.from(files)) {
      const kind: EvKind = file.type.startsWith('video/') ? 'video' : file.type.startsWith('image/') ? 'photo' : (null as never);
      if (!kind) continue;
      if (file.size > 100 * 1024 * 1024) { this.flash(`${file.name} exceeds 100 MB.`); continue; }
      added.push({ src: URL.createObjectURL(file), kind, name: file.name, bytes: file.size, local: true });
    }
    if (!added.length) return;
    this.selectedId.set(target);
    this.uploads.update((u) => ({ ...u, [target]: [...(u[target] ?? []), ...added] }));
    this.flash(`${added.length} file(s) added.`);
  }

  onDrop(ev: DragEvent): void {
    ev.preventDefault();
    this.dragOver.set(false);
    this.addFiles(ev.dataTransfer?.files ?? null);
  }

  onDragOver(ev: DragEvent): void {
    ev.preventDefault();
    this.dragOver.set(true);
  }

  removeLocal(f: InspectionFinding, item: EvItem): void {
    this.uploads.update((u) => ({ ...u, [f.id]: (u[f.id] ?? []).filter((i) => i !== item) }));
  }

  export(): void {
    const rows = this.filtered().map(({ f, photos, videos }) => ({
      'Finding ID': f.findingCode, Inspection: f.inspectionCode, Finding: f.title, Severity: displaySeverity(f.severity),
      Photos: photos, Videos: videos, Status: f.status ?? ''
    }));
    if (!rows.length) return this.flash('No evidence to export.');
    downloadCsv(`finding-evidence-${isoDay(new Date())}.csv`, rows);
  }

  share(): void {
    navigator.clipboard?.writeText(location.href).then(
      () => this.flash('Link copied to clipboard.'),
      () => this.flash('Unable to copy link.')
    );
  }

  flash(message: string): void {
    this.toast.set(message);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 3000);
  }
}
