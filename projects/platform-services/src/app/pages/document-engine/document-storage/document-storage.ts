import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Archive, ArchiveRestore, ChevronDown, ChevronLeft, ChevronRight, CloudUpload, Database, Download, EllipsisVertical, Eye, FilePlus, FileText,
  Folder, FolderOpen, Layers, LayoutGrid, List, LucideAngularModule, Plus, Search, ShieldCheck, Trash2, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, num, toneOf } from '../../../kit';
import {
  CURRENT_USER, DOC_CRUMBS, DocEngineStore, DocEngineTabs, DocExtraView, DocView, docTitle, fileBadge, fileExt, fileKind, fileSize, parseDateTime, parseSize, stamp
} from '../document-engine-common';
import { DocEngineExtras } from '../document-engine-extras';
import { DocStatus, FOLDERS, FolderNode, KPI_SEED, ROWS_PER_PAGE, SEED_DOCS, StoredDoc } from './document-storage.data';

type SortKey = 'name' | 'size' | 'uploadedOn' | 'status';

interface PickedFile {
  name: string;
  size: number;
}

interface UploadForm {
  folder: string;
  tags: string;
  status: DocStatus;
}

interface TreeRow {
  node: FolderNode;
  depth: number;
  open: boolean;
  count: number | null;
}

const BLANK_UPLOAD: UploadForm = { folder: '', tags: '', status: 'Active' };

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
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, DocEngineTabs, DocEngineExtras],
  templateUrl: './document-storage.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../document-engine-common.css', './document-storage.css']
})
export class DocumentStoragePage {
  private readonly toast = inject(Toast);
  private readonly store = inject(DocEngineStore);

  protected readonly crumbs = DOC_CRUMBS('Document Storage');
  protected readonly i = {
    FileText, CloudUpload, Plus, FolderOpen, Folder, Database, FilePlus, Layers, ShieldCheck, Search, ChevronDown, ChevronRight, ChevronLeft,
    List, LayoutGrid, EllipsisVertical, Eye, Download, Archive, ArchiveRestore, Trash2, X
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
  protected readonly leafFolders = FOLDERS.flatMap((f) => (f.children?.length ? f.children.map((c) => ({ id: c.id, label: `${f.name} / ${c.name}` })) : [{ id: f.id, label: f.name }]));

  protected readonly view = signal<DocView>('main');
  protected readonly extraView = computed<DocExtraView | null>(() => {
    const v = this.view();
    return v === 'main' ? null : v;
  });
  protected readonly docs = signal<StoredDoc[]>(SEED_DOCS.map((d) => ({ ...d, tags: [...d.tags] })));

  /* ----- KPIs ----- */
  private readonly addedDocs = computed(() => this.docs().filter((d) => !SEED_DOCS.some((s) => s.id === d.id)));
  protected readonly totalDocs = computed(() => KPI_SEED.totalDocs + this.docs().length - SEED_DOCS.length);
  protected readonly storageUsed = computed(() => KPI_SEED.storageUsedGb + this.addedDocs().reduce((s, d) => s + parseSize(d.size), 0) / 1024 ** 3);
  protected readonly storagePct = computed(() => Math.round((this.storageUsed() / KPI_SEED.storageTotalGb) * 100));
  protected readonly totalVersions = computed(() => KPI_SEED.totalVersions + this.addedDocs().length);
  protected readonly activePolicies = computed(() => this.store.retention().filter((p) => p.status === 'Active').length);
  protected readonly fileTypeCount = computed(() => {
    const extra = new Set(this.addedDocs().map((d) => fileExt(d.name)));
    const known = new Set(SEED_DOCS.map((d) => fileExt(d.name)));
    return KPI_SEED.fileTypes + [...extra].filter((e) => !known.has(e)).length;
  });

  /* ----- Folder tree ----- */
  protected readonly expanded = signal(new Set(['org', 'a360', 'p360']));
  protected readonly folderQuery = signal('');
  protected readonly selectedFolder = signal('org');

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
        rows.push({ node: n, depth, open: isOpen, count: n.count === undefined ? null : n.count + this.addedIn(n.id) });
        if (n.children?.length && isOpen) walk(n.children, depth + 1);
      }
    };
    walk(FOLDERS, 0);
    return rows;
  });

  private addedIn(folderId: string): number {
    return this.addedDocs().filter((d) => d.folder === folderId).length;
  }

  protected readonly folderPath = computed(() => findFolder(FOLDERS, this.selectedFolder())?.path.join(' / ') ?? '');

  protected toggleFolder(id: string, event?: Event): void {
    event?.stopPropagation();
    this.expanded.update((s) => {
      const next = new Set(s);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  protected selectFolder(id: string): void {
    this.selectedFolder.set(id);
    this.page.set(1);
    this.selected.set(new Set());
  }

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
    const found = findFolder(FOLDERS, this.selectedFolder());
    const folders = new Set(found ? subtreeIds(found.node) : []);
    const q = this.query().trim().toLowerCase();
    const { key, dir } = this.sort();
    const value = (d: StoredDoc): number | string =>
      key === 'size' ? parseSize(d.size) : key === 'uploadedOn' ? parseDateTime(d.uploadedOn) : key === 'status' ? d.status : d.name.toLowerCase();
    return this.docs()
      .filter((d) => folders.has(d.folder))
      .filter((d) => this.typeFilter() === 'All' || fileExt(d.name) === this.typeFilter())
      .filter((d) => this.tagFilter() === 'All' || d.tags.includes(this.tagFilter()))
      .filter((d) => this.statusFilter() === 'All' || d.status === this.statusFilter())
      .filter((d) => !q || `${d.name} ${d.tags.join(' ')} ${d.uploadedBy}`.toLowerCase().includes(q))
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
    docs.forEach((d) => this.store.log('Downloaded', d.name, 'Document Storage'));
    this.toast.show(docs.length === 1 ? `Downloading ${docs[0].name}` : `Downloading ${docs.length} documents as ZIP`);
  }

  protected setStatus(ids: string[], status: DocStatus): void {
    this.menuFor.set(null);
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

  protected doDelete(): void {
    const ids = this.confirmDelete() ?? [];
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

  protected openDoc(d: StoredDoc): void {
    this.menuFor.set(null);
    this.viewing.set(d);
    this.store.log('Viewed', d.name, 'Document Storage');
  }

  protected folderLabel(id: string): string {
    return findFolder(FOLDERS, id)?.path.join(' / ') ?? id;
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
    const folder = findFolder(FOLDERS, this.selectedFolder())?.node;
    // Preselect the folder that is open in the tree when it can hold documents
    this.form.set({ ...BLANK_UPLOAD, folder: folder && !folder.children?.length ? folder.id : '' });
    this.picked.set([]);
    this.tried.set(false);
    this.uploadOpen.set(true);
  }

  protected patchForm(patch: Partial<UploadForm>): void {
    this.form.update((f) => ({ ...f, ...patch }));
  }

  protected addFiles(list: FileList | null): void {
    if (!list?.length) return;
    const incoming = Array.from(list).map((f) => ({ name: f.name, size: f.size }));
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
