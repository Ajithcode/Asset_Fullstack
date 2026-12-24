/** What the Document Engine service answers, and how the pages show it. */
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, catchError, of, throwError } from 'rxjs';
import { DocSettings, MetaField, RetentionPolicy, stamp } from './document-engine-common';

export type DocLevel = 'None' | 'View' | 'Edit' | 'Manage';

export interface ApiDocument {
  id: string; code: string; title: string; tags: string[]; fileName: string; size: number; status: string; owner: string; expired: boolean; checkedOutBy: string | null;
  linkCount: number; updatedAt: string | null; myLevel: DocLevel; documentType: string | null; folderId: string | null; folderPath: string | null; currentVersionLabel: string;
  approvalStatus: string; createdAt: string | null; createdBy: string | null;
}

export interface ApiMetadataValue { fieldId: string; name: string; value: string }

export interface ApiVersion {
  number: number; displayLabel: string; fileName: string; size: number; uploadedAt: string; uploadedBy: string; changeSummary: string | null; comment: string | null;
  added: string[]; removed: string[]; modified: string[]; effectiveApproval: string; archived: boolean;
}

export interface ApiDocumentDetails {
  summary: ApiDocument;
  details: { pages: number | null; owner: string; currentVersion: string; effectiveDate: string | null; nextReviewDate: string | null; approvalStatus: string };
  description: string | null;
  metadata: ApiMetadataValue[];
  versions: ApiVersion[];
}

export interface ApiField { id: string; name: string; type: MetaField['type']; required: boolean; indexed: boolean; usedIn: string }
export interface ApiIndex { total: number; indexed: number; lastIndexedAt: string | null }

export interface ApiRetention {
  id: string; name: string; documentType: string; years: number; after: RetentionPolicy['after']; legalHold: boolean; status: RetentionPolicy['status'];
}
export interface ApiRetentionSummary {
  archived: number; dueToArchive: number; dueToDelete: number; dueForReview: number; archiveWithin30Days: number; held: number; skipped: number;
}
export interface ApiRetentionRun { archived: number; deleted: number; reviews: number; skipped: number; problems: string[] }

export interface ApiAudit {
  items: { id: string; at: string; by: string; action: string; subject: string; documentCode: string | null; detail: string | null }[];
  limited: boolean;
}

export interface ApiSettings {
  provider: string; maxFileSizeMb: number; maxFileSizeLimitMb: number; fileTypes: string[]; availableFileTypes: string[]; maxFilesPerUpload: number; keepHistory: boolean;
  approvalRequired: boolean; virusScanAvailable: boolean; textRecognitionAvailable: boolean; defaultRetentionYears: number; canEdit: boolean;
}

export const NO_SETTINGS: DocSettings = {
  provider: '', maxSizeMb: 0, fileTypes: [], versioning: true, approvalForVersions: true, virusScan: false, ocr: false, defaultRetention: 'Forever'
};

export const yearsLabel = (years: number): string => (years ? `${years} ${years === 1 ? 'year' : 'years'}` : 'Forever');

export const settingsFromApi = (s: ApiSettings): DocSettings => ({
  provider: s.provider, maxSizeMb: s.maxFileSizeMb, fileTypes: s.fileTypes, versioning: s.keepHistory, approvalForVersions: s.approvalRequired, virusScan: false, ocr: false,
  defaultRetention: yearsLabel(s.defaultRetentionYears)
});

export const settingsToApi = (s: DocSettings) => ({
  maxFileSizeMb: s.maxSizeMb, fileTypes: s.fileTypes, keepHistory: s.versioning, approvalRequired: s.approvalForVersions, defaultRetentionYears: parseInt(s.defaultRetention, 10) || 0
});

export const fieldFromApi = (f: ApiField): MetaField => ({ id: f.id, name: f.name, type: f.type, required: f.required, indexed: f.indexed, modules: f.usedIn });

export const retentionFromApi = (p: ApiRetention): RetentionPolicy => ({
  id: p.id, name: p.name, docType: p.documentType, years: p.years, after: p.after, legalHold: p.legalHold, status: p.status
});

const ACTIONS: Record<string, string> = {
  VersionAdded: 'New Version', PermissionsChanged: 'Permission Changed', LinkActivated: 'Marked Active', LinkDeactivated: 'Marked Inactive', Reindexed: 'Re-indexed',
  RetentionRun: 'Archival Run', Reactivated: 'Restored'
};

/** "DetailsChanged" → "Details Changed" */
export const actionLabel = (action: string): string => ACTIONS[action] ?? action.replace(/([a-z])([A-Z])/g, '$1 $2');

export const stampOf = (iso: string | null | undefined): string => (iso ? stamp(new Date(iso)) : '–');

/** True when a field is for documents of this folder or type (the server checks the same) */
export function fieldApplies(f: MetaField, folderPath: string, docType: string): boolean {
  const names = f.modules.split(',').map((n) => n.trim().toLowerCase()).filter(Boolean);
  return !names.length || names.includes('all') || [...folderPath.split(' / '), docType].some((p) => !!p.trim() && names.includes(p.trim().toLowerCase()));
}

const PREVIEW_TYPES: Record<string, string> = {
  pdf: 'application/pdf', txt: 'text/plain', png: 'image/png', jpg: 'image/jpeg', jpeg: 'image/jpeg', gif: 'image/gif', webp: 'image/webp', bmp: 'image/bmp'
};

/** The content type of a file the browser can show in the page; null when it can't */
export function previewType(name: string): string | null {
  return PREVIEW_TYPES[name.slice(name.lastIndexOf('.') + 1).toLowerCase()] ?? null;
}

/** Files the server refused, by name; the others were stored */
export interface ApiFailed { fileName?: string; error: string }

/** An upload of which every file was refused is answered as an error that carries the same lists */
export const withFailed = <T extends { failed: ApiFailed[] }>(call: Observable<T>): Observable<T> =>
  call.pipe(catchError((e: HttpErrorResponse) => (Array.isArray(e.error?.failed) && e.error.failed.length ? of(e.error as T) : throwError(() => e))));

export const failedText = (failed: ApiFailed[]): string =>
  failed.length ? `${failed[0].fileName ?? 'A file'}: ${failed[0].error}${failed.length > 1 ? ` (and ${failed.length - 1} more)` : ''}` : '';
