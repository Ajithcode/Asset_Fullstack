import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Calendar, CircleCheck, Clock, CloudUpload, Download, EllipsisVertical, Eye, FileText, GitBranch, History, Layers, LucideAngularModule, Minus,
  Plus, Scale, ShieldCheck, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, dateLabel, num, toneOf } from '../../../kit';
import {
  CURRENT_USER, DOC_CRUMBS, DocEngineStore, DocEngineTabs, DocExtraView, DocView, docTitle, fileBadge, fileKind, fileSize, stamp
} from '../document-engine-common';
import { DocEngineExtras } from '../document-engine-extras';
import { DocVersion, KPI_SEED, NO_DOC, SEED_DOCS, VERSION_STATUSES, VersionChanges, VersionStatus, VersionedDoc } from './version-control.data';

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
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, DocEngineTabs, DocEngineExtras],
  templateUrl: './version-control.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../document-engine-common.css', './version-control.css']
})
export class VersionControlPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(DocEngineStore);

  protected readonly crumbs = DOC_CRUMBS('Version Control');
  protected readonly i = { Layers, GitBranch, History, ShieldCheck, FileText, Scale, CloudUpload, Plus, Minus, Eye, Download, EllipsisVertical, CircleCheck, Clock, Calendar, X };
  protected readonly num = num;
  protected readonly toneOf = toneOf;
  protected readonly fileKind = fileKind;
  protected readonly fileBadge = fileBadge;
  protected readonly docTitle = docTitle;
  protected readonly statuses = VERSION_STATUSES;
  protected readonly kpi = KPI_SEED;

  protected readonly view = signal<DocView>('main');
  protected readonly extraView = computed<DocExtraView | null>(() => {
    const v = this.view();
    return v === 'main' ? null : v;
  });

  protected readonly docs = signal<VersionedDoc[]>(SEED_DOCS.map(cloneDoc));
  protected readonly docId = signal(SEED_DOCS[0]?.id ?? '');
  protected readonly doc = computed(() => this.docs().find((d) => d.id === this.docId()) ?? this.docs()[0] ?? NO_DOC);
  /** Newest first, as in the history table */
  protected readonly history = computed(() => [...this.doc().versions].reverse());
  protected readonly selectedV = signal(SEED_DOCS[0]?.current ?? '');
  protected readonly menuFor = signal<string | null>(null);

  /* ----- KPIs ----- */
  private readonly addedVersions = signal(0);
  private readonly lastUpdate = signal(KPI_SEED.latestUpdate);
  protected readonly totalVersions = computed(() => KPI_SEED.totalVersions + this.addedVersions());
  protected readonly latestUpdate = this.lastUpdate.asReadonly();
  /** Share of documents whose current version is approved */
  protected readonly compliance = computed(() => {
    const docs = this.docs();
    const ok = docs.filter((d) => d.versions.find((v) => v.v === d.current)?.status === 'Approved').length;
    return Math.round((ok / docs.length) * 100);
  });

  protected selectDoc(id: string): void {
    this.docId.set(id);
    this.selectedV.set(this.doc().current);
    this.compareFrom.set(this.previousOf(this.doc().current));
    this.compareTo.set(this.doc().current);
    this.result.set(null);
    this.compareError.set('');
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
    this.store.log('Downloaded', this.doc().name, `Version ${v.v}`);
    this.toast.show(`Downloading ${this.doc().name} (${v.v})`);
  }

  protected setVersionStatus(v: string, status: VersionStatus): void {
    this.menuFor.set(null);
    this.patchDoc((d) => ({ ...d, versions: d.versions.map((x) => (x.v === v ? { ...x, status } : x)) }));
    this.store.log(status === 'Approved' ? 'Version Approved' : 'Version Archived', this.doc().name, v);
    this.toast.show(`${v} ${status.toLowerCase()}`);
  }

  /** Rollback: makes an earlier version the current one */
  protected restore(v: string): void {
    this.menuFor.set(null);
    this.patchDoc((d) => ({ ...d, current: v, versions: d.versions.map((x) => (x.v === v ? { ...x, status: 'Approved' as VersionStatus } : x)) }));
    this.selectedV.set(v);
    this.store.log('Version Restored', this.doc().name, `${v} set as current`);
    this.toast.show(`${v} restored as the current version`);
  }

  protected deleteVersion(v: string): void {
    this.menuFor.set(null);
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
  protected readonly compareFrom = signal('v1.3');
  protected readonly compareTo = signal('v2.0');
  protected readonly compareError = signal('');
  protected readonly result = signal<CompareResult | null>(this.diff('v1.3', 'v2.0'));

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
  protected readonly file = signal<{ name: string; size: number } | null>(null);
  protected readonly tried = signal(false);
  protected readonly latest = computed(() => this.doc().versions[this.doc().versions.length - 1]?.v ?? '');
  protected readonly nextVersion = computed(() => bumpVersion(this.latest(), this.form().bump));
  protected readonly fileSize = fileSize;

  protected openDrawer(kind: 'create' | 'upload'): void {
    this.form.set({ ...BLANK_VERSION, status: this.store.settings().approvalForVersions ? 'Pending' : 'Approved', makeCurrent: !this.store.settings().approvalForVersions });
    this.file.set(null);
    this.tried.set(false);
    this.drawer.set(kind);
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
    if (f) this.file.set({ name: f.name, size: f.size });
    input.value = '';
  }

  protected saveVersion(): void {
    this.tried.set(true);
    const f = this.form();
    if (!f.summary.trim() || (this.drawer() === 'upload' && !this.file())) return;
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
