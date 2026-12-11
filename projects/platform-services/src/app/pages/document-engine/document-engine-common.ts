import { mockOnly, sampleDMY } from 'shared-ui';
import { Component, EventEmitter, Injectable, Input, Output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Archive, FolderOpen, History, Layers, Link, ListChecks, LucideAngularModule, LucideIconData, Settings, Users } from 'lucide-angular';
import { dateTimeLabel } from '../../kit';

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
  id: number;
  time: string;
  user: string;
  action: string;
  document: string;
  details: string;
}

export interface MetaField {
  name: string;
  type: 'Text' | 'Number' | 'Date' | 'List' | 'Boolean';
  required: boolean;
  indexed: boolean;
  modules: string;
}

export interface RetentionPolicy {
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

@Injectable({ providedIn: 'root' })
export class DocEngineStore {
  readonly audit = signal<AuditEntry[]>(SEED_AUDIT);
  readonly metaFields = signal<MetaField[]>(SEED_META_FIELDS.map((f) => ({ ...f })));
  readonly retention = signal<RetentionPolicy[]>(SEED_RETENTION.map((p) => ({ ...p })));
  readonly settings = signal<DocSettings>({ ...SEED_SETTINGS, fileTypes: [...SEED_SETTINGS.fileTypes] });
  /** Last full re-index (Metadata & Indexing tab) */
  readonly indexed = signal({ done: 12410, at: `${sampleDMY(0)} 02:00` });

  /** Records an action in the Audit Trail */
  log(action: string, document: string, details: string): void {
    this.audit.update((rows) => [
      { id: (rows[0]?.id ?? 0) + 1, time: stamp(), user: CURRENT_USER, action, document, details },
      ...rows
    ]);
  }
}

/** "HR_Policy_v2.0.pdf" → "HR Policy v2.0" (heading of the mock preview page) */
export function docTitle(name: string): string {
  const i = name.lastIndexOf('.');
  return (i > 0 ? name.slice(0, i) : name).split('_').join(' ');
}
