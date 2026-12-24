import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import {
  ChevronLeft, ChevronRight, CircleCheck, ClipboardCheck, CloudUpload, Download, EllipsisVertical, Eye, Fan, FileText, Flame, FolderOpen, History, IdCard,
  Layers, Link, Link2, LucideAngularModule, LucideIconData, Network, Plus, RefreshCw, ScanSearch, ShieldCheck, UserRound, Wrench, X, Zap
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, num, toneOf } from '../../../kit';
import { batch, batchText } from '../../../shared/platform-api';
import { ApiDocument, ApiFailed, actionLabel, failedText, stampOf, withFailed } from '../document-engine-api';
import { DocPreview } from '../document-engine-parts';
import { CURRENT_USER, DOC_API, DOC_CRUMBS, DocEngineStore, DocEngineTabs, DocExtraView, DocView, docTitle, fileBadge, fileKind, fileSize, stamp } from '../document-engine-common';
import { DocEngineExtras } from '../document-engine-extras';
import {
  BizRecord, DOC_TYPES, INITIAL_FORM, KPI_SEED, LinkEvent, LinkForm, LinkStatus, LinkedDoc, MODULES, ModuleDef, RECORDS, RelatedRecord, RELATED, ROWS_PER_PAGE, SEED_EVENTS,
  SEED_LINKS, TYPE_TONES
} from './link-to-records.data';

interface ApiModule { label: string; module: string; recordType: string }
interface ApiRecord { module: string; recordType: string; recordId: string; reference: string | null; title: string | null; category: string | null; location: string | null }
interface ApiLinks {
  documents: { link: { id: string; linkedAt: string; linkedBy: string; status: string | null }; document: ApiDocument; linkedFrom: string | null; status: string }[];
  hidden: number;
}
interface ApiEvent { action: string; by: string; at: string; subject: string | null; documentCode: string; detail: string | null }
interface ApiRelated extends Omit<ApiRecord, 'category' | 'location'> { status: string | null; sharedDocuments: { title: string }[] }
interface ApiFigures { totalLinkedDocuments: number; businessRecordsLinked: number; modulesCovered: number; linkCompliancePercent: number }

/** Records offered at once; more are found by searching */
const RECORDS_SHOWN = 100;
const API_FORM: LinkForm = { module: '', record: '', files: [], docType: '', tags: [] };
const NO_MODULE: ModuleDef = { name: '', noLabel: 'Record No.', nameLabel: 'Name', from: '' };
const ICONS: Record<string, BizRecord['icon']> = { Asset: 'zap', 'Work Order': 'wrench', Inspection: 'search' };

type InnerTab = 'docs' | 'history' | 'related';

const RECORD_ICONS: Record<BizRecord['icon'], LucideIconData> = { zap: Zap, fan: Fan, flame: Flame, wrench: Wrench, user: UserRound, badge: IdCard, search: ScanSearch };

function cloneForm(f: LinkForm): LinkForm {
  return { ...f, files: f.files.map((x) => ({ ...x })), tags: [...f.tags] };
}

@Component({
  selector: 'sps-document-link-to-records',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, DocEngineTabs, DocEngineExtras, DocPreview],
  templateUrl: './link-to-records.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../document-engine-common.css', './link-to-records.css']
})
export class LinkToRecordsPage {
  private readonly toast = inject(Toast);
  private readonly http = inject(HttpClient);
  protected readonly store = inject(DocEngineStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = DOC_CRUMBS('Link to Records');
  protected readonly i = {
    Link, Link2, Layers, ClipboardCheck, ShieldCheck, CloudUpload, X, RefreshCw, Plus, FolderOpen, History, Network, Eye, Download, EllipsisVertical,
    CircleCheck, ChevronLeft, ChevronRight, FileText
  };
  protected readonly num = num;
  protected readonly toneOf = toneOf;
  protected readonly fileKind = fileKind;
  protected readonly fileBadge = fileBadge;
  protected readonly fileSize = fileSize;
  protected readonly docTitle = docTitle;
  protected readonly modules = signal<ModuleDef[]>(this.api ? [] : MODULES);
  protected readonly docTypes = signal<{ label: string; short: string }[]>(this.api ? [] : DOC_TYPES);
  protected readonly rowsOptions = ROWS_PER_PAGE;
  private readonly figures = signal<ApiFigures | null>(null);
  protected readonly kpi = computed(() => (this.api
    ? { modules: this.figures()?.modulesCovered ?? 0, compliance: this.figures()?.linkCompliancePercent ?? '–' } : KPI_SEED));

  protected readonly view = signal<DocView>('main');
  protected readonly extraView = computed<DocExtraView | null>(() => {
    const v = this.view();
    return v === 'main' ? null : v;
  });

  protected readonly links = signal<LinkedDoc[]>(this.api ? [] : SEED_LINKS.map((l) => ({ ...l })));
  protected readonly events = signal<LinkEvent[]>(this.api ? [] : SEED_EVENTS.map((e) => ({ ...e })));

  /* ----- KPIs ----- */
  protected readonly totalLinked = computed(() => this.api ? this.figures()?.totalLinkedDocuments ?? 0 : KPI_SEED.linkedDocs + this.links().length - SEED_LINKS.length);
  protected readonly recordsLinked = computed(() => {
    if (this.api) return this.figures()?.businessRecordsLinked ?? 0;
    const now = new Set(this.links().map((l) => l.record)).size;
    const seed = new Set(SEED_LINKS.map((l) => l.record)).size;
    return KPI_SEED.recordsLinked + now - seed;
  });

  /* ----- Server (api mode) ----- */
  private readonly found = signal<BizRecord[]>([]);
  /** The record that is open; it stays when a search no longer lists it */
  private readonly chosen = signal<BizRecord | null>(null);
  private readonly others = signal<RelatedRecord[]>([]);
  protected readonly recordQuery = signal('');
  /** Documents on the record that the person may not see */
  protected readonly hidden = signal(0);

  constructor() {
    this.store.read('modules', this.http.get<ApiModule[]>(`${DOC_API}/links/modules`), (rows) => {
      this.modules.set(rows.map((m) => ({
        name: m.label, noLabel: `${m.recordType} No.`, nameLabel: `${m.recordType} Name`, from: m.label.split(' – ').pop() ?? m.module, module: m.module, recordType: m.recordType
      })));
      if (!this.form().module && rows.length) this.setModule(rows[0].label);
    });
    this.store.read('docOptions', this.http.get<{ documentTypes: string[] }>(`${DOC_API}/documents/options`), (o) => this.docTypes.set(o.documentTypes.map((t) => ({ label: t, short: t }))));
    this.readFigures();
  }

  private readFigures(): void {
    this.store.read('figures', this.http.get<ApiFigures>(`${DOC_API}/links/summary`), (f) => this.figures.set(f));
  }

  protected searchRecords(query: string): void {
    this.recordQuery.set(query);
    this.readRecords();
  }

  private readRecords(): void {
    const module = this.form().module;
    this.store.read('records', this.http.get<ApiRecord[]>(`${DOC_API}/links/records`, { params: { module, search: this.recordQuery().trim(), limit: RECORDS_SHOWN } }), (rows) => {
      this.found.set(rows.map((r) => ({
        id: r.recordId, no: r.reference ?? r.recordId, name: r.title ?? '–', module, category: r.category ?? '–', location: r.location ?? '–', icon: ICONS[r.recordType] ?? 'badge'
      })));
      if (!this.form().record && rows.length) this.setRecord(rows[0].recordId);
    });
  }

  /** The documents, history and related records of the open record */
  private readRecord(done?: () => void): void {
    const record = this.form().record;
    const params = { module: this.form().module, recordId: record };
    this.store.read('record', forkJoin([
      this.http.get<ApiLinks>(`${DOC_API}/links`, { params: { module: this.moduleDef().module ?? '', recordType: this.moduleDef().recordType ?? '', recordId: record } }),
      this.http.get<ApiEvent[]>(`${DOC_API}/links/history`, { params }), this.http.get<ApiRelated[]>(`${DOC_API}/links/related`, { params })
    ]), ([links, events, related]) => {
      this.links.set(links.documents.map((l) => ({
        id: l.link.id, doc: l.document.id, record, name: l.document.fileName, type: l.document.documentType ?? '–', version: l.document.currentVersionLabel, from: l.linkedFrom ?? '–',
        linkedOn: stampOf(l.link.linkedAt), linkedBy: l.link.linkedBy, status: l.status as LinkStatus, off: l.link.status === 'Inactive', size: fileSize(l.document.size), bytes: l.document.size
      })));
      this.hidden.set(links.hidden);
      this.events.set(events.map((e) => ({ record, time: stampOf(e.at), user: e.by, action: actionLabel(e.action), document: e.subject ?? e.documentCode })));
      this.others.set(related.map((r) => ({
        record, id: r.recordId, no: r.reference ?? r.recordId, title: r.title ?? '–', module: r.module, status: r.status ?? '–',
        relation: r.sharedDocuments.length === 1 ? `Shares ${r.sharedDocuments[0].title}` : `Shares ${r.sharedDocuments.length} documents`,
        def: this.modules().find((m) => m.module === r.module && m.recordType === r.recordType)?.name
      })));
      const here = new Set(this.links().map((l) => l.id));
      this.checked.update((s) => new Set([...s].filter((id) => here.has(id))));
      done?.();
    });
  }

  private again(): void {
    this.readRecord();
    this.readFigures();
  }

  private sendFiles(f: LinkForm): void {
    const r = this.record();
    if (!r) return;
    const body = new FormData();
    f.files.forEach((x) => body.append('Files', x.file!, x.name));
    const fields = { Module: f.module, LinkedFrom: this.moduleDef().from, RecordId: r.id, Reference: r.no ?? '', Title: r.name === '–' ? '' : r.name, DocumentType: f.docType, Tags: f.tags.join(',') };
    Object.entries(fields).forEach(([k, v]) => body.append(k, v));
    if (r.category !== '–') body.append('Info.Category', r.category);
    if (r.location !== '–') body.append('Info.Location', r.location);
    this.store.save(withFailed(this.http.post<{ linked: { newVersion?: string; approvalStatus?: string }[]; failed: ApiFailed[] }>(`${DOC_API}/links/upload`, body)), (a) => {
      const updated = a.linked.filter((l) => l.newVersion);
      const waiting = updated.filter((l) => l.approvalStatus === 'Pending').length;
      const added = a.linked.length - updated.length;
      const parts = [added ? `${added} linked` : '', updated.length ? `${updated.length} updated to a new version${waiting ? ` (${waiting} waiting for approval)` : ''}` : '', failedText(a.failed)];
      this.toast.show(`${r.no}: ${parts.filter(Boolean).join(', ')}`);
      // Refused files stay in the form
      this.form.update((now) => ({ ...now, files: now.files.filter((x) => a.failed.some((e) => e.fileName === x.name)) }));
      this.tried.set(false);
      if (a.linked.length) this.tab.set('docs');
    }, () => this.again());
  }

  /* ----- Link form ----- */
  protected readonly form = signal<LinkForm>(cloneForm(this.api ? API_FORM : INITIAL_FORM));
  protected readonly tried = signal(false);
  protected readonly dragOver = signal(false);
  protected readonly tagInput = signal('');
  protected readonly moduleRecords = computed(() => {
    if (!this.api) return RECORDS.filter((r) => r.module === this.form().module);
    const open = this.chosen();
    return open && !this.found().some((r) => r.id === open.id) ? [open, ...this.found()] : this.found();
  });

  protected patchForm(patch: Partial<LinkForm>): void {
    this.form.update((f) => ({ ...f, ...patch }));
  }

  protected setModule(module: string): void {
    if (this.api) {
      this.patchForm({ module, record: '' });
      this.chosen.set(null);
      this.found.set([]);
      this.recordQuery.set('');
      this.clearRecord();
      this.readRecords();
      return;
    }
    const first = RECORDS.find((r) => r.module === module);
    this.patchForm({ module, record: first?.id ?? '' });
    this.resetTable();
  }

  private clearRecord(): void {
    this.links.set([]);
    this.events.set([]);
    this.others.set([]);
    this.hidden.set(0);
    this.resetTable();
  }

  protected setRecord(id: string): void {
    this.patchForm({ record: id });
    if (this.api) {
      this.chosen.set(this.moduleRecords().find((r) => r.id === id) ?? null);
      this.clearRecord();
      this.readRecord();
      return;
    }
    this.resetTable();
  }

  protected addFiles(list: FileList | null): void {
    if (!list?.length) return;
    const incoming = Array.from(list).map((f) => ({ name: f.name, size: f.size, file: f }));
    this.form.update((f) => ({ ...f, files: [...f.files, ...incoming.filter((n) => !f.files.some((c) => c.name === n.name))] }));
  }

  protected onFileInput(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.addFiles(input.files);
    input.value = '';
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragOver.set(false);
    this.addFiles(event.dataTransfer?.files ?? null);
  }

  protected removeFile(name: string): void {
    this.patchForm({ files: this.form().files.filter((f) => f.name !== name) });
  }

  protected addTag(): void {
    const tags = this.tagInput().split(',').map((t) => t.trim()).filter(Boolean);
    if (tags.length) this.patchForm({ tags: [...new Set([...this.form().tags, ...tags])] });
    this.tagInput.set('');
  }

  protected removeTag(t: string): void {
    this.patchForm({ tags: this.form().tags.filter((x) => x !== t) });
  }

  protected onTagKey(event: KeyboardEvent): void {
    if (event.key === 'Enter' || event.key === ',') {
      event.preventDefault();
      this.addTag();
    } else if (event.key === 'Backspace' && !this.tagInput() && this.form().tags.length) {
      this.patchForm({ tags: this.form().tags.slice(0, -1) });
    }
  }

  /** Links the chosen files; a file already linked to the record gets a new minor version */
  protected linkDocuments(): void {
    this.tried.set(true);
    const f = this.form();
    if (!f.module || !f.record || !f.files.length || !f.docType) return;
    if (this.api) { this.sendFiles(f); return; }
    const type = DOC_TYPES.find((t) => t.label === f.docType)?.short ?? 'Technical';
    const now = stamp();
    let added = 0;
    let updated = 0;
    const max = this.links().reduce((m, l) => Math.max(m, Number(l.id.replace(/\D/g, ''))), 0);
    const next = [...this.links()];
    const newEvents: LinkEvent[] = [];
    f.files.forEach((file) => {
      const idx = next.findIndex((l) => l.record === f.record && l.name === file.name);
      if (idx >= 0) {
        const old = next[idx];
        const [maj, min] = old.version.replace('v', '').split('.').map(Number);
        const version = `v${maj}.${min + 1}`;
        next[idx] = { ...old, version, type, linkedOn: now, linkedBy: CURRENT_USER, status: 'Active', size: fileSize(file.size) };
        newEvents.push({ record: f.record, time: now, user: CURRENT_USER, action: `Version updated (${old.version} → ${version})`, document: file.name });
        updated++;
      } else {
        added++;
        next.unshift({
          id: `LNK-${String(max + added).padStart(5, '0')}`, record: f.record, name: file.name, type, version: 'v1.0', from: MODULES.find((m) => m.name === f.module)?.from ?? f.module,
          linkedOn: now, linkedBy: CURRENT_USER, status: 'Active', size: fileSize(file.size)
        });
        newEvents.push({ record: f.record, time: now, user: CURRENT_USER, action: 'Linked', document: file.name });
      }
    });
    this.links.set(next);
    this.events.update((ev) => [...newEvents.reverse(), ...ev]);
    f.files.forEach((file) => this.store.log('Linked', file.name, `${f.record} ${this.record()?.name ?? ''}`.trim()));
    this.tab.set('docs');
    this.resetTable();
    this.patchForm({ files: [] });
    this.tried.set(false);
    const parts = [added ? `${added} linked` : '', updated ? `${updated} updated to a new version` : ''].filter(Boolean);
    this.toast.show(`${f.record}: ${parts.join(', ')}`);
  }

  protected cancel(): void {
    if (this.api) this.patchForm({ files: [], docType: '', tags: [] });
    else this.form.set(cloneForm(INITIAL_FORM));
    this.tagInput.set('');
    this.tried.set(false);
    this.resetTable();
  }

  /* ----- Record panel ----- */
  protected readonly record = computed(() => (this.api ? this.chosen() : RECORDS.find((r) => r.id === this.form().record) ?? null));
  protected readonly moduleDef = computed(() => (this.api ? this.modules().find((m) => m.name === this.form().module) ?? NO_MODULE : MODULES.find((m) => m.name === this.record()?.module) ?? MODULES[0]));
  protected readonly recordIcon = computed(() => RECORD_ICONS[this.record()?.icon ?? 'zap']);
  protected readonly recordLinks = computed(() => this.links().filter((l) => l.record === this.form().record));
  protected readonly recordEvents = computed(() => this.events().filter((e) => e.record === this.form().record));
  protected readonly related = computed(() => (this.api ? this.others() : RELATED).filter((r) => r.record === this.form().record));
  protected readonly tab = signal<InnerTab>('docs');

  protected refresh(): void {
    if (this.api) {
      if (!this.form().record) return;
      this.readRecord(() => this.toast.show(`Linked documents for ${this.record()?.no} refreshed`));
      this.readFigures();
      return;
    }
    this.store.log('Refreshed', 'Linked documents', this.form().record);
    this.toast.show(`Linked documents for ${this.form().record} refreshed`);
  }

  /** Opens a related record when it is one we can show */
  protected openRelated(id: string): void {
    if (this.api) {
      const to = this.others().find((x) => x.id === id);
      if (!to?.def) { this.toast.show(`${to?.no ?? id} lives in another module and opens there`); return; }
      this.setModule(to.def);
      this.chosen.set({ id, no: to.no, name: to.title, module: to.def, category: '–', location: '–', icon: 'badge' });
      this.setRecord(id);
      this.tab.set('docs');
      return;
    }
    const r = RECORDS.find((x) => x.id === id);
    if (!r) {
      this.toast.show(`${id} lives in another module and opens there`);
      return;
    }
    this.form.update((f) => ({ ...f, module: r.module, record: r.id }));
    this.tab.set('docs');
    this.resetTable();
  }

  protected typeTone(type: string): string {
    return TYPE_TONES[type] ?? 'purple';
  }

  /* ----- Linked documents table ----- */
  protected readonly page = signal(1);
  protected readonly perPage = signal(10);
  protected readonly checked = signal(new Set<string>());
  protected readonly menuFor = signal<string | null>(null);
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.recordLinks().length / this.perPage())));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly currentPage = computed(() => Math.min(this.page(), this.pageCount()));
  protected readonly paged = computed(() => this.recordLinks().slice((this.currentPage() - 1) * this.perPage(), this.currentPage() * this.perPage()));
  protected readonly rangeLabel = computed(() => {
    const total = this.recordLinks().length;
    if (!total) return 'Showing 0 of 0';
    const start = (this.currentPage() - 1) * this.perPage() + 1;
    return `Showing ${start} – ${Math.min(start + this.perPage() - 1, total)} of ${total}`;
  });
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((l) => this.checked().has(l.id)));

  private resetTable(): void {
    this.page.set(1);
    this.checked.set(new Set());
    this.menuFor.set(null);
  }

  protected goTo(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected setPerPage(n: number): void {
    this.perPage.set(Number(n));
    this.page.set(1);
  }

  protected toggleCheck(id: string): void {
    this.checked.update((s) => {
      const next = new Set(s);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  protected toggleAll(): void {
    const all = this.allChecked();
    const ids = this.paged().map((l) => l.id);
    this.checked.update((s) => {
      const next = new Set(s);
      ids.forEach((id) => (all ? next.delete(id) : next.add(id)));
      return next;
    });
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  protected download(docs: LinkedDoc[]): void {
    this.menuFor.set(null);
    if (this.api) { this.store.download(docs.map((d) => ({ id: d.doc!, name: d.name })), (text) => this.toast.show(text)); return; }
    docs.forEach((d) => this.store.log('Downloaded', d.name, d.record));
    this.toast.show(docs.length === 1 ? `Downloading ${docs[0].name}` : `Downloading ${docs.length} documents as ZIP`);
  }

  protected setStatus(id: string, status: LinkStatus): void {
    this.menuFor.set(null);
    if (this.api) {
      this.store.save(this.http.put(`${DOC_API}/links/${id}/status`, { status }), () => this.toast.show(`Marked ${status.toLowerCase()}`), () => this.again());
      return;
    }
    this.links.update((rows) => rows.map((l) => (l.id === id ? { ...l, status } : l)));
    const d = this.links().find((l) => l.id === id);
    if (d) this.events.update((ev) => [{ record: d.record, time: stamp(), user: CURRENT_USER, action: `Marked ${status}`, document: d.name }, ...ev]);
  }

  protected unlink(ids: string[]): void {
    this.menuFor.set(null);
    const gone = this.links().filter((l) => ids.includes(l.id));
    if (this.api) {
      this.store.save(batch(gone, (l) => l.name, (l) => this.http.delete(`${DOC_API}/links/${l.id}`)), (refused) => {
        this.toast.show(gone.length === 1 && !refused.length ? `${gone[0].name} unlinked` : batchText(gone.length, refused, 'unlinked'));
        if (!refused.length) this.preview.set(null);
      }, () => this.again());
      return;
    }
    this.links.update((rows) => rows.filter((l) => !ids.includes(l.id)));
    this.events.update((ev) => [...gone.map((d) => ({ record: d.record, time: stamp(), user: CURRENT_USER, action: 'Unlinked', document: d.name })), ...ev]);
    gone.forEach((d) => this.store.log('Unlinked', d.name, d.record));
    this.checked.update((s) => new Set([...s].filter((id) => !ids.includes(id))));
    if (this.preview() && ids.includes(this.preview()!.id)) this.preview.set(null);
    this.toast.show(gone.length === 1 ? `${gone[0].name} unlinked` : `${gone.length} documents unlinked`);
  }

  protected checkedDocs(): LinkedDoc[] {
    return this.links().filter((l) => this.checked().has(l.id));
  }

  protected checkedIds(): string[] {
    return [...this.checked()];
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  /* ----- Preview drawer ----- */
  protected readonly preview = signal<LinkedDoc | null>(null);

  protected openPreview(d: LinkedDoc): void {
    this.menuFor.set(null);
    this.preview.set(d);
    this.store.log('Viewed', d.name, d.record);
  }

  protected closeMenus(): void {
    this.menuFor.set(null);
  }
}
