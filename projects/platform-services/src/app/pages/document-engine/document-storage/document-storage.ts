import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Archive, ArchiveRestore, ChevronDown, ChevronLeft, ChevronRight, CloudUpload, Database, Download, EllipsisVertical, Eye, FilePlus, FileText,
  Folder, FolderOpen, Layers, LayoutGrid, List, LucideAngularModule, Pencil, Plus, Search, ShieldCheck, Trash2, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, num, toneOf } from '../../../kit';
import { batch, batchText } from '../../../shared/platform-api';
import { ApiDocument, ApiDocumentDetails, ApiFailed, failedText, stampOf, withFailed } from '../document-engine-api';
import { DocMetaInputs, DocPreview, MetaValues, fieldsFor, missingField } from '../document-engine-parts';
import {
  CURRENT_USER, DOC_API, DOC_CRUMBS, DocEngineStore, DocEngineTabs, DocExtraView, DocView, docTitle, fileBadge, fileExt, fileKind, fileSize, parseDateTime, parseSize, stamp
} from '../document-engine-common';
import { DocEngineExtras } from '../document-engine-extras';
import { DocStatus, FOLDERS, FolderNode, KPI_SEED, ROWS_PER_PAGE, SEED_DOCS, StoredDoc } from './document-storage.data';

type SortKey = 'name' | 'size' | 'uploadedOn' | 'status';

interface ApiFolder { id: string; name: string; status: string; totalDocuments: number; children: ApiFolder[] }

interface ApiFigures {
  totalDocuments: number; totalVersions: number; activePolicies: number; storageUsed: string; storageQuota: string; storageUsedPercent: number; fileTypes: number;
}

/** Most documents the server lists at once */
const MOST = 1000;

/** A record a document is linked to (GET links/document/{id}) */
interface ApiDocLink {
  id: string; module: string; recordType: string; recordId: string; reference: string | null; title: string | null; linkedBy: string; linkedAt: string;
}

/** A person who can own a document (GET access/people) */
interface ApiPerson { key: string; name: string; role: string | null }

const folderFromApi = (f: ApiFolder): FolderNode => ({ id: f.id, name: f.name, count: f.totalDocuments, inactive: f.status !== 'Active', children: f.children.map(folderFromApi) });

const docFromApi = (d: ApiDocument): StoredDoc => ({
  id: d.id, code: d.code, name: d.fileName, size: fileSize(d.size), bytes: d.size, version: d.currentVersionLabel, tags: d.tags, uploadedBy: d.createdBy ?? d.owner,
  uploadedOn: stampOf(d.createdAt), at: d.createdAt, status: d.status as DocStatus, folder: d.folderId ?? '', folderPath: d.folderPath ?? undefined, docType: d.documentType ?? undefined,
  links: d.linkCount
});

interface PickedFile {
  name: string;
  size: number;
  /** The file itself (api mode sends it) */
  file?: File;
}

interface UploadForm {
  folder: string;
  tags: string;
  status: DocStatus;
  docType: string;
}

interface TreeRow {
  node: FolderNode;
  depth: number;
  open: boolean;
  count: number | null;
}

const BLANK_UPLOAD: UploadForm = { folder: '', tags: '', status: 'Active', docType: '' };

/** Ids of a folder and all of its sub folders */
function subtreeIds(node: FolderNode): string[] {
  return [node.id, ...(node.children ?? []).flatMap(subtreeIds)];
}

function findFolder(nodes: FolderNode[], id: string, trail: string[] = []): { node: FolderNode; path: string[] } | null {
  for (const n of nodes) {
    if (n.id === id) return { node: n, path: [...trail, n.name] };
    const hit = findFolder(n.children ?? [], id, [...trail, n.name]);
    if (hit) return hit;
  }
  return null;
}

@Component({
  selector: 'sps-document-document-storage',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, DocEngineTabs, DocEngineExtras, DocPreview, DocMetaInputs],
  templateUrl: './document-storage.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../document-engine-common.css', './document-storage.css']
})
export class DocumentStoragePage {
  private readonly toast = inject(Toast);
  private readonly http = inject(HttpClient);
  protected readonly store = inject(DocEngineStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = DOC_CRUMBS('Document Storage');
  protected readonly i = {
    FileText, CloudUpload, Plus, FolderOpen, Folder, Database, FilePlus, Layers, ShieldCheck, Search, ChevronDown, ChevronRight, ChevronLeft,
    List, LayoutGrid, EllipsisVertical, Eye, Download, Archive, ArchiveRestore, Trash2, X, Pencil
  };
  protected readonly num = num;
  protected readonly toneOf = toneOf;
  protected readonly fileKind = fileKind;
  protected readonly fileBadge = fileBadge;
  protected readonly fileExt = fileExt;
  protected readonly docTitle = docTitle;
  protected readonly rowsOptions = ROWS_PER_PAGE;
  protected readonly statuses: DocStatus[] = ['Active', 'Draft', 'Archived'];
  /** Folders a document can be uploaded into (leaves) */
  protected readonly leafFolders = computed(() => {
    if (!this.api) {
      return FOLDERS.flatMap((f) => (f.children?.length ? f.children.map((c) => ({ id: c.id, label: `${f.name} / ${c.name}` })) : [{ id: f.id, label: f.name }]));
    }
    const list = (nodes: FolderNode[], above: string): { id: string; label: string }[] =>
      nodes.filter((n) => !n.inactive).flatMap((n) => [{ id: n.id, label: above + n.name }, ...list(n.children ?? [], `${above}${n.name} / `)]);
    return list(this.folders()[0]?.children ?? [], '');
  });
  /** Api mode: everything under "All Documents" (id ''), read from the server */
  private readonly folders = signal<FolderNode[]>(this.api ? [{ id: '', name: 'All Documents', children: [] }] : FOLDERS);
  private readonly figures = signal<ApiFigures | null>(null);

  protected readonly view = signal<DocView>('main');
  protected readonly extraView = computed<DocExtraView | null>(() => {
    const v = this.view();
    return v === 'main' ? null : v;
  });
  protected readonly docs = signal<StoredDoc[]>(this.api ? [] : SEED_DOCS.map((d) => ({ ...d, tags: [...d.tags] })));

  /* ----- KPIs ----- */
  private readonly addedDocs = computed(() => this.docs().filter((d) => !SEED_DOCS.some((s) => s.id === d.id)));
  protected readonly totalDocs = computed(() => (this.api ? this.figures()?.totalDocuments ?? 0 : KPI_SEED.totalDocs + this.docs().length - SEED_DOCS.length));
  protected readonly storageUsed = computed(() => KPI_SEED.storageUsedGb + this.addedDocs().reduce((s, d) => s + parseSize(d.size), 0) / 1024 ** 3);
  protected readonly storagePct = computed(() => (this.api ? this.figures()?.storageUsedPercent ?? 0 : Math.round((this.storageUsed() / KPI_SEED.storageTotalGb) * 100)));
  protected readonly storageLabel = computed(() => {
    const f = this.figures();
    return this.api ? (f ? `${f.storageUsed} / ${f.storageQuota}` : '–') : `${num(this.storageUsed())} GB / 2 TB`;
  });
  protected readonly totalVersions = computed(() => (this.api ? this.figures()?.totalVersions ?? 0 : KPI_SEED.totalVersions + this.addedDocs().length));
  protected readonly activePolicies = computed(() => this.api ? this.figures()?.activePolicies ?? 0 : this.store.retention().filter((p) => p.status === 'Active').length);
  protected readonly fileTypeCount = computed(() => {
    if (this.api) return this.figures()?.fileTypes ?? 0;
    const extra = new Set(this.addedDocs().map((d) => fileExt(d.name)));
    const known = new Set(SEED_DOCS.map((d) => fileExt(d.name)));
    return KPI_SEED.fileTypes + [...extra].filter((e) => !known.has(e)).length;
  });

  /* ----- Folder tree ----- */
  protected readonly expanded = signal(new Set(this.api ? [''] : ['org', 'a360', 'p360']));
  protected readonly folderQuery = signal('');
  protected readonly selectedFolder = signal(this.api ? '' : 'org');

  protected readonly treeRows = computed<TreeRow[]>(() => {
    const q = this.folderQuery().trim().toLowerCase();
    const open = this.expanded();
    const rows: TreeRow[] = [];
    const matches = (n: FolderNode): boolean => n.name.toLowerCase().includes(q) || (n.children ?? []).some(matches);
    const walk = (nodes: FolderNode[], depth: number) => {
      for (const n of nodes) {
        if (q && !matches(n)) continue;
        // While searching, folders with matching children are opened
        const isOpen = q ? (n.children ?? []).some(matches) : open.has(n.id);
        rows.push({ node: n, depth, open: isOpen, count: n.count === undefined ? null : n.count + (this.api ? 0 : this.addedIn(n.id)) });
        if (n.children?.length && isOpen) walk(n.children, depth + 1);
      }
    };
    walk(this.folders(), 0);
    return rows;
  });

  private addedIn(folderId: string): number {
    return this.addedDocs().filter((d) => d.folder === folderId).length;
  }

  protected readonly folderPath = computed(() => findFolder(this.folders(), this.selectedFolder())?.path.join(' / ') ?? '');

  protected toggleFolder(id: string, event?: Event): void {
    event?.stopPropagation();
    this.expanded.update((s) => {
      const next = new Set(s);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  /* ----- Rename the open folder (api mode) ----- */
  protected readonly renaming = signal<string | null>(null);
  protected readonly folderName = computed(() => findFolder(this.folders(), this.selectedFolder())?.node.name ?? '');

  protected startRename(): void {
    this.renaming.set(this.folderName());
  }

  protected saveRename(): void {
    const id = this.selectedFolder();
    const name = (this.renaming() ?? '').trim();
    if (!id || !name) { this.toast.show('Give the folder a name'); return; }
    if (name === this.folderName()) { this.renaming.set(null); return; }
    this.store.save(this.http.put(`${DOC_API}/folders/${id}`, { name }), () => { this.renaming.set(null); this.toast.show(`Folder renamed to ${name}`); }, () => this.reload());
  }

  protected selectFolder(id: string): void {
    this.renaming.set(null);
    this.selectedFolder.set(id);
    this.page.set(1);
    this.selected.set(new Set());
    this.confirmDelete.set(null);
    this.readDocs();
  }

  constructor() {
    this.reload();
    this.store.readFields();
    this.store.readSettings();
    this.store.read('docOptions', this.http.get<{ documentTypes: string[] }>(`${DOC_API}/documents/options`), (o) => this.docTypes.set(o.documentTypes));
  }

  protected readonly docTypes = signal<string[]>([]);

  /** Api mode: the documents of the folder that is open, the tree with its counts and the figures */
  private reload(): void {
    this.readDocs();
    this.store.read('folders', this.http.get<{ folders: ApiFolder[] }>(`${DOC_API}/folders`), (t) => {
      const children = t.folders.map(folderFromApi);
      if (!findFolder(this.folders(), '')?.node.children?.length) this.expanded.set(new Set(['', ...children.map((c) => c.id)]));
      this.folders.set([{ id: '', name: 'All Documents', children }]);
    });
    this.store.read('figures', this.http.get<ApiFigures>(`${DOC_API}/documents/summary`), (f) => this.figures.set(f));
  }

  private readDocs(): void {
    const folder = this.selectedFolder();
    this.store.read('docs', this.http.get<ApiDocument[]>(`${DOC_API}/documents`, { params: { status: 'All', limit: MOST, ...(folder ? { folderId: folder } : {}) } }), (rows) => {
      this.docs.set(rows.map(docFromApi));
      this.limited.set(rows.length >= MOST);
      const here = new Set(rows.map((r) => r.id));
      this.selected.update((s) => new Set([...s].filter((id) => here.has(id))));
      const open = this.viewing();
      if (open) this.viewing.set(this.docs().find((d) => d.id === open.id) ?? null);
    });
  }

  /** There are more documents than the ones listed */
  protected readonly limited = signal(false);

  /* ----- Documents table ----- */
  protected readonly query = signal('');
  protected readonly typeFilter = signal('All');
  protected readonly tagFilter = signal('All');
  protected readonly statusFilter = signal('All');
  protected readonly sort = signal<{ key: SortKey; dir: 1 | -1 }>({ key: 'uploadedOn', dir: -1 });
  protected readonly mode = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly perPage = signal(5);
  protected readonly selected = signal(new Set<string>());
  protected readonly menuFor = signal<string | null>(null);
  protected readonly confirmDelete = signal<string[] | null>(null);

  protected readonly typeOptions = computed(() => [...new Set(this.docs().map((d) => fileExt(d.name)))].sort());
  protected readonly tagOptions = computed(() => [...new Set(this.docs().flatMap((d) => d.tags))].sort());

  protected readonly filtered = computed(() => {
    const found = findFolder(this.folders(), this.selectedFolder());
    const folders = new Set(found ? subtreeIds(found.node) : []);
    const q = this.query().trim().toLowerCase();
    const { key, dir } = this.sort();
    const value = (d: StoredDoc): number | string =>
      key === 'size' ? d.bytes ?? parseSize(d.size) : key === 'uploadedOn' ? (d.at ? Date.parse(d.at) : parseDateTime(d.uploadedOn)) : key === 'status' ? d.status : d.name.toLowerCase();
    return this.docs()
      .filter((d) => (this.api && !this.selectedFolder()) || folders.has(d.folder))
      .filter((d) => this.typeFilter() === 'All' || fileExt(d.name) === this.typeFilter())
      .filter((d) => this.tagFilter() === 'All' || d.tags.includes(this.tagFilter()))
      .filter((d) => this.statusFilter() === 'All' || d.status === this.statusFilter())
      .filter((d) => !q || `${d.name} ${d.tags.join(' ')} ${d.uploadedBy} ${d.code ?? ''}`.toLowerCase().includes(q))
      .sort((a, b) => (value(a) > value(b) ? dir : value(a) < value(b) ? -dir : 0));
  });

  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.perPage())));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly currentPage = computed(() => Math.min(this.page(), this.pageCount()));
  protected readonly paged = computed(() => {
    const start = (this.currentPage() - 1) * this.perPage();
    return this.filtered().slice(start, start + this.perPage());
  });
  protected readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'Showing 0 of 0';
    const start = (this.currentPage() - 1) * this.perPage() + 1;
    return `Showing ${start} – ${Math.min(start + this.perPage() - 1, total)} of ${total}`;
  });
  protected readonly allOnPageSelected = computed(() => this.paged().length > 0 && this.paged().every((d) => this.selected().has(d.id)));

  protected setFilter(which: 'type' | 'tag' | 'status' | 'query', value: string): void {
    ({ type: this.typeFilter, tag: this.tagFilter, status: this.statusFilter, query: this.query })[which].set(value);
    this.page.set(1);
  }

  protected sortBy(key: SortKey): void {
    this.sort.update((s) => ({ key, dir: s.key === key ? (s.dir === 1 ? -1 : 1) : key === 'uploadedOn' || key === 'size' ? -1 : 1 }));
  }

  protected goTo(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected setPerPage(n: number): void {
    this.perPage.set(Number(n));
    this.page.set(1);
  }

  protected toggleRow(id: string): void {
    this.selected.update((s) => {
      const next = new Set(s);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  protected toggleAll(): void {
    const ids = this.paged().map((d) => d.id);
    const all = this.allOnPageSelected();
    this.selected.update((s) => {
      const next = new Set(s);
      ids.forEach((id) => (all ? next.delete(id) : next.add(id)));
      return next;
    });
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  protected download(docs: StoredDoc[]): void {
    this.menuFor.set(null);
    if (this.api) { this.store.download(docs.map((d) => ({ id: d.id, name: d.name })), (text) => this.toast.show(text)); return; }
    docs.forEach((d) => this.store.log('Downloaded', d.name, 'Document Storage'));
    this.toast.show(docs.length === 1 ? `Downloading ${docs[0].name}` : `Downloading ${docs.length} documents as ZIP`);
  }

  protected setStatus(ids: string[], status: DocStatus): void {
    this.menuFor.set(null);
    if (this.api) {
      const rows = this.docs().filter((d) => ids.includes(d.id) && d.status !== status);
      if (!rows.length) { this.toast.show(`Already ${status.toLowerCase()}`); return; }
      const did = status === 'Archived' ? 'archived' : rows.every((d) => d.status === 'Draft') ? 'published' : 'restored';
      this.store.save(batch(rows, (d) => d.name, (d) => this.http.post(`${DOC_API}/documents/${d.id}/${status === 'Archived' ? 'archive' : 'reactivate'}`, {})),
        (refused) => this.toast.show(rows.length === 1 && !refused.length ? `${rows[0].name} ${did}` : batchText(rows.length, refused, did)), () => this.reload());
      return;
    }
    this.docs.update((rows) => rows.map((d) => (ids.includes(d.id) ? { ...d, status } : d)));
    const names = this.docs().filter((d) => ids.includes(d.id)).map((d) => d.name);
    names.forEach((n) => this.store.log(status === 'Archived' ? 'Archived' : 'Restored', n, 'Document Storage'));
    this.toast.show(`${names.length === 1 ? names[0] : names.length + ' documents'} ${status === 'Archived' ? 'archived' : 'restored'}`);
    if (this.viewing()) this.viewing.set(this.docs().find((d) => d.id === this.viewing()!.id) ?? null);
  }

  protected askDelete(ids: string[]): void {
    this.menuFor.set(null);
    this.confirmDelete.set(ids);
  }

  /** Api mode: how many of the documents to delete are on records (they are unlinked first) */
  protected readonly deleteLinked = computed(() => this.docs().filter((d) => this.confirmDelete()?.includes(d.id) && d.links).length);

  protected doDelete(): void {
    const ids = this.confirmDelete() ?? [];
    if (this.api) {
      const rows = this.docs().filter((d) => ids.includes(d.id));
      this.store.save(batch(rows, (d) => d.name, (d) => this.http.delete(`${DOC_API}/documents/${d.id}`, { params: d.links ? { unlink: true } : {} })), (refused) => {
        this.confirmDelete.set(null);
        this.toast.show(rows.length === 1 && !refused.length ? `${rows[0].name} deleted` : batchText(rows.length, refused, 'deleted'));
      }, () => this.reload());
      return;
    }
    const names = this.docs().filter((d) => ids.includes(d.id)).map((d) => d.name);
    this.docs.update((rows) => rows.filter((d) => !ids.includes(d.id)));
    this.selected.update((s) => new Set([...s].filter((id) => !ids.includes(id))));
    names.forEach((n) => this.store.log('Deleted', n, 'Document Storage'));
    this.confirmDelete.set(null);
    if (this.viewing() && ids.includes(this.viewing()!.id)) this.viewing.set(null);
    this.toast.show(`${names.length === 1 ? names[0] : names.length + ' documents'} deleted`);
  }

  protected clearSelection(): void {
    this.selected.set(new Set());
  }

  protected selectedDocs(): StoredDoc[] {
    return this.docs().filter((d) => this.selected().has(d.id));
  }

  protected selectedIds(): string[] {
    return [...this.selected()];
  }

  /* ----- Detail drawer ----- */
  protected readonly viewing = signal<StoredDoc | null>(null);

  /** Api mode: description and metadata of the open document */
  protected readonly detail = signal<ApiDocumentDetails | null>(null);

  /** Api mode: the records the open document is linked to */
  protected readonly docLinks = signal<ApiDocLink[]>([]);
  /** Api mode: people who can be made owner, read once */
  protected readonly people = signal<ApiPerson[]>([]);
  protected readonly moveTo = signal('');
  protected readonly ownerTo = signal('');
  protected readonly keepOwner = signal(true);
  protected readonly stampOf = stampOf;

  protected openDoc(d: StoredDoc): void {
    this.menuFor.set(null);
    this.viewing.set(d);
    this.detail.set(null);
    this.docLinks.set([]);
    this.moveTo.set('');
    this.ownerTo.set('');
    this.keepOwner.set(true);
    if (this.api) {
      this.readDetail(d.id);
      this.store.read('docLinks', this.http.get<ApiDocLink[]>(`${DOC_API}/links/document/${d.id}`), (rows) => this.docLinks.set(rows));
      if (!this.people().length) this.store.read('people', this.http.get<{ users: ApiPerson[] }>(`${DOC_API}/access/people`), (p) => this.people.set(p.users));
    }
    this.store.log('Viewed', d.name, 'Document Storage');
  }

  private readDetail(id: string): void {
    this.store.read('detail', this.http.get<ApiDocumentDetails>(`${DOC_API}/documents/${id}`), (x) => this.detail.set(x));
  }

  /** Moves the open document to another folder */
  protected moveDoc(d: StoredDoc): void {
    const folderId = this.moveTo();
    if (!folderId) { this.toast.show('Choose the folder'); return; }
    this.store.save(this.http.post<ApiDocument>(`${DOC_API}/documents/${d.id}/move`, { folderId }), (saved) => {
      this.moveTo.set('');
      this.toast.show(`${d.name} moved to ${saved.folderPath ?? this.folderLabel(folderId)}`);
    }, () => this.reload());
  }

  /** Makes someone else the owner of the open document; the previous owner keeps Manage access when asked */
  protected changeOwner(d: StoredDoc): void {
    const user = this.ownerTo();
    if (!user) { this.toast.show('Choose the new owner'); return; }
    this.store.save(this.http.put<{ owner: string }>(`${DOC_API}/documents/${d.id}/owner`, { user, keepPreviousOwner: this.keepOwner() }), (v) => {
      this.ownerTo.set('');
      this.toast.show(`${v.owner} now owns ${d.name}`);
      this.readDetail(d.id);
    }, () => this.reload());
  }

  protected folderLabel(id: string): string {
    return this.api ? this.leafFolders().find((f) => f.id === id)?.label ?? '–' : findFolder(FOLDERS, id)?.path.join(' / ') ?? id;
  }

  /* ----- Upload drawer (real file input + drop zone) ----- */
  protected readonly uploadOpen = signal(false);
  protected readonly picked = signal<PickedFile[]>([]);
  protected readonly form = signal<UploadForm>({ ...BLANK_UPLOAD });
  protected readonly tried = signal(false);
  protected readonly dragOver = signal(false);
  protected readonly maxSizeMb = computed(() => this.store.settings().maxSizeMb);
  protected readonly oversize = computed(() => this.picked().filter((f) => f.size > this.maxSizeMb() * 1024 * 1024));
  protected readonly fileSize = fileSize;

  protected openUpload(): void {
    const folder = findFolder(this.folders(), this.selectedFolder())?.node;
    // Preselect the folder that is open in the tree when it can hold documents
    this.form.set({ ...BLANK_UPLOAD, folder: folder && (this.api ? !folder.inactive : !folder.children?.length) ? folder.id : '' });
    this.meta.set({});
    this.picked.set([]);
    this.tried.set(false);
    this.uploadOpen.set(true);
  }

  /** Values of the client's metadata fields (api mode) */
  protected readonly meta = signal<MetaValues>({});
  protected readonly uploadPath = computed(() => this.leafFolders().find((f) => f.id === this.form().folder)?.label ?? '');
  /** What is wrong with the files as a whole (api mode) */
  protected readonly filesError = computed(() => {
    const limits = this.store.limits();
    if (!limits) return '';
    if (this.picked().length > limits.maxFilesPerUpload) return `At most ${limits.maxFilesPerUpload} files at a time`;
    const other = this.picked().find((f) => !limits.fileTypes.includes(fileExt(f.name)));
    return other ? `${other.name}: this file type isn't accepted` : '';
  });

  private sendUpload(f: UploadForm): void {
    const fields = fieldsFor(this.store.metaFields(), this.uploadPath(), f.docType);
    if (this.filesError() || missingField(fields, this.meta())) return;
    const body = new FormData();
    this.picked().forEach((p) => body.append('Files', p.file!, p.name));
    body.append('FolderId', f.folder);
    body.append('Tags', f.tags);
    body.append('Status', f.status);
    body.append('DocumentType', f.docType);
    fields.forEach((x) => body.append(`Metadata.${x.name}`, this.meta()[x.name] ?? ''));
    this.store.save(withFailed(this.http.post<{ uploaded: ApiDocument[]; failed: ApiFailed[] }>(`${DOC_API}/documents/upload`, body)), (r) => {
      const done = r.uploaded.length;
      this.toast.show([done ? `${done} document${done === 1 ? '' : 's'} uploaded to ${this.uploadPath()}` : '', failedText(r.failed)].filter(Boolean).join('; '));
      // Refused files stay in the drawer, to be changed or taken out
      this.picked.update((files) => files.filter((p) => r.failed.some((x) => x.fileName === p.name)));
      if (done) this.showFolder(f.folder);
      if (!r.failed.length) this.uploadOpen.set(false);
    }, () => this.reload());
  }

  private showFolder(id: string): void {
    const above = (nodes: FolderNode[]): string[] => nodes.filter((n) => subtreeIds(n).includes(id)).flatMap((n) => [n.id, ...above(n.children ?? [])]);
    this.expanded.update((s) => new Set([...s, ...above(this.folders())]));
    this.selectedFolder.set(id);
    this.sort.set({ key: 'uploadedOn', dir: -1 });
    this.page.set(1);
  }

  protected patchForm(patch: Partial<UploadForm>): void {
    this.form.update((f) => ({ ...f, ...patch }));
  }

  protected addFiles(list: FileList | null): void {
    if (!list?.length) return;
    const incoming = Array.from(list).map((f) => ({ name: f.name, size: f.size, file: f }));
    this.picked.update((cur) => [...cur, ...incoming.filter((f) => !cur.some((c) => c.name === f.name))]);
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
    this.picked.update((files) => files.filter((f) => f.name !== name));
  }

  protected saveUpload(): void {
    this.tried.set(true);
    const f = this.form();
    if (!this.picked().length || !f.folder || this.oversize().length) return;
    if (this.api) { this.sendUpload(f); return; }
    const tags = f.tags.split(',').map((t) => t.trim()).filter(Boolean);
    const max = this.docs().reduce((m, d) => Math.max(m, Number(d.id.replace(/\D/g, ''))), 0);
    const added: StoredDoc[] = this.picked().map((p, idx) => ({
      id: `DOC-${String(max + idx + 1).padStart(6, '0')}`, name: p.name, size: fileSize(p.size), version: 'v1.0', tags,
      uploadedBy: CURRENT_USER, uploadedOn: stamp(), status: f.status, folder: f.folder
    }));
    this.docs.update((rows) => [...added, ...rows]);
    added.forEach((d) => this.store.log('Uploaded', d.name, this.folderLabel(d.folder)));
    // Show the folder the files went into
    const parent = FOLDERS.find((n) => n.children?.some((c) => c.id === f.folder));
    if (parent) this.expanded.update((s) => new Set([...s, parent.id]));
    this.selectedFolder.set(f.folder);
    this.sort.set({ key: 'uploadedOn', dir: -1 });
    this.page.set(1);
    this.uploadOpen.set(false);
    this.toast.show(`${added.length} document${added.length === 1 ? '' : 's'} uploaded to ${this.folderLabel(f.folder)}`);
  }

  protected closeMenus(): void {
    this.menuFor.set(null);
  }
}
