import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { Toast, dateTimeLabel } from '../../kit';
import { platformApi, platformError } from '../../shared/platform-api';

export const SIG_API = platformApi('signature-engine');
const DOCS_API = platformApi('document-engine');

/* ===== What the server answers ===== */

export interface ApiPage<T> { items: T[]; total: number; page: number; pages: number }

export interface ApiRequestRow {
  id: string;
  requestId: string;
  title: string;
  module: string | null;
  document: string | null;
  documentId: string | null;
  relatedRecord: string | null;
  workflow: string | null;
  status: string;
  approver: string | null;
  signers: { order: number; name: string; email: string | null; roleLabel: string | null; status: string }[];
  dueAt: string | null;
  createdBy: string;
  createdOn: string;
}

export interface ApiRequestSigner {
  order: number;
  name: string;
  email: string | null;
  type: string;
  roleLabel: string | null;
  meaning: string;
  status: string;
  actedBy: string | null;
  actedAt: string | null;
  reason: string | null;
  fromWorkflow: boolean;
  myTurn: boolean;
}

export interface ApiHistory { at: string; by: string; action: string; remark: string | null }

export interface ApiStampLook {
  text: string;
  color: string;
  borderColor: string | null;
  borderStyle: string | null;
  font: string | null;
  fontSize: number | null;
  stampKind: string | null;
}

export interface ApiRequest {
  details: ApiRequestRow;
  request: { subject: { contentHash: string; contentBound: boolean; documentId: string | null }; dueAt: string | null; closedAt: string | null; message: string | null };
  signers: ApiRequestSigner[];
  myTurn: boolean;
  stamp: ApiStampLook | null;
  appliedStamp: { number: string; appliedAt: string } | null;
  file: { name: string; size: number } | null;
  canRemind: boolean;
  canCancel: boolean;
  canResubmit: boolean;
  canSendDraft: boolean;
  history: ApiHistory[];
}

export interface ApiWorkflowOption { id: string; name: string; modules: string[]; steps: { order: number; label: string; filledBy: string }[]; mode: string; dueDays: number | null }
export interface ApiRequestOptions { modules: string[]; workflows: ApiWorkflowOption[] }

export interface ApiPeople { users: { key: string; name: string; email: string | null; role: string | null }[]; roles: string[] }
export interface ApiDoc { id: string; code: string; title: string; fileName: string; size: number; status: string }

export interface ApiWorkflow {
  workflow: { id: string; name: string; kind: string; mode: string | null; status: string; dueDays: number | null; steps: { label: string; principal: string | null }[] };
  shared: boolean;
  requests: number;
  canChange: boolean;
}

export interface ApiTemplate {
  id: string;
  name: string;
  documentType: string | null;
  module: string | null;
  fields: number | null;
  signers: { name: string | null }[];
  useCount: number;
  status: string;
}

export interface ApiSignerRow {
  key: string;
  name: string;
  email: string | null;
  type: string;
  contactId: string | null;
  organisation: string | null;
  role: string | null;
  verified: boolean;
  verifiedBy: string | null;
  requests: number;
  pending: number;
  signed: number;
}

export interface ApiSignatureSettings {
  retentionYears: number;
  expiryDays: number;
  reminderDays: number;
  auditCertificate: boolean;
  saved: boolean;
  canEdit: boolean;
  signatureType: string;
  hashAlgorithm: string;
}

export interface ApiProviders {
  providers: { name: string; type: string; status: string; signatures: number; key: string }[];
  certificates: unknown[];
  details: { type: string; provider: string; method: string; timestamp: string; compliance: string };
}

/* ===== Helpers ===== */

/** "20 Nov 2026 10:24" */
export const at = (iso: string | null | undefined): string => (iso ? dateTimeLabel(new Date(iso)).replace(',', '') : '');

/** "User:key" / "Role:name", as the people pickers give it */
export function principalOf(value: string): { type: string; principal: string } {
  const i = value.indexOf(':');
  return { type: value.slice(0, i), principal: value.slice(i + 1) };
}

/** 2.4 days / 4.2 hours / 12 min; "–" when nothing is complete yet */
export function hoursLabel(hours: number | null): string {
  if (hours === null) return '–';
  if (hours >= 48) return `${(hours / 24).toFixed(1)} Days`;
  return hours >= 1 ? `${hours.toFixed(1)} Hours` : `${Math.round(hours * 60)} min`;
}

const WORDS: Record<string, (h: ApiHistory) => string> = {
  Drafted: (h) => `Document created by ${h.by}`,
  Edited: (h) => `Changed by ${h.by}`,
  Requested: (h) => `Sent for signing by ${h.by} (${h.remark ?? ''})`,
  Signed: (h) => `Signed by ${h.remark ?? h.by}`,
  Declined: (h) => `Declined by ${h.remark ?? h.by}`,
  SentBack: (h) => `Sent back by ${h.remark ?? h.by}`,
  Resubmitted: (h) => `Resubmitted by ${h.by}${h.remark ? ` – ${h.remark}` : ''}`,
  Reminded: (h) => `Reminder sent to ${h.remark ?? 'signers'}`,
  Cancelled: (h) => `Request cancelled by ${h.by}${h.remark ? ` – ${h.remark}` : ''}`,
  Expired: (h) => `Closed: ${(h.remark ?? 'time is up').toLowerCase()}`,
  Stamped: (h) => `Stamped ${h.remark ?? ''}`,
  Completed: () => 'All signatures are in'
};
export const historyText = (h: ApiHistory): string => WORDS[h.action]?.(h) ?? `${h.action} by ${h.by}`;

/**
 * Reading from and saving to the server for the Signature Engine pages (api mode), and what they share: people, documents,
 * workflows, settings. Mock mode doesn't use it: the pages then change their sample data themselves.
 */
@Injectable({ providedIn: 'root' })
export class SignatureStore {
  readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  private readonly router = inject(Router);
  readonly api = !isMockMode();

  readonly people = signal<ApiPeople>({ users: [], roles: [] });
  readonly documents = signal<ApiDoc[]>([]);
  readonly providers = signal<ApiProviders | null>(null);
  /** A request to open on the Digital Signature page (made from a template) */
  readonly openRequest = signal<string | null>(null);

  readonly saving = signal(false);
  private readonly reading = signal<Record<string, number>>({});
  private readonly errors = signal<Record<string, string>>({});
  private reads = 0;

  emptyText(key: string, none: string): string {
    return this.reading()[key] ? 'Loading…' : this.errors()[key] ?? none;
  }

  /** A later read of the same `key` replaces this one */
  read<T>(key: string, path: string, ok: (value: T) => void, params: Record<string, string | number> = {}): void {
    if (!this.api || typeof window === 'undefined') return;
    const mine = ++this.reads;
    this.reading.update((r) => ({ ...r, [key]: mine }));
    this.errors.update(({ [key]: _, ...rest }) => rest);
    const last = () => this.reading()[key] === mine;
    const done = () => this.reading.update((r) => ({ ...r, [key]: 0 }));
    this.http.get<T>(path.startsWith('/') ? DOCS_API + path : `${SIG_API}/${path}`, { params }).subscribe({
      next: (value) => { if (last()) { done(); ok(value); } },
      error: (e) => { if (last()) { done(); this.errors.update((all) => ({ ...all, [key]: platformError(e) })); this.toast.show(platformError(e)); } }
    });
  }

  /** One change at a time. `ok` when it was saved; `again` (reading what it touches) also after a refusal. */
  save<T>(call: Observable<T>, ok: (value: T) => void, again?: () => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); again?.(); return; }
    this.saving.set(true);
    call.subscribe({
      next: (value) => { this.saving.set(false); ok(value); again?.(); },
      error: (e) => { this.saving.set(false); this.toast.show(platformError(e)); again?.(); }
    });
  }

  post<T>(path: string, body: unknown = {}): Observable<T> { return this.http.post<T>(`${SIG_API}/${path}`, body); }
  put<T>(path: string, body: unknown): Observable<T> { return this.http.put<T>(`${SIG_API}/${path}`, body); }
  remove(path: string): Observable<unknown> { return this.http.delete(`${SIG_API}/${path}`); }

  readPeople(): void { this.read<ApiPeople>('people', 'people', (p) => this.people.set(p)); }
  readDocuments(): void { this.read<ApiDoc[]>('documents', '/documents', (d) => this.documents.set(d.filter((x) => x.status === 'Active')), { limit: 1000 }); }
  readProviders(): void { this.read<ApiProviders>('providers', 'providers', (p) => this.providers.set(p)); }

  /** Name of a "User:key" / "Role:name" */
  personName(value: string): string {
    const { type, principal } = principalOf(value);
    return type === 'User' ? this.people().users.find((u) => u.key === principal)?.name ?? principal : principal;
  }

  showRequest(id: string): void {
    this.openRequest.set(id);
    void this.router.navigateByUrl('/platform-services/signature-engine/digital-signature');
  }

  /** A picture of the server (signed in) as an object URL; '' when there is none. Revoke the URL once it is replaced. */
  picture(path: string, ok: (url: string) => void): void {
    if (!this.api || typeof window === 'undefined') return;
    this.http.get(`${SIG_API}/${path}`, { responseType: 'blob' }).subscribe({
      next: (blob) => ok(blob.size ? URL.createObjectURL(blob) : ''),
      error: () => ok('')
    });
  }

  /** Saves a file of the server on the user's computer */
  download(path: string, name: string, params: Record<string, string> = {}): void {
    this.http.get(path.startsWith('/') ? DOCS_API + path : `${SIG_API}/${path}`, { params, responseType: 'blob' }).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = name;
        a.click();
        URL.revokeObjectURL(url);
        this.toast.show(`${name} downloaded`);
      },
      error: (e: { error?: unknown }) => {
        if (!(e.error instanceof Blob)) { this.toast.show(platformError(e)); return; }
        void e.error.text().then((text) => {
          let message = '';
          try { message = JSON.parse(text).message ?? ''; } catch { /* not a JSON answer */ }
          this.toast.show(message || platformError(e));
        });
      }
    });
  }
}

/** "AMC Agreement.pdf" → "AMC_Agreement_signed.pdf" */
export const copyName = (name: string, what: string): string => `${name.replace(/\.[A-Za-z0-9]{1,5}$/, '').replace(/[^\p{L}\p{N}._-]+/gu, '_') || 'document'}_${what}.pdf`;

/** The workflows offered for a module */
export const workflowsFor = (all: ApiWorkflowOption[], module: string): ApiWorkflowOption[] =>
  all.filter((w) => !w.modules.length || !module || w.modules.some((m) => m.toLowerCase() === module.toLowerCase()));

export const NO_OPTIONS: ApiRequestOptions = { modules: [], workflows: [] };

/** People to pick, those already chosen left out */
export function peopleLeft(store: SignatureStore, taken: () => string[]) {
  return computed(() => ({
    users: store.people().users.filter((u) => !taken().includes(`User:${u.key}`)),
    roles: store.people().roles.filter((r) => !taken().includes(`Role:${r}`))
  }));
}
