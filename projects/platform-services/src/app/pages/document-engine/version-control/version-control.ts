import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import {
  Calendar, CircleCheck, Clock, CloudUpload, Download, EllipsisVertical, Eye, FileText, GitBranch, History, Layers, LucideAngularModule, Minus,
  Plus, Scale, ShieldCheck, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, dateLabel, num, toneOf } from '../../../kit';
import { ApiDocument, ApiDocumentDetails, ApiVersion, stampOf } from '../document-engine-api';
import { DocMetaInputs, DocPreview, MetaValues, fieldsFor, metaValues, missingField } from '../document-engine-parts';
import {
  CURRENT_USER, DOC_API, DOC_CRUMBS, DocEngineStore, DocEngineTabs, DocExtraView, DocView, docTitle, fileBadge, fileKind, fileSize, stamp
} from '../document-engine-common';
import { DocEngineExtras } from '../document-engine-extras';
import { DocVersion, KPI_SEED, NO_DOC, SEED_DOCS, VERSION_STATUSES, VersionChanges, VersionStatus, VersionedDoc } from './version-control.data';

interface ApiFigures {
  totalDocuments: number; documentsWithVersions: number; totalVersions: number; latestUpdate: string | null; compliancePercent: number | null;
}

/** Most documents the server lists at once */
const MOST = 1000;

/** A version waiting for approval (GET version-control/pending) */
interface ApiPending { documentId: string; code: string; title: string; version: { number: number; displayLabel: string; uploadedBy: string; uploadedAt: string } }

const versionFromApi = (v: ApiVersion): DocVersion => ({
  v: v.displayLabel, number: v.number, createdOn: stampOf(v.uploadedAt), createdBy: v.uploadedBy, summary: v.changeSummary ?? v.comment ?? '–',
  status: (v.archived ? 'Archived' : v.effectiveApproval) as VersionStatus, approval: v.effectiveApproval, file: v.fileName, bytes: v.size,
  changes: { added: v.added, removed: v.removed, modified: v.modified }
});

const docFromApi = ({ summary: s, details: d, description, metadata, versions }: ApiDocumentDetails): VersionedDoc => ({
  id: s.id, code: s.code, name: s.fileName, path: s.folderPath ?? '', size: fileSize(s.size), pages: d.pages ?? 0, type: s.documentType ?? '–', owner: d.owner,
  effective: d.effectiveDate?.slice(0, 10) ?? '', nextReview: d.nextReviewDate?.slice(0, 10) ?? '', status: s.status as VersionedDoc['status'], description: description ?? '',
  current: d.currentVersion, approval: d.approvalStatus, meta: metaValues(metadata), versions: [...versions].sort((a, b) => a.number - b.number).map(versionFromApi)
});

interface VersionForm {
  bump: 'minor' | 'major';
  summary: string;
  status: VersionStatus;
  makeCurrent: boolean;
  added: string;
  removed: string;
  modified: string;
}

interface DetailsForm {
  owner: string;
  effective: string;
  nextReview: string;
  description: string;
}

interface CompareResult {
  from: string;
  to: string;
  reversed: boolean;
  changes: VersionChanges;
}

const BLANK_VERSION: VersionForm = { bump: 'minor', summary: '', status: 'Approved', makeCurrent: true, added: '', removed: '', modified: '' };

const lines = (text: string) => text.split('\n').map((l) => l.trim()).filter(Boolean);

/** "v1.3" + minor → "v1.4"; major → "v2.0" */
function bumpVersion(v: string, bump: 'minor' | 'major'): string {
  const [maj, min] = v.replace('v', '').split('.').map(Number);
  return bump === 'major' ? `v${maj + 1}.0` : `v${maj}.${min + 1}`;
}

function cloneDoc(d: VersionedDoc): VersionedDoc {
  return { ...d, versions: d.versions.map((v) => ({ ...v, changes: { added: [...v.changes.added], removed: [...v.changes.removed], modified: [...v.changes.modified] } })) };
}

@Component({
  selector: 'sps-document-version-control',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, DocEngineTabs, DocEngineExtras, DocPreview, DocMetaInputs],
  templateUrl: './version-control.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../document-engine-common.css', './version-control.css']
})
export class VersionControlPage {
  private readonly toast = inject(Toast);
  private readonly http = inject(HttpClient);
  protected readonly store = inject(DocEngineStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = DOC_CRUMBS('Version Control');
  protected readonly i = { Layers, GitBranch, History, ShieldCheck, FileText, Scale, CloudUpload, Plus, Minus, Eye, Download, EllipsisVertical, CircleCheck, Clock, Calendar, X };
  protected readonly num = num;
  protected readonly toneOf = toneOf;
  protected readonly fileKind = fileKind;
  protected readonly fileBadge = fileBadge;
  protected readonly docTitle = docTitle;
  protected readonly statuses = VERSION_STATUSES;
  private readonly figures = signal<ApiFigures | null>(null);
  protected readonly kpi = computed(() => (this.api
    ? { totalDocs: this.figures()?.totalDocuments ?? 0, docsWithVersions: this.figures()?.documentsWithVersions ?? 0 } : KPI_SEED));

  protected readonly view = signal<DocView>('main');
  protected readonly extraView = computed<DocExtraView | null>(() => {
    const v = this.view();
    return v === 'main' ? null : v;
  });

  protected readonly docs = signal<VersionedDoc[]>(this.api ? [] : SEED_DOCS.map(cloneDoc));
  /** Api mode: the documents to choose from; `docs` then holds the one that is open */
  private readonly listed = signal<ApiDocument[]>([]);
  protected readonly choices = computed(() => (this.api ? this.listed().map((d) => ({ id: d.id, name: `${d.fileName} (${d.code})` })) : this.docs()));
  protected readonly limited = computed(() => this.listed().length >= MOST);
  protected readonly docId = signal(this.api ? '' : SEED_DOCS[0]?.id ?? '');
  protected readonly doc = computed(() => this.docs().find((d) => d.id === this.docId()) ?? this.docs()[0] ?? NO_DOC);
  /** Newest first, as in the history table */
  protected readonly history = computed(() => [...this.doc().versions].reverse());
  protected readonly selectedV = signal(this.api ? '' : SEED_DOCS[0]?.current ?? '');
  protected readonly menuFor = signal<string | null>(null);

  /* ----- KPIs ----- */
  private readonly addedVersions = signal(0);
  private readonly lastUpdate = signal(KPI_SEED.latestUpdate);
  protected readonly totalVersions = computed(() => (this.api ? this.figures()?.totalVersions ?? 0 : KPI_SEED.totalVersions + this.addedVersions()));
  protected readonly latestUpdate = computed(() => (this.api ? stampOf(this.figures()?.latestUpdate) : this.lastUpdate()));
  /** Share of documents whose current version is approved */
  protected readonly compliance = computed(() => {
    if (this.api) return this.figures()?.compliancePercent ?? '–';
    const docs = this.docs();
    const ok = docs.filter((d) => d.versions.find((v) => v.v === d.current)?.status === 'Approved').length;
    return Math.round((ok / docs.length) * 100);
  });

  /** Api mode: versions waiting for approval, on all documents */
  protected readonly pending = signal<ApiPending[]>([]);
  /** Api mode: who has the open document checked out */
  protected readonly checkedOutBy = signal<string | null>(null);
  /** The version being rejected, and the reason typed */
  protected readonly rejecting = signal<{ v: string; reason: string } | null>(null);
  protected readonly stampOf = stampOf;

  constructor() {
    this.reload();
    this.store.readFields();
    this.store.readSettings();
  }

  /** Api mode: the figures, the documents to choose from and the one that is open */
  private reload(): void {
    this.store.read('figures', this.http.get<ApiFigures>(`${DOC_API}/version-control/summary`), (f) => this.figures.set(f));
    this.store.read('pending', this.http.get<ApiPending[]>(`${DOC_API}/version-control/pending`, { params: { limit: 50 } }), (rows) => this.pending.set(rows));
    this.store.read('docs', this.http.get<ApiDocument[]>(`${DOC_API}/documents`, { params: { status: 'All', limit: MOST } }), (rows) => {
      this.listed.set(rows);
      if (!rows.some((r) => r.id === this.docId())) {
        this.docs.set([]);
        this.docId.set(rows[0]?.id ?? '');
      }
      if (this.docId()) this.readDoc();
    });
  }

  private readDoc(): void {
    this.store.read('document', this.http.get<ApiDocumentDetails>(`${DOC_API}/documents/${this.docId()}`), (d) => {
      const same = this.doc().id === d.summary.id;
      this.docs.set([docFromApi(d)]);
      this.checkedOutBy.set(d.summary.checkedOutBy);
      const has = (v: string) => this.doc().versions.some((x) => x.v === v);
      if (same && has(this.selectedV()) && has(this.compareFrom()) && has(this.compareTo())) return;
      this.showCurrent();
    });
  }

  /** The number of a version (api mode) */
  private numberOf(v: string): number {
    return this.doc().versions.find((x) => x.v === v)?.number ?? 0;
  }

  /** Changes a version on the server and reads the document again */
  private change(call: Observable<unknown>, text: string): void {
    this.store.save(call, () => this.toast.show(text), () => this.reload());
  }

  private versionUrl(v: string, action = ''): string {
    return `${DOC_API}/documents/${this.doc().id}/versions/${this.numberOf(v)}${action}`;
  }

  protected selectDoc(id: string): void {
    this.docId.set(id);
    if (this.api) { this.docs.set([]); this.readDoc(); return; }
    this.showCurrent();
  }

  private showCurrent(): void {
    this.selectedV.set(this.doc().current);
    this.compareFrom.set(this.previousOf(this.doc().current));
    this.compareTo.set(this.doc().current);
    this.result.set(null);
    this.compareError.set('');
  }

  /** "20 Nov 2026 10:24" → "20 Nov 2026" */
  protected dayOf(label: string): string {
    return label.replace(/ \d\d:\d\d$/, '');
  }

  protected isoLabel(iso: string): string {
    return iso ? dateLabel(new Date(iso + 'T00:00:00')) : '–';
  }

  private patchDoc(fn: (d: VersionedDoc) => VersionedDoc): void {
    this.docs.update((rows) => rows.map((d) => (d.id === this.docId() ? fn(d) : d)));
  }

  private previousOf(v: string): string {
    const list = this.doc().versions;
    const idx = list.findIndex((x) => x.v === v);
    return list[Math.max(0, idx - 1)]?.v ?? v;
  }

  /* ----- Row actions ----- */
  protected openMenu(v: string, event: Event): void {
    event.stopPropagation();
    this.menuFor.set(this.menuFor() === v ? null : v);
  }

  protected download(v: DocVersion): void {
    this.menuFor.set(null);
    if (this.api) { this.store.download([{ id: this.doc().id, name: v.file ?? this.doc().name, version: v.number }], (text) => this.toast.show(text)); return; }
    this.store.log('Downloaded', this.doc().name, `Version ${v.v}`);
    this.toast.show(`Downloading ${this.doc().name} (${v.v})`);
  }

  protected setVersionStatus(v: string, status: VersionStatus): void {
    this.menuFor.set(null);
    if (this.api) { this.change(this.http.post(this.versionUrl(v, status === 'Approved' ? '/approve' : '/archive'), {}), `${v} ${status.toLowerCase()}`); return; }
    this.patchDoc((d) => ({ ...d, versions: d.versions.map((x) => (x.v === v ? { ...x, status } : x)) }));
    this.store.log(status === 'Approved' ? 'Version Approved' : 'Version Archived', this.doc().name, v);
    this.toast.show(`${v} ${status.toLowerCase()}`);
  }

  /** Rollback: makes an earlier version the current one */
  protected restore(v: string): void {
    this.menuFor.set(null);
    if (this.api) {
      const approved = this.doc().versions.find((x) => x.v === v)?.approval === 'Approved';
      this.change(approved ? this.http.post(this.versionUrl(v, '/set-current'), {}) : this.http.post(this.versionUrl(v, '/approve'), { setAsCurrent: true }), `${v} restored as the current version`);
      return;
    }
    this.patchDoc((d) => ({ ...d, current: v, versions: d.versions.map((x) => (x.v === v ? { ...x, status: 'Approved' as VersionStatus } : x)) }));
    this.selectedV.set(v);
    this.store.log('Version Restored', this.doc().name, `${v} set as current`);
    this.toast.show(`${v} restored as the current version`);
  }

  /** Restores an earlier version as a new version (the old one stays in the history) */
  protected restoreAsNew(v: string): void {
    this.menuFor.set(null);
    this.change(this.http.post(this.versionUrl(v, '/restore'), { comment: `Restored from ${v}` }), `${v} restored as a new version`);
  }

  protected startReject(v: string): void {
    this.menuFor.set(null);
    this.rejecting.set({ v, reason: '' });
  }

  protected reject(): void {
    const r = this.rejecting();
    if (!r) return;
    if (!r.reason.trim()) { this.toast.show('Give the reason'); return; }
    this.store.save(this.http.post(this.versionUrl(r.v, '/reject'), { reason: r.reason.trim() }), () => {
      this.rejecting.set(null);
      this.toast.show(`${r.v} rejected`);
    }, () => this.reload());
  }

  /** Checks the open document out (others can't add versions until it is checked in), or cancels the check-out */
  protected checkOut(cancel: boolean): void {
    this.docMenu.set(false);
    const url = `${DOC_API}/documents/${this.doc().id}/check-out`;
    this.change(cancel ? this.http.delete(url) : this.http.post(url, {}), cancel ? 'Check-out cancelled' : 'Document checked out – upload a new version to check it in');
  }

  protected openPending(p: ApiPending): void {
    this.selectDoc(p.documentId);
  }

  protected deleteVersion(v: string): void {
    this.menuFor.set(null);
    if (this.api) { this.change(this.http.delete(this.versionUrl(v)), `${v} deleted`); return; }
    this.patchDoc((d) => ({ ...d, versions: d.versions.filter((x) => x.v !== v) }));
    this.addedVersions.update((n) => n - 1);
    if (this.selectedV() === v) this.selectedV.set(this.doc().current);
    this.store.log('Version Deleted', this.doc().name, v);
    this.toast.show(`${v} deleted`);
  }

  /* ----- Preview drawer ----- */
  protected readonly preview = signal<DocVersion | null>(null);

  protected openPreview(v: DocVersion): void {
    this.menuFor.set(null);
    this.preview.set(v);
    this.store.log('Viewed', this.doc().name, `Version ${v.v}`);
  }

  /* ----- Compare ----- */
  protected readonly compareFrom = signal(this.api ? '' : 'v1.3');
  protected readonly compareTo = signal(this.api ? '' : 'v2.0');
  protected readonly compareError = signal('');
  protected readonly result = signal<CompareResult | null>(this.api ? null : this.diff('v1.3', 'v2.0'));

  private diff(from: string, to: string): CompareResult {
    const list = this.doc().versions;
    let a = list.findIndex((x) => x.v === from);
    let b = list.findIndex((x) => x.v === to);
    const reversed = a > b;
    if (reversed) [a, b] = [b, a];
    const changes: VersionChanges = { added: [], removed: [], modified: [] };
    for (const ver of list.slice(a + 1, b + 1)) {
      changes.added.push(...ver.changes.added);
      changes.removed.push(...ver.changes.removed);
      changes.modified.push(...ver.changes.modified);
    }
    // Comparing newer → older flips additions and removals
    return { from, to, reversed, changes: reversed ? { added: changes.removed, removed: changes.added, modified: changes.modified } : changes };
  }

  protected compare(): void {
    if (this.compareFrom() === this.compareTo()) {
      this.compareError.set('Choose two different versions');
      this.result.set(null);
      return;
    }
    this.compareError.set('');
    this.result.set(this.diff(this.compareFrom(), this.compareTo()));
  }

  /** Header button: selected version against the current one */
  protected compareSelected(): void {
    const cur = this.doc().current;
    const sel = this.selectedV() === cur ? this.previousOf(cur) : this.selectedV();
    this.compareFrom.set(sel);
    this.compareTo.set(cur);
    this.compare();
    document.getElementById('vc-compare')?.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }

  /* ----- Create / upload new version drawer ----- */
  protected readonly drawer = signal<'create' | 'upload' | null>(null);
  protected readonly form = signal<VersionForm>({ ...BLANK_VERSION });
  protected readonly file = signal<{ name: string; size: number; file?: File } | null>(null);
  protected readonly tried = signal(false);
  protected readonly latest = computed(() => this.doc().versions[this.doc().versions.length - 1]?.v ?? '');
  /** Labels of the next version as the server will give them (a deleted version's label isn't used again) */
  private readonly next = signal<{ minor: string; major: string } | null>(null);
  protected readonly nextVersion = computed(() => (this.api ? this.next()?.[this.form().bump] ?? '…' : bumpVersion(this.latest(), this.form().bump)));
  protected readonly fileSize = fileSize;

  protected openDrawer(kind: 'create' | 'upload'): void {
    this.form.set({ ...BLANK_VERSION, status: this.store.settings().approvalForVersions ? 'Pending' : 'Approved', makeCurrent: !this.store.settings().approvalForVersions });
    this.file.set(null);
    this.tried.set(false);
    this.drawer.set(kind);
    this.next.set(null);
    this.store.read('next', this.http.get<{ minor: string; major: string }>(`${DOC_API}/documents/${this.doc().id}/versions/next`), (n) => this.next.set(n));
  }

  protected patchForm(patch: Partial<VersionForm>): void {
    this.form.update((f) => {
      const next = { ...f, ...patch };
      // Only an approved version can become current
      if (next.status !== 'Approved') next.makeCurrent = false;
      return next;
    });
  }

  protected onFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const f = input.files?.[0];
    if (f) this.file.set({ name: f.name, size: f.size, file: f });
    input.value = '';
  }

  private sendVersion(f: VersionForm): void {
    const body = new FormData();
    body.append('VersionType', f.bump === 'major' ? 'Major' : 'Minor');
    body.append('ChangeSummary', f.summary.trim());
    lines(f.added).forEach((x) => body.append('Added', x));
    lines(f.removed).forEach((x) => body.append('Removed', x));
    lines(f.modified).forEach((x) => body.append('Modified', x));
    body.append('Status', f.status);
    body.append('SetAsCurrent', String(f.makeCurrent));
    const file = this.file();
    if (this.drawer() === 'upload' && file?.file) body.append('File', file.file, file.name);
    this.store.save(this.http.post<{ version: ApiVersion }>(`${DOC_API}/documents/${this.doc().id}/versions/new`, body), (r) => {
      this.drawer.set(null);
      this.toast.show(`${r.version.displayLabel} created${f.makeCurrent ? ' and set as current' : ''}`);
    }, () => this.reload());
  }

  protected saveVersion(): void {
    this.tried.set(true);
    const f = this.form();
    if (!f.summary.trim() || (this.drawer() === 'upload' && !this.file())) return;
    if (this.api) { this.sendVersion(f); return; }
    const v = this.nextVersion();
    const created: DocVersion = {
      v, createdOn: stamp(), createdBy: CURRENT_USER, summary: f.summary.trim(), status: f.status,
      changes: { added: lines(f.added), removed: lines(f.removed), modified: lines(f.modified) }
    };
    const file = this.file();
    this.patchDoc((d) => ({
      ...d,
      versions: [...d.versions, created],
      current: f.makeCurrent ? v : d.current,
      size: file && f.makeCurrent ? fileSize(file.size) : d.size
    }));
    this.addedVersions.update((n) => n + 1);
    this.lastUpdate.set(`Today, ${dateLabel()}`);
    this.selectedV.set(v);
    this.store.log('New Version', this.doc().name, `${v}${file ? ' · ' + file.name : ''} · ${f.status}`);
    this.drawer.set(null);
    this.toast.show(`${v} created${f.makeCurrent ? ' and set as current' : ''}`);
  }

  /* ----- Edit document details ----- */
  protected readonly docMenu = signal(false);
  protected readonly details = signal<DetailsForm | null>(null);
  protected readonly detailsTried = signal(false);

  protected openDetails(): void {
    const d = this.doc();
    this.docMenu.set(false);
    this.detailsTried.set(false);
    this.details.set({ owner: d.owner, effective: d.effective, nextReview: d.nextReview, description: d.description });
    this.meta.set({ ...d.meta });
  }

  /** Values of the client's metadata fields (api mode) */
  protected readonly meta = signal<MetaValues>({});

  private sendDetails(f: DetailsForm): void {
    const fields = fieldsFor(this.store.metaFields(), this.doc().path, this.doc().type);
    if (missingField(fields, this.meta())) return;
    const metadata = fields.length ? Object.fromEntries(fields.map((x) => [x.name, this.meta()[x.name] ?? ''])) : undefined;
    this.store.save(this.http.put(`${DOC_API}/documents/${this.doc().id}`, {
      department: f.owner.trim(), effectiveDate: f.effective, nextReviewDate: f.nextReview, description: f.description.trim(), metadata
    }), () => { this.details.set(null); this.toast.show('Document details saved'); }, () => this.reload());
  }

  protected patchDetails(patch: Partial<DetailsForm>): void {
    this.details.update((d) => (d ? { ...d, ...patch } : d));
  }

  protected detailsError(): string {
    const d = this.details();
    if (!d) return '';
    if (d.effective && d.nextReview && d.nextReview <= d.effective) return 'Next review date must be after the effective date';
    return '';
  }

  protected saveDetails(): void {
    this.detailsTried.set(true);
    const f = this.details();
    if (!f || !f.owner.trim() || !f.effective || !f.nextReview || this.detailsError()) return;
    if (this.api) { this.sendDetails(f); return; }
    this.patchDoc((d) => ({ ...d, ...f, owner: f.owner.trim() }));
    this.store.log('Details Updated', this.doc().name, `Owner ${f.owner.trim()}`);
    this.details.set(null);
    this.toast.show('Document details saved');
  }

  protected downloadDoc(): void {
    this.docMenu.set(false);
    const cur = this.doc().versions.find((v) => v.v === this.doc().current);
    if (cur) this.download(cur);
  }

  protected closeMenus(): void {
    this.menuFor.set(null);
    this.docMenu.set(false);
  }
}
