import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule, ChevronLeft, ChevronRight, CircleAlert, Clock, Cloud, Database, Download, Ellipsis, FileText,
  Image, LayoutGrid, List, MapPin, Pencil, Play, Plus, Search, Settings, Share2, SquareCheckBig, Tag, User, Video, X, Camera
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { FindingScreenApi, InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { FindingEvidence, InspectionFinding } from '../shared/inspection.models';
import { findingHistory } from '../findings/finding-history';
import { Pager, downloadCsv, fmtDate, fmtDateTime, isoDay, pillClass } from '../shared/insp-utils';

export type EvKind = 'photo' | 'video';
export interface EvItem { src: string; kind: EvKind; name: string; bytes: number; ev: FindingEvidence; }

const VIDEO_EXT = /\.(mp4|mov|avi|mkv|webm|m4v)(\?.*)?$/i;
const DEFAULT_EXT = ['.jpg', '.jpeg', '.png', '.webp', '.mp4', '.mov'];
const DEFAULT_MAX = 100 * 1024 * 1024;
const PER_REQUEST = 10;

/** Photo vs video from data-URI mime type or file extension. */
export function evidenceKind(src: string): EvKind {
  if (src.startsWith('data:')) return /^data:video\//i.test(src) ? 'video' : 'photo';
  return VIDEO_EXT.test(src) ? 'video' : 'photo';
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
    case 'Major': case 'High': return 'Major';
    case 'Minor': case 'Medium': return 'Minor';
    default: return 'Trivial';
  }
}

/** One server evidence item (GET /{id}/evidence shape, also on the finding as `evidenceItems`). */
export function toEvidence(ev: FindingEvidence): EvItem {
  const kind: EvKind = ev.mediaType === 'Video' ? 'video' : ev.mediaType === 'Photo' ? 'photo' : evidenceKind(ev.url || ev.fileName);
  return { src: ev.url, kind, name: ev.caption || ev.fileName, bytes: ev.sizeBytes ?? 0, ev };
}

/** Evidence of a finding: the server list, or (older records) the stored file names. */
export function evidenceOf(f: InspectionFinding): EvItem[] {
  if (f.evidenceItems) return f.evidenceItems.map(toEvidence);
  return (f.evidence ?? []).map((name) =>
    toEvidence({
      evidenceId: name, fileName: name, url: name, mediaType: evidenceKind(name) === 'video' ? 'Video' : 'Photo', contentType: '', sizeBytes: 0,
      stage: 'Finding', capturedAt: f.createdAt, capturedBy: f.owner, captureDevice: '', location: f.location || f.assetName, caption: '',
      uploadedAt: f.createdAt, uploadedBy: ''
    })
  );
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
  private readonly screen = inject(FindingScreenApi);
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
  /** Evidence item shown in Evidence Information (last clicked, else the first). */
  readonly currentId = signal<string | null>(null);
  readonly uploading = signal(false);
  readonly savingEv = signal(false);
  caption = '';
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;
  /** Findings at the header's site + their evidence items (from the server). */
  readonly entries = computed(() =>
    this.api.scopedFindings().map((f) => {
      const items = evidenceOf(f);
      return { f, items, photos: items.filter((i) => i.kind === 'photo').length, videos: items.filter((i) => i.kind === 'video').length };
    })
  );

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const sev = this.severity();
    const st = this.status();
    return this.entries().filter(({ f, items }) => {
      if (!items.length) return false;
      if (sev && displaySeverity(f.severityLevel || f.severity) !== sev) return false;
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
    // Server tiles (GET /summary) while the header is unscoped; otherwise count the scoped list.
    const server = this.screen.summary()?.evidence;
    if (server) {
      return {
        total: server.totalFindings, withEv: server.withEvidence, pct: server.withEvidencePercent, photos: server.photos, videos: server.videos,
        avg: server.averageFileBytes, bytes: server.totalBytes
      };
    }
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
  /** The finding shown in the panel (selected, else the first one). */
  readonly shown = computed(() => this.selected() ?? this.entries()[0] ?? null);
  readonly current = computed(() => {
    const items = this.shown()?.items ?? [];
    return items.find((i) => i.ev.evidenceId === this.currentId()) ?? items[0] ?? null;
  });
  /** GET /{id}/history for the History tab. */
  readonly history = findingHistory(() => this.shown()?.f ?? null, (m) => this.flash(m)).entries;
  readonly allowed = computed(() => this.screen.options()?.evidenceExtensions?.length ? this.screen.options()!.evidenceExtensions : DEFAULT_EXT);
  readonly selectedInfo = computed(() => {
    const s = this.shown();
    if (!s) return null;
    const ph = s.items.filter((i) => i.kind === 'photo');
    const vi = s.items.filter((i) => i.kind === 'video');
    const sum = (a: EvItem[]) => a.reduce((t, i) => t + i.bytes, 0);
    return { photos: ph.length, videos: vi.length, photoSize: fmtSize(sum(ph)), videoSize: fmtSize(sum(vi)) };
  });

  constructor() {
    this.api.findings.load();
    this.screen.loadSummary();
    this.screen.loadOptions();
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

  /** Thumbnail click: show it in Evidence Information and open the preview. */
  open(i: EvItem): void {
    this.currentId.set(i.ev.evidenceId);
    this.caption = i.ev.caption ?? '';
    this.preview.set(i);
  }

  /** Older file-name-only evidence has no stored item: it can be deleted but not edited. */
  editable(i: EvItem): boolean {
    return !!i.ev.uploadedBy || i.ev.sizeBytes > 0 || i.ev.url !== i.ev.evidenceId;
  }

  /** Multipart POST /{id}/evidence (10 files per call; types and size from GET /form-options). */
  addFiles(files: FileList | File[] | null, id?: string): void {
    const target = id ?? this.shown()?.f.id ?? this.rows()[0]?.f.id;
    if (!files || !target) return this.flash('Select a finding first.');
    const max = this.screen.options()?.maxEvidenceBytes || DEFAULT_MAX;
    const allowed = this.allowed().map((e) => e.toLowerCase());
    const ok: File[] = [];
    for (const file of Array.from(files)) {
      const ext = file.name.slice(file.name.lastIndexOf('.')).toLowerCase();
      if (!allowed.includes(ext)) { this.flash(`${file.name}: only ${allowed.join(', ')} files are accepted.`); continue; }
      if (file.size > max) { this.flash(`${file.name} exceeds ${fmtSize(max)}.`); continue; }
      ok.push(file);
    }
    if (!ok.length) return;
    this.selectedId.set(target);
    this.uploading.set(true);
    const info = { stage: 'Finding', captureDevice: 'Web', capturedBy: this.screen.currentUser() };
    let left = Math.ceil(ok.length / PER_REQUEST);
    let failed = false;
    for (let i = 0; i < ok.length; i += PER_REQUEST) {
      this.screen.uploadEvidence(target, ok.slice(i, i + PER_REQUEST), info).subscribe({
        next: () => {
          if (--left === 0) {
            this.uploading.set(false);
            if (!failed) this.flash(`${ok.length} file(s) uploaded.`);
          }
        },
        error: (e) => {
          failed = true;
          if (--left === 0) this.uploading.set(false);
          this.flash(apiErrorMessage(e));
        }
      });
    }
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

  /** PUT /{id}/evidence/{evidenceId}: caption edit from the preview. */
  saveCaption(f: InspectionFinding, item: EvItem): void {
    this.savingEv.set(true);
    this.screen.updateEvidence(f.id, item.ev.evidenceId, { caption: this.caption.trim() }).subscribe({
      next: () => {
        this.savingEv.set(false);
        this.preview.set(null);
        this.flash('Evidence updated.');
      },
      error: (e) => {
        this.savingEv.set(false);
        this.flash(apiErrorMessage(e));
      }
    });
  }

  /** DELETE /{id}/evidence/{evidenceId} */
  removeEvidence(f: InspectionFinding, item: EvItem): void {
    this.savingEv.set(true);
    this.screen.deleteEvidence(f.id, item.ev.evidenceId).subscribe({
      next: () => {
        this.savingEv.set(false);
        this.preview.set(null);
        this.currentId.set(null);
        this.flash(`${item.ev.fileName} removed.`);
      },
      error: (e) => {
        this.savingEv.set(false);
        this.flash(apiErrorMessage(e));
      }
    });
  }

  showSettings(): void {
    const max = this.screen.options()?.maxEvidenceBytes || DEFAULT_MAX;
    this.flash(`Accepted files: ${this.allowed().join(', ')} up to ${fmtSize(max)} each.`);
  }

  export(): void {
    const rows = this.filtered().map(({ f, photos, videos }) => ({
      'Finding ID': f.findingCode, Inspection: f.inspectionCode, Finding: f.title, Severity: displaySeverity(f.severityLevel || f.severity),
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
