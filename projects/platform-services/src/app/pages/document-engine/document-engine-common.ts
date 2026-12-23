import { HttpClient } from '@angular/common/http';
import { isMockMode, mockOnly, sampleDMY } from 'shared-ui';
import { Component, EventEmitter, Injectable, Input, Output, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable, forkJoin } from 'rxjs';
import { Archive, FolderOpen, History, Layers, Link, ListChecks, LucideAngularModule, LucideIconData, Settings, Users } from 'lucide-angular';
import { Toast, dateTimeLabel, num } from '../../kit';
import { platformApi, platformError } from '../../shared/platform-api';
import {
  ApiAudit, ApiField, ApiIndex, ApiRetention, ApiRetentionRun, ApiRetentionSummary, ApiSettings, NO_SETTINGS, actionLabel, fieldFromApi, retentionFromApi,
  settingsFromApi, settingsToApi, stampOf
} from './document-engine-api';

/* ===== Tab bar shared by every Document Engine page ===== */

export type DocTabKey = 'storage' | 'metadata' | 'versions' | 'access' | 'retention' | 'audit' | 'links' | 'settings';
/** Tabs that are not menu pages and switch content in-page */
export type DocExtraView = 'metadata' | 'retention' | 'audit' | 'settings';
/** What a page shows: its own design ('main') or one of the in-page tabs */
export type DocView = 'main' | DocExtraView;

interface DocTab {
  key: DocTabKey;
  label: string;
  icon: LucideIconData;
  /** Sibling menu page; tabs without a route switch content in-page */
  route?: string;
}

const BASE = '/platform-services/document-engine/';

export const DOC_TABS: DocTab[] = [
  { key: 'storage', label: 'Document Storage', icon: FolderOpen, route: BASE + 'document-storage' },
  { key: 'metadata', label: 'Metadata & Indexing', icon: ListChecks },
  { key: 'versions', label: 'Version Control', icon: Layers, route: BASE + 'version-control' },
  { key: 'access', label: 'Access & Permissions', icon: Users, route: BASE + 'access-control' },
  { key: 'retention', label: 'Retention & Archival', icon: Archive },
  { key: 'audit', label: 'Audit Trail', icon: History },
  { key: 'links', label: 'Link to Records', icon: Link, route: BASE + 'link-to-records' },
  { key: 'settings', label: 'Settings', icon: Settings }
];

export const DOC_CRUMBS = (page: string) => [
  { label: 'Shared Platform Services', link: '/platform-services' },
  { label: 'Document Engine', link: '/platform-services/document-engine' },
  { label: page }
];

@Component({
  selector: 'sps-doc-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './document-engine-common.css'],
  template: `
    <nav class="doc-tabs" aria-label="Document Engine">
      @for (t of tabs; track t.key) {
        @if (t.route && t.key !== page) {
          <a class="doc-tab" [routerLink]="t.route"><lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}</a>
        } @else {
          <button type="button" class="doc-tab" [class.active]="isActive(t.key)" [attr.aria-current]="isActive(t.key) ? 'page' : null"
            (click)="viewChange.emit(t.key === page ? 'main' : asExtra(t.key))">
            <lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}
          </button>
        }
      }
    </nav>
  `
})
export class DocEngineTabs {
  /** The menu page hosting the bar */
  @Input({ required: true }) page: DocTabKey = 'storage';
  @Input() view: DocView = 'main';
  @Output() viewChange = new EventEmitter<DocView>();
  protected readonly tabs = DOC_TABS;

  protected isActive(key: DocTabKey): boolean {
    return this.view === 'main' ? key === this.page : key === this.view;
  }

  protected asExtra(key: DocTabKey): DocExtraView {
    return key as DocExtraView;
  }
}

/* ===== File helpers ===== */

export type FileKind = 'pdf' | 'doc' | 'xls' | 'ppt' | 'img' | 'other';

export function fileExt(name: string): string {
  const i = name.lastIndexOf('.');
  return i > 0 ? name.slice(i + 1).toUpperCase() : 'FILE';
}

export function fileKind(name: string): FileKind {
  const ext = fileExt(name);
  if (ext === 'PDF') return 'pdf';
  if (['DOC', 'DOCX', 'TXT', 'RTF'].includes(ext)) return 'doc';
  if (['XLS', 'XLSX', 'CSV'].includes(ext)) return 'xls';
  if (['PPT', 'PPTX'].includes(ext)) return 'ppt';
  if (['JPG', 'JPEG', 'PNG', 'GIF', 'SVG', 'WEBP'].includes(ext)) return 'img';
  return 'other';
}

/** Short badge text for the file icon */
export function fileBadge(name: string): string {
  return { pdf: 'PDF', doc: 'W', xls: 'X', ppt: 'P', img: 'JPG', other: fileExt(name).slice(0, 3) }[fileKind(name)];
}

/** 2936013 → "2.8 MB" */
export function fileSize(bytes: number): string {
  if (bytes >= 1024 * 1024 * 1024) return `${(bytes / 1024 ** 3).toFixed(1)} GB`;
  if (bytes >= 1024 * 1024) return `${(bytes / 1024 ** 2).toFixed(1)} MB`;
  if (bytes >= 1024) return `${Math.round(bytes / 1024)} KB`;
  return `${bytes} B`;
}

/** "2.8 MB" → bytes (for sorting) */
export function parseSize(label: string): number {
  const m = /([\d.]+)\s*(B|KB|MB|GB)/i.exec(label);
  if (!m) return 0;
  const mult = { B: 1, KB: 1024, MB: 1024 ** 2, GB: 1024 ** 3 }[m[2].toUpperCase() as 'B' | 'KB' | 'MB' | 'GB'];
  return Number(m[1]) * mult;
}

/** "20 Nov 2026 10:24" → Date (for sorting) */
export function parseDateTime(label: string): number {
  const t = Date.parse(label.replace(/^(\d{2}) (\w{3}) (\d{4})/, '$2 $1, $3'));
  return Number.isNaN(t) ? 0 : t;
}

/** Same format as the designs: "20 Nov 2026 10:24" */
export function stamp(d = new Date()): string {
  return dateTimeLabel(d).replace(',', '');
}

/* ===== Engine-wide state (survives switching between the engine pages) ===== */

export interface AuditEntry {
  id: number | string;
  time: string;
  user: string;
  action: string;
  document: string;
  details: string;
}

export interface MetaField {
  /** Id on the server (api mode) */
  id?: string;
  name: string;
  type: 'Text' | 'Number' | 'Date' | 'List' | 'Boolean';
  required: boolean;
  indexed: boolean;
  modules: string;
}

export interface RetentionPolicy {
  /** Id on the server (api mode) */
  id?: string;
  name: string;
  docType: string;
  years: number;
  after: 'Archive' | 'Delete' | 'Review';
  legalHold: boolean;
  status: 'Active' | 'Draft';
}

export interface DocSettings {
  provider: string;
  maxSizeMb: number;
  fileTypes: string[];
  versioning: boolean;
  approvalForVersions: boolean;
  virusScan: boolean;
  ocr: boolean;
  defaultRetention: string;
}

export const ALL_FILE_TYPES = ['PDF', 'DOCX', 'XLSX', 'PPTX', 'JPG', 'PNG', 'CSV', 'TXT', 'DWG', 'ZIP'];
export const CURRENT_USER = 'Demo Admin';

export const SEED_AUDIT: AuditEntry[] = mockOnly<AuditEntry[]>(() => [
  { id: 12, time: `${sampleDMY(0)} 16:42`, user: 'Admin', action: 'Downloaded', document: 'HR_Policy_v2.0.pdf', details: 'Document Storage · 10.20.4.18' },
  { id: 11, time: `${sampleDMY(0)} 11:05`, user: 'Ananya Rao', action: 'Permission Changed', document: 'Maintenance (folder)', details: 'Document Managers · Upload enabled' },
  { id: 10, time: `${sampleDMY(-1)} 15:31`, user: 'Aarav Mehta', action: 'Linked', document: 'Warranty_Certificate.pdf', details: 'AST-0002 Generator' },
  { id: 9, time: `${sampleDMY(-2)} 09:18`, user: 'Isha Verma', action: 'Viewed', document: 'Safety_Induction.pptx', details: 'People360 · Training' },
  { id: 8, time: `${sampleDMY(-3)} 17:02`, user: 'Rohan Desai', action: 'Archived', document: 'Old_Fire_Plan_2023.pdf', details: 'Retention policy: Safety Records' },
  { id: 7, time: `${sampleDMY(-7)} 10:24`, user: 'Admin', action: 'New Version', document: 'HR_Policy_v2.0.pdf', details: 'v1.3 → v2.0 approved' },
  { id: 6, time: `${sampleDMY(-8)} 16:03`, user: 'Aarav Mehta', action: 'Uploaded', document: 'Maintenance_SOP.docx', details: 'Organization Documents / SOPs' },
  { id: 5, time: `${sampleDMY(-9)} 11:27`, user: 'Ananya Rao', action: 'Uploaded', document: 'Asset_Register_Template.xlsx', details: 'Asset360 / Assets' },
  { id: 4, time: `${sampleDMY(-10)} 15:40`, user: 'Isha Verma', action: 'Uploaded', document: 'Safety_Induction.pptx', details: 'People360 / Employees' },
  { id: 3, time: `${sampleDMY(-12)} 09:12`, user: 'Rohan Desai', action: 'Uploaded', document: 'Compliance_Certificate.pdf', details: 'Compliance & Certificates' },
  { id: 2, time: `${sampleDMY(-15)} 13:50`, user: 'Admin', action: 'Deleted', document: 'Draft_Notice.docx', details: 'Shared' },
  { id: 1, time: `${sampleDMY(-17)} 08:30`, user: 'Admin', action: 'Policy Created', document: 'HR Documents Access', details: 'Applies to HR Team' }
], []);

export const SEED_META_FIELDS: MetaField[] = [
  { name: 'Document Title', type: 'Text', required: true, indexed: true, modules: 'All' },
  { name: 'Document Type', type: 'List', required: true, indexed: true, modules: 'All' },
  { name: 'Department', type: 'List', required: true, indexed: true, modules: 'All' },
  { name: 'Asset Number', type: 'Text', required: false, indexed: true, modules: 'Asset360, Maintenance' },
  { name: 'Effective Date', type: 'Date', required: false, indexed: true, modules: 'Policies, SOPs' },
  { name: 'Expiry Date', type: 'Date', required: false, indexed: false, modules: 'Compliance' },
  { name: 'Confidential', type: 'Boolean', required: false, indexed: false, modules: 'HR, Finance' },
  { name: 'Contract Value', type: 'Number', required: false, indexed: false, modules: 'Projects, Financial' }
];

export const SEED_RETENTION: RetentionPolicy[] = mockOnly<RetentionPolicy[]>(() => [
  { name: 'HR Records', docType: 'Policy', years: 7, after: 'Archive', legalHold: false, status: 'Active' },
  { name: 'Maintenance Records', docType: 'Work Order', years: 5, after: 'Archive', legalHold: false, status: 'Active' },
  { name: 'Compliance Certificates', docType: 'Certificate', years: 10, after: 'Review', legalHold: true, status: 'Active' },
  { name: 'Visitor Logs', docType: 'Log', years: 2, after: 'Delete', legalHold: false, status: 'Active' },
  { name: 'Financial Statements', docType: 'Report', years: 10, after: 'Archive', legalHold: true, status: 'Active' },
  { name: 'Safety Records', docType: 'Training', years: 3, after: 'Archive', legalHold: false, status: 'Active' },
  { name: 'Project Drawings', docType: 'Drawing', years: 15, after: 'Review', legalHold: false, status: 'Active' },
  { name: 'Temporary Uploads', docType: 'Any', years: 1, after: 'Delete', legalHold: false, status: 'Active' }
], []);

export const SEED_SETTINGS: DocSettings = {
  provider: 'Azure Blob Storage (National North)',
  maxSizeMb: 100,
  fileTypes: ['PDF', 'DOCX', 'XLSX', 'PPTX', 'JPG', 'PNG', 'CSV'],
  versioning: true,
  approvalForVersions: true,
  virusScan: true,
  ocr: true,
  defaultRetention: '7 years'
};

export const DOC_API = platformApi('document-engine');

/**
 * What every Document Engine page shares: the in-page tabs, and reading from and saving to the server. Mock mode: sample
 * data the pages change themselves, kept for the session. Api mode: read from the server; every change goes there and what
 * it touches is read again.
 */
@Injectable({ providedIn: 'root' })
export class DocEngineStore {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  readonly api = !isMockMode();

  readonly audit = signal<AuditEntry[]>(this.api ? [] : SEED_AUDIT);
  /** There are older audit events than the ones read */
  readonly auditLimited = signal(false);
  readonly metaFields = signal<MetaField[]>(this.api ? [] : SEED_META_FIELDS.map((f) => ({ ...f })));
  readonly retention = signal<RetentionPolicy[]>(this.api ? [] : SEED_RETENTION.map((p) => ({ ...p })));
  readonly settings = signal<DocSettings>(this.api ? NO_SETTINGS : { ...SEED_SETTINGS, fileTypes: [...SEED_SETTINGS.fileTypes] });
  /** Last full re-index (Metadata & Indexing tab) */
  readonly indexed = signal(this.api ? { done: 0, total: 0, at: '–' } : { done: 12410, total: 12680, at: `${sampleDMY(0)} 02:00` });
  readonly retentionFigures = signal<ApiRetentionSummary | null>(null);
  /** The server's settings with what it allows (api mode) */
  readonly limits = signal<ApiSettings | null>(null);

  // ---------- server ----------

  readonly saving = signal(false);
  private readonly reading = signal<Record<string, number>>({});
  private readonly errors = signal<Record<string, string>>({});
  private reads = 0;

  readonly busy = (key: string): boolean => !!this.reading()[key];

  /** Text of an empty table: `none` once the server has answered */
  emptyText(key: string, none: string): string {
    return this.busy(key) ? 'Loading…' : this.errors()[key] ?? none;
  }

  /** Reads something; a later read of the same `key` replaces this one */
  read<T>(key: string, call: Observable<T>, ok: (value: T) => void): void {
    if (!this.api || typeof window === 'undefined') return;
    const mine = ++this.reads;
    this.reading.update((r) => ({ ...r, [key]: mine }));
    this.errors.update(({ [key]: _, ...rest }) => rest);
    const last = () => this.reading()[key] === mine;
    const done = () => this.reading.update((r) => ({ ...r, [key]: 0 }));
    call.subscribe({
      next: (value) => { if (last()) { done(); ok(value); } },
      error: (e) => { if (last()) { done(); this.errors.update((all) => ({ ...all, [key]: platformError(e) })); this.toast.show(platformError(e)); } }
    });
  }

  /** One change at a time. `ok` runs when it was saved; `again` (reading what it touches) also after a refusal. */
  save<T>(call: Observable<T>, ok: (value: T) => void, again?: () => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); again?.(); return; }
    this.saving.set(true);
    call.subscribe({
      next: (value) => { this.saving.set(false); ok(value); again?.(); },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); again?.(); }
    });
  }

  /** Reads what a tab shows */
  openTab(view: DocView): void {
    const get = <T>(path: string) => this.http.get<T>(`${DOC_API}/${path}`);
    if (view === 'metadata') {
      this.readFields();
      this.read('index', get<ApiIndex>('metadata/index'), (i) => this.indexed.set({ done: i.indexed, total: i.total, at: stampOf(i.lastIndexedAt) }));
    } else if (view === 'retention') {
      this.readSettings();
      this.read('retention', forkJoin([get<ApiRetention[]>('retention'), get<ApiRetentionSummary>('retention/summary')]), ([rows, figures]) => {
        this.retention.set(rows.map(retentionFromApi));
        this.retentionFigures.set(figures);
      });
    } else if (view === 'audit') {
      this.read('audit', get<ApiAudit>('audit'), (a) => {
        this.audit.set(a.items.map((r) => ({ id: r.id, time: stampOf(r.at), user: r.by, action: actionLabel(r.action), document: r.subject, details: r.detail ?? r.documentCode ?? '' })));
        this.auditLimited.set(a.limited);
      });
    } else if (view === 'settings') this.readSettings();
  }

  readFields(): void {
    this.read('fields', this.http.get<ApiField[]>(`${DOC_API}/metadata/fields`), (rows) => this.metaFields.set(rows.map(fieldFromApi)));
  }

  readSettings(): void {
    this.read('settings', this.http.get<ApiSettings>(`${DOC_API}/settings`), (s) => this.takeSettings(s));
  }

  private takeSettings(s: ApiSettings): void {
    this.limits.set(s);
    this.settings.set(settingsFromApi(s));
  }

  saveSettings(s: DocSettings, ok: () => void): void {
    this.save(this.http.put<ApiSettings>(`${DOC_API}/settings`, settingsToApi(s)), (saved) => { this.takeSettings(saved); ok(); });
  }

  addField(f: MetaField, ok: () => void): void {
    this.save(this.http.post(`${DOC_API}/metadata/fields`, { name: f.name, type: f.type, required: f.required, indexed: f.indexed, usedIn: f.modules }), ok, () => this.openTab('metadata'));
  }

  changeField(f: MetaField, change: { required?: boolean; indexed?: boolean }, after: () => void): void {
    this.save(this.http.put<ApiField>(`${DOC_API}/metadata/fields/${f.id}`, change),
      (saved) => this.metaFields.update((rows) => rows.map((x) => (x.id === saved.id ? fieldFromApi(saved) : x))), () => { after(); this.openTab('metadata'); });
  }

  removeField(f: MetaField, ok: () => void): void {
    this.save(this.http.delete(`${DOC_API}/metadata/fields/${f.id}`), ok, () => this.openTab('metadata'));
  }

  reindex(ok: (text: string) => void): void {
    this.save(this.http.post<ApiIndex>(`${DOC_API}/metadata/index`, {}), (i) => ok(`${num(i.indexed)} documents indexed`), () => this.openTab('metadata'));
  }

  addRetention(p: RetentionPolicy, ok: () => void): void {
    this.save(this.http.post(`${DOC_API}/retention`, { name: p.name, documentType: p.docType, years: p.years, after: p.after, legalHold: p.legalHold }), ok, () => this.openTab('retention'));
  }

  changeRetention(p: RetentionPolicy, change: { legalHold?: boolean }, after: () => void): void {
    this.save(this.http.put<ApiRetention>(`${DOC_API}/retention/${p.id}`, change),
      (saved) => this.retention.update((rows) => rows.map((x) => (x.id === saved.id ? retentionFromApi(saved) : x))), () => { after(); this.openTab('retention'); });
  }

  removeRetention(p: RetentionPolicy, ok: () => void): void {
    this.save(this.http.delete(`${DOC_API}/retention/${p.id}`), ok, () => this.openTab('retention'));
  }

  runRetention(ok: (text: string) => void): void {
    this.save(this.http.post<ApiRetentionRun>(`${DOC_API}/retention/run`, {}), (r) =>
      ok(`${r.archived} archived, ${r.deleted} deleted, ${r.reviews} marked for review${r.skipped ? `, ${r.skipped} skipped` : ''}${r.problems.length ? ` – ${r.problems[0]}` : ''}`),
    () => this.openTab('retention'));
  }

  /** Saves files on the user's computer: one as it is, several as a ZIP */
  download(files: { id: string; name: string; version?: number }[], ok: (text: string) => void): void {
    const one = files.length === 1 ? files[0] : null;
    const call = one
      ? this.http.get(`${DOC_API}/documents/${one.id}/download`, { params: one.version ? { version: one.version } : {}, responseType: 'blob' })
      : this.http.post(`${DOC_API}/documents/zip`, { ids: files.map((f) => f.id) }, { responseType: 'blob' });
    call.subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = one ? one.name : 'documents.zip';
        a.click();
        URL.revokeObjectURL(url);
        ok(one ? `${one.name} downloaded` : `${files.length} documents downloaded as ZIP`);
      },
      error: (e) => this.failBlob(e)
    });
  }

  /** A refused download answers its reason as a blob */
  private failBlob(e: { error?: unknown }): void {
    if (!(e.error instanceof Blob)) { this.toast.show(platformError(e)); return; }
    e.error.text().then((text) => {
      let message = '';
      try { message = JSON.parse(text).message ?? ''; } catch { /* not a JSON answer */ }
      this.toast.show(message || platformError(e));
    });
  }

  // ---------- mock ----------

  /** Records an action in the Audit Trail (the server does it itself) */
  log(action: string, document: string, details: string): void {
    if (this.api) return;
    this.audit.update((rows) => [
      { id: Number(rows[0]?.id ?? 0) + 1, time: stamp(), user: CURRENT_USER, action, document, details },
      ...rows
    ]);
  }
}

/** "HR_Policy_v2.0.pdf" → "HR Policy v2.0" (heading of the mock preview page) */
export function docTitle(name: string): string {
  const i = name.lastIndexOf('.');
  return (i > 0 ? name.slice(0, i) : name).split('_').join(' ');
}
