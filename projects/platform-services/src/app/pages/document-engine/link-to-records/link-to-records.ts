import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ChevronLeft, ChevronRight, CircleCheck, ClipboardCheck, CloudUpload, Download, EllipsisVertical, Eye, Fan, FileText, Flame, FolderOpen, History, IdCard,
  Layers, Link, Link2, LucideAngularModule, LucideIconData, Network, Plus, RefreshCw, ScanSearch, ShieldCheck, UserRound, Wrench, X, Zap
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, num, toneOf } from '../../../kit';
import { CURRENT_USER, DOC_CRUMBS, DocEngineStore, DocEngineTabs, DocExtraView, DocView, docTitle, fileBadge, fileKind, fileSize, stamp } from '../document-engine-common';
import { DocEngineExtras } from '../document-engine-extras';
import {
  BizRecord, DOC_TYPES, INITIAL_FORM, KPI_SEED, LinkEvent, LinkForm, LinkStatus, LinkedDoc, MODULES, RECORDS, RELATED, ROWS_PER_PAGE, SEED_EVENTS,
  SEED_LINKS, TYPE_TONES
} from './link-to-records.data';

type InnerTab = 'docs' | 'history' | 'related';

const RECORD_ICONS: Record<BizRecord['icon'], LucideIconData> = { zap: Zap, fan: Fan, flame: Flame, wrench: Wrench, user: UserRound, badge: IdCard, search: ScanSearch };

function cloneForm(f: LinkForm): LinkForm {
  return { ...f, files: f.files.map((x) => ({ ...x })), tags: [...f.tags] };
}

@Component({
  selector: 'sps-document-link-to-records',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, DocEngineTabs, DocEngineExtras],
  templateUrl: './link-to-records.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../document-engine-common.css', './link-to-records.css']
})
export class LinkToRecordsPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(DocEngineStore);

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
  protected readonly modules = MODULES;
  protected readonly docTypes = DOC_TYPES;
  protected readonly rowsOptions = ROWS_PER_PAGE;
  protected readonly kpi = KPI_SEED;

  protected readonly view = signal<DocView>('main');
  protected readonly extraView = computed<DocExtraView | null>(() => {
    const v = this.view();
    return v === 'main' ? null : v;
  });

  protected readonly links = signal<LinkedDoc[]>(SEED_LINKS.map((l) => ({ ...l })));
  protected readonly events = signal<LinkEvent[]>(SEED_EVENTS.map((e) => ({ ...e })));

  /* ----- KPIs ----- */
  protected readonly totalLinked = computed(() => KPI_SEED.linkedDocs + this.links().length - SEED_LINKS.length);
  protected readonly recordsLinked = computed(() => {
    const now = new Set(this.links().map((l) => l.record)).size;
    const seed = new Set(SEED_LINKS.map((l) => l.record)).size;
    return KPI_SEED.recordsLinked + now - seed;
  });

  /* ----- Link form ----- */
  protected readonly form = signal<LinkForm>(cloneForm(INITIAL_FORM));
  protected readonly tried = signal(false);
  protected readonly dragOver = signal(false);
  protected readonly tagInput = signal('');
  protected readonly moduleRecords = computed(() => RECORDS.filter((r) => r.module === this.form().module));

  protected patchForm(patch: Partial<LinkForm>): void {
    this.form.update((f) => ({ ...f, ...patch }));
  }

  protected setModule(module: string): void {
    const first = RECORDS.find((r) => r.module === module);
    this.patchForm({ module, record: first?.id ?? '' });
    this.resetTable();
  }

  protected setRecord(id: string): void {
    this.patchForm({ record: id });
    this.resetTable();
  }

  protected addFiles(list: FileList | null): void {
    if (!list?.length) return;
    const incoming = Array.from(list).map((f) => ({ name: f.name, size: f.size }));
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
    this.form.set(cloneForm(INITIAL_FORM));
    this.tagInput.set('');
    this.tried.set(false);
    this.resetTable();
  }

  /* ----- Record panel ----- */
  protected readonly record = computed(() => RECORDS.find((r) => r.id === this.form().record) ?? null);
  protected readonly moduleDef = computed(() => MODULES.find((m) => m.name === this.record()?.module) ?? MODULES[0]);
  protected readonly recordIcon = computed(() => RECORD_ICONS[this.record()?.icon ?? 'zap']);
  protected readonly recordLinks = computed(() => this.links().filter((l) => l.record === this.form().record));
  protected readonly recordEvents = computed(() => this.events().filter((e) => e.record === this.form().record));
  protected readonly related = computed(() => RELATED.filter((r) => r.record === this.form().record));
  protected readonly tab = signal<InnerTab>('docs');

  protected refresh(): void {
    this.store.log('Refreshed', 'Linked documents', this.form().record);
    this.toast.show(`Linked documents for ${this.form().record} refreshed`);
  }

  /** Opens a related record when it is one we can show */
  protected openRelated(id: string): void {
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
    docs.forEach((d) => this.store.log('Downloaded', d.name, d.record));
    this.toast.show(docs.length === 1 ? `Downloading ${docs[0].name}` : `Downloading ${docs.length} documents as ZIP`);
  }

  protected setStatus(id: string, status: LinkStatus): void {
    this.menuFor.set(null);
    this.links.update((rows) => rows.map((l) => (l.id === id ? { ...l, status } : l)));
    const d = this.links().find((l) => l.id === id);
    if (d) this.events.update((ev) => [{ record: d.record, time: stamp(), user: CURRENT_USER, action: `Marked ${status}`, document: d.name }, ...ev]);
  }

  protected unlink(ids: string[]): void {
    this.menuFor.set(null);
    const gone = this.links().filter((l) => ids.includes(l.id));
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
