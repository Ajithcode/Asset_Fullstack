import { Component, Input, OnChanges, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Archive, Download, History, ListChecks, LucideAngularModule, Plus, RefreshCw, Search, Settings, Trash2 } from 'lucide-angular';
import { Toast, downloadCsv, num, pct, toneOf } from '../../kit';
import { ALL_FILE_TYPES, DocEngineStore, DocExtraView, DocSettings, MetaField, RetentionPolicy, stamp } from './document-engine-common';
import { yearsLabel } from './document-engine-api';

/** Content of the in-page tabs (Metadata & Indexing, Retention & Archival, Audit Trail, Settings), shared by every Document Engine page. */
@Component({
  selector: 'sps-doc-extras',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './document-engine-extras.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './document-engine-common.css']
})
export class DocEngineExtras implements OnChanges {
  @Input({ required: true }) view: DocExtraView = 'metadata';

  protected readonly store = inject(DocEngineStore);
  private readonly toast = inject(Toast);
  protected readonly icons = { ListChecks, Archive, History, Settings, Plus, Trash2, Search, Download, RefreshCw };
  protected readonly toneOf = toneOf;
  protected readonly num = num;
  protected readonly fileTypes = computed(() => (this.store.api ? this.store.limits()?.availableFileTypes ?? [] : ALL_FILE_TYPES));
  protected readonly dataTypes: MetaField['type'][] = ['Text', 'Number', 'Date', 'List', 'Boolean'];
  protected readonly afterActions: RetentionPolicy['after'][] = ['Archive', 'Delete', 'Review'];

  constructor() {
    // The settings form follows what the server has, until something in it is changed
    effect(() => {
      const next = this.copySettings();
      if (!this.store.api) return;
      untracked(() => {
        if (JSON.stringify(this.draft()) !== this.filled) return;
        this.filled = JSON.stringify(next);
        this.draft.set(next);
      });
    });
  }

  ngOnChanges(): void {
    this.store.openTab(this.view);
  }

  /* ----- Metadata & Indexing ----- */
  protected readonly newField = signal<MetaField>(this.blankField());
  protected readonly fieldTried = signal(false);
  protected readonly indexPct = computed(() => pct(this.store.indexed().total ? (this.store.indexed().done / this.store.indexed().total) * 100 : 0));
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
    if (this.store.api) {
      this.store.addField({ ...f, name: f.name.trim(), modules: f.modules.trim() || 'All' }, () => {
        this.toast.show(`Field "${f.name.trim()}" added`);
        this.newField.set(this.blankField());
        this.fieldTried.set(false);
      });
      return;
    }
    this.store.metaFields.update((rows) => [...rows, { ...f, name: f.name.trim(), modules: f.modules.trim() || 'All' }]);
    this.store.log('Metadata Field Added', f.name.trim(), `${f.type} · ${f.indexed ? 'indexed' : 'not indexed'}`);
    this.toast.show(`Field "${f.name.trim()}" added`);
    this.newField.set(this.blankField());
    this.fieldTried.set(false);
  }

  protected toggleField(name: string, key: 'required' | 'indexed', event?: Event): void {
    if (this.store.api) {
      const field = this.store.metaFields().find((f) => f.name === name);
      const box = event?.target as HTMLInputElement | undefined;
      // The tick shows what was saved, also when it was refused
      if (field) this.store.changeField(field, { [key]: !field[key] }, () => { if (box) box.checked = !!this.store.metaFields().find((f) => f.name === name)?.[key]; });
      return;
    }
    this.store.metaFields.update((rows) => rows.map((f) => (f.name === name ? { ...f, [key]: !f[key] } : f)));
  }

  /** Api mode: the field asked about before it goes with its values */
  protected readonly confirmField = signal<string | null>(null);

  protected removeField(name: string): void {
    if (this.store.api) {
      const field = this.store.metaFields().find((f) => f.name === name);
      if (this.confirmField() !== name) { this.confirmField.set(name); return; }
      if (field) this.store.removeField(field, () => { this.confirmField.set(null); this.toast.show(`Field "${name}" removed`); });
      return;
    }
    this.store.metaFields.update((rows) => rows.filter((f) => f.name !== name));
    this.toast.show(`Field "${name}" removed`);
  }

  protected reindex(): void {
    if (this.store.api) { this.store.reindex((text) => this.toast.show(text)); return; }
    const total = this.store.indexed().total;
    this.store.indexed.set({ done: total, total, at: stamp() });
    this.store.log('Re-indexed', 'All documents', `${num(total)} documents`);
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
    if (this.store.api) {
      this.store.addRetention({ ...p, name: p.name.trim(), docType: p.docType.trim(), years: Math.round(p.years) }, () => {
        this.toast.show(`Retention policy "${p.name.trim()}" added`);
        this.newPolicy.set(this.blankPolicy());
        this.policyTried.set(false);
      });
      return;
    }
    this.store.retention.update((rows) => [...rows, { ...p, name: p.name.trim(), docType: p.docType.trim() }]);
    this.store.log('Retention Policy Added', p.name.trim(), `${p.years} years → ${p.after}`);
    this.toast.show(`Retention policy "${p.name.trim()}" added`);
    this.newPolicy.set(this.blankPolicy());
    this.policyTried.set(false);
  }

  protected toggleHold(name: string, event?: Event): void {
    if (this.store.api) {
      const policy = this.store.retention().find((p) => p.name === name);
      const box = event?.target as HTMLInputElement | undefined;
      if (policy) this.store.changeRetention(policy, { legalHold: !policy.legalHold }, () => { if (box) box.checked = !!this.store.retention().find((p) => p.name === name)?.legalHold; });
      return;
    }
    this.store.retention.update((rows) => rows.map((p) => (p.name === name ? { ...p, legalHold: !p.legalHold } : p)));
  }

  /** Api mode: what is asked before documents are archived or deleted, and before a policy goes */
  protected readonly confirmRun = signal(false);
  protected readonly confirmPolicy = signal<string | null>(null);
  protected readonly dueText = computed(() => {
    const f = this.store.retentionFigures();
    if (!f || !(f.dueToArchive + f.dueToDelete + f.dueForReview)) return 'No document is past its retention now.';
    return `This archives ${f.dueToArchive}, deletes ${f.dueToDelete} and marks ${f.dueForReview} for review.`;
  });

  protected removePolicy(p: RetentionPolicy): void {
    if (this.confirmPolicy() !== p.name) { this.confirmPolicy.set(p.name); return; }
    this.store.removeRetention(p, () => { this.confirmPolicy.set(null); this.toast.show(`Retention policy "${p.name}" removed`); });
  }

  protected runArchival(): void {
    if (this.store.api) {
      if (!this.confirmRun()) { this.confirmRun.set(true); return; }
      this.store.runRetention((text) => { this.confirmRun.set(false); this.toast.show(text); });
      return;
    }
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
  private filled = JSON.stringify(this.draft());
  protected readonly maxLimit = computed(() => (this.store.api ? this.store.limits()?.maxFileSizeLimitMb ?? 1 : 2048));
  protected readonly settingsTried = signal(false);
  protected readonly sizeInvalid = computed(() => !(this.draft().maxSizeMb >= 1 && this.draft().maxSizeMb <= this.maxLimit()));
  protected readonly providers = computed(() => (this.store.api ? [this.draft().provider] : ['Azure Blob Storage (National North)', 'Amazon S3 (me-central-1)', 'On-premise NAS']));
  protected readonly retentionOptions = computed(() => [...new Set([1, 3, 5, 7, 10, ...(this.store.api ? [this.store.limits()?.defaultRetentionYears ?? 0] : [])])]
    .filter((y) => y > 0).sort((a, b) => a - b).map(yearsLabel).concat('Forever'));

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
    if (this.store.api) {
      this.store.saveSettings(this.draft(), () => { this.resetSettings(); this.toast.show('Document settings saved'); });
      return;
    }
    this.store.settings.set(this.copyOf(this.draft()));
    this.store.log('Settings Updated', 'Document Engine', `Max ${this.draft().maxSizeMb} MB · ${this.draft().fileTypes.length} file types`);
    this.settingsTried.set(false);
    this.toast.show('Document settings saved');
  }

  protected resetSettings(): void {
    this.draft.set(this.copySettings());
    this.filled = JSON.stringify(this.draft());
    this.settingsTried.set(false);
  }

  private copyOf(s: DocSettings): DocSettings {
    return { ...s, fileTypes: [...s.fileTypes] };
  }
}
