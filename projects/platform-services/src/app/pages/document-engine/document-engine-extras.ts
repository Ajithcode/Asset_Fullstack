import { Component, Input, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Archive, Download, History, ListChecks, LucideAngularModule, Plus, RefreshCw, Search, Settings, Trash2 } from 'lucide-angular';
import { Toast, downloadCsv, num, pct, toneOf } from '../../kit';
import { ALL_FILE_TYPES, DocEngineStore, DocExtraView, DocSettings, MetaField, RetentionPolicy, stamp } from './document-engine-common';

const TOTAL_DOCS = 12680;

/** Content of the in-page tabs (Metadata & Indexing, Retention & Archival, Audit Trail, Settings), shared by every Document Engine page. */
@Component({
  selector: 'sps-doc-extras',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './document-engine-extras.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './document-engine-common.css']
})
export class DocEngineExtras {
  @Input({ required: true }) view: DocExtraView = 'metadata';

  protected readonly store = inject(DocEngineStore);
  private readonly toast = inject(Toast);
  protected readonly icons = { ListChecks, Archive, History, Settings, Plus, Trash2, Search, Download, RefreshCw };
  protected readonly toneOf = toneOf;
  protected readonly num = num;
  protected readonly fileTypes = ALL_FILE_TYPES;
  protected readonly dataTypes: MetaField['type'][] = ['Text', 'Number', 'Date', 'List', 'Boolean'];
  protected readonly afterActions: RetentionPolicy['after'][] = ['Archive', 'Delete', 'Review'];

  /* ----- Metadata & Indexing ----- */
  protected readonly newField = signal<MetaField>(this.blankField());
  protected readonly fieldTried = signal(false);
  protected readonly indexPct = computed(() => pct((this.store.indexed().done / TOTAL_DOCS) * 100));
  protected readonly indexedFields = computed(() => this.store.metaFields().filter((f) => f.indexed).length);

  private blankField(): MetaField {
    return { name: '', type: 'Text', required: false, indexed: true, modules: 'All' };
  }

  protected patchField(patch: Partial<MetaField>): void {
    this.newField.update((f) => ({ ...f, ...patch }));
  }

  protected addField(): void {
    this.fieldTried.set(true);
    const f = this.newField();
    if (!f.name.trim()) return;
    if (this.store.metaFields().some((x) => x.name.toLowerCase() === f.name.trim().toLowerCase())) {
      this.toast.show('A field with this name already exists');
      return;
    }
    this.store.metaFields.update((rows) => [...rows, { ...f, name: f.name.trim(), modules: f.modules.trim() || 'All' }]);
    this.store.log('Metadata Field Added', f.name.trim(), `${f.type} · ${f.indexed ? 'indexed' : 'not indexed'}`);
    this.toast.show(`Field "${f.name.trim()}" added`);
    this.newField.set(this.blankField());
    this.fieldTried.set(false);
  }

  protected toggleField(name: string, key: 'required' | 'indexed'): void {
    this.store.metaFields.update((rows) => rows.map((f) => (f.name === name ? { ...f, [key]: !f[key] } : f)));
  }

  protected removeField(name: string): void {
    this.store.metaFields.update((rows) => rows.filter((f) => f.name !== name));
    this.toast.show(`Field "${name}" removed`);
  }

  protected reindex(): void {
    this.store.indexed.set({ done: TOTAL_DOCS, at: stamp() });
    this.store.log('Re-indexed', 'All documents', `${num(TOTAL_DOCS)} documents`);
    this.toast.show('Full re-index completed');
  }

  /* ----- Retention & Archival ----- */
  protected readonly newPolicy = signal<RetentionPolicy>(this.blankPolicy());
  protected readonly policyTried = signal(false);
  protected readonly holdCount = computed(() => this.store.retention().filter((p) => p.legalHold).length);
  protected readonly archiveCount = computed(() => this.store.retention().filter((p) => p.after === 'Archive').length);

  private blankPolicy(): RetentionPolicy {
    return { name: '', docType: '', years: 5, after: 'Archive', legalHold: false, status: 'Active' };
  }

  protected patchPolicy(patch: Partial<RetentionPolicy>): void {
    this.newPolicy.update((p) => ({ ...p, ...patch }));
  }

  protected addPolicy(): void {
    this.policyTried.set(true);
    const p = this.newPolicy();
    if (!p.name.trim() || !p.docType.trim() || !(p.years > 0)) return;
    this.store.retention.update((rows) => [...rows, { ...p, name: p.name.trim(), docType: p.docType.trim() }]);
    this.store.log('Retention Policy Added', p.name.trim(), `${p.years} years → ${p.after}`);
    this.toast.show(`Retention policy "${p.name.trim()}" added`);
    this.newPolicy.set(this.blankPolicy());
    this.policyTried.set(false);
  }

  protected toggleHold(name: string): void {
    this.store.retention.update((rows) => rows.map((p) => (p.name === name ? { ...p, legalHold: !p.legalHold } : p)));
  }

  protected runArchival(): void {
    this.store.log('Archival Run', 'Retention & Archival', `${this.archiveCount()} archive policies applied`);
    this.toast.show('Archival job queued for expired documents');
  }

  /* ----- Audit Trail ----- */
  protected readonly auditQuery = signal('');
  protected readonly auditAction = signal('All');
  protected readonly auditActions = computed(() => ['All', ...new Set(this.store.audit().map((a) => a.action))]);
  protected readonly auditRows = computed(() => {
    const q = this.auditQuery().trim().toLowerCase();
    const act = this.auditAction();
    return this.store.audit().filter((a) =>
      (act === 'All' || a.action === act) &&
      (!q || `${a.user} ${a.action} ${a.document} ${a.details}`.toLowerCase().includes(q))
    );
  });

  protected exportAudit(): void {
    downloadCsv('document-audit-trail', ['Timestamp', 'User', 'Action', 'Document', 'Details'],
      this.auditRows().map((a) => [a.time, a.user, a.action, a.document, a.details]));
  }

  protected auditTone(action: string): string {
    if (/delet/i.test(action)) return 'red';
    if (/archiv|permission/i.test(action)) return 'amber';
    if (/upload|version|added|linked/i.test(action)) return 'green';
    return 'blue';
  }

  /* ----- Settings ----- */
  protected readonly draft = signal<DocSettings>(this.copySettings());
  protected readonly settingsTried = signal(false);
  protected readonly sizeInvalid = computed(() => !(this.draft().maxSizeMb >= 1 && this.draft().maxSizeMb <= 2048));
  protected readonly providers = ['Azure Blob Storage (National North)', 'Amazon S3 (me-central-1)', 'On-premise NAS'];
  protected readonly retentionOptions = ['1 year', '3 years', '5 years', '7 years', '10 years', 'Forever'];

  private copySettings(): DocSettings {
    const s = this.store.settings();
    return { ...s, fileTypes: [...s.fileTypes] };
  }

  protected patchSettings(patch: Partial<DocSettings>): void {
    this.draft.update((s) => ({ ...s, ...patch }));
  }

  protected toggleType(t: string): void {
    this.draft.update((s) => ({ ...s, fileTypes: s.fileTypes.includes(t) ? s.fileTypes.filter((x) => x !== t) : [...s.fileTypes, t] }));
  }

  protected saveSettings(): void {
    this.settingsTried.set(true);
    if (this.sizeInvalid() || !this.draft().fileTypes.length) return;
    this.store.settings.set(this.copyOf(this.draft()));
    this.store.log('Settings Updated', 'Document Engine', `Max ${this.draft().maxSizeMb} MB · ${this.draft().fileTypes.length} file types`);
    this.settingsTried.set(false);
    this.toast.show('Document settings saved');
  }

  protected resetSettings(): void {
    this.draft.set(this.copySettings());
    this.settingsTried.set(false);
  }

  private copyOf(s: DocSettings): DocSettings {
    return { ...s, fileTypes: [...s.fileTypes] };
  }
}
