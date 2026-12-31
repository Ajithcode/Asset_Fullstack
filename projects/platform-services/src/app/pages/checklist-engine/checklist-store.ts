import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, catchError, concatMap, finalize, forkJoin, map, of, switchMap, tap } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { batch, platformApi, platformError } from '../../shared/platform-api';
import {
  API_ITEM_TYPES, ApiDraft, ApiHistory, ApiItem, ApiModuleUsage, ApiTemplate, ApiTransfer, ApiUsage, ApiVersion, TemplateBody, historyFromApi, itemFromApi, itemToApi,
  templateFromApi
} from './checklist-api';
import { APPLICABLE_TO, CATEGORIES, ChecklistTemplate, FREQUENCIES, HistoryEntry, ITEM_TYPES, TEMPLATES, localIso } from './checklist-common';
import { ChecklistItem } from './checklist-items/checklist-items.data';

const API = platformApi('checklist-engine');

interface Options { applicableTo: string[]; frequencies: string[]; modules: string[]; }

/** What the detail panel shows of one template */
/** A problem the server finds in a template's draft */
export interface TemplateIssue { severity: 'Error' | 'Warning'; itemKey: string | null; message: string }
export interface TemplateDetail {
  id: string; draft: ApiDraft; usage: ApiUsage[]; history: HistoryEntry[];
  /** Problems in the draft, and library items changed since they were copied into it */
  issues: TemplateIssue[]; outdated: string[];
}

/**
 * Checklist items, templates and categories for the three pages. In api mode (`api`) every change goes to the server and
 * everything is read again; in mock mode the pages change the sample data themselves.
 */
@Injectable({ providedIn: 'root' })
export class ChecklistStore {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);

  readonly api = !isMockMode();
  readonly templates = signal<ChecklistTemplate[]>(this.api ? [] : TEMPLATES);
  readonly categories = signal<{ name: string; description: string }[]>(this.api ? [] : CATEGORIES);
  readonly items = signal<ChecklistItem[]>([]);
  readonly usage = signal<ApiModuleUsage[]>([]);
  readonly transfers = signal<ApiTransfer[]>([]);
  readonly options = signal<Options>(this.api ? { applicableTo: [], frequencies: [], modules: [] } : { applicableTo: APPLICABLE_TO, frequencies: FREQUENCIES, modules: [] });
  /** Code the next item gets (shown on its form) */
  readonly nextItemCode = signal('');
  readonly detail = signal<TemplateDetail | null>(null);
  readonly types = this.api ? API_ITEM_TYPES : ITEM_TYPES;

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly saving = signal(false);
  private started = false;
  private detailId = '';
  private apiItems = new Map<string, ApiItem>();

  /** Text of an empty table: `none` once the server has answered */
  emptyText(none: string): string {
    return this.loading() ? 'Loading…' : this.error() ?? none;
  }

  /** Loads everything the pages share, once; pages call it when they open */
  load(): void {
    if (!this.api || this.started || typeof window === 'undefined') return;
    this.started = true;
    this.loading.set(true);
    this.error.set(null);
    this.read().pipe(finalize(() => this.loading.set(false))).subscribe({
      error: (e) => { this.error.set(platformError(e)); this.started = false; this.fail(e); }  // reopening the page tries again
    });
  }

  private read(): Observable<unknown> {
    return forkJoin({
      items: this.allItems(), templates: this.http.get<ApiTemplate[]>(`${API}/templates`), versions: this.http.get<ApiVersion[]>(`${API}/templates/versions`),
      options: this.http.get<Options>(`${API}/templates/options`),
      categories: this.http.get<{ name: string; description: string | null }[]>(`${API}/categories`, { params: { status: 'Active' } }),
      usage: this.http.get<ApiModuleUsage[]>(`${API}/module-usage`), transfers: this.http.get<ApiTransfer[]>(`${API}/transfers`),
      next: this.http.get<{ code: string | null }>(`${API}/items/next-code`)
    }).pipe(tap((r) => {
      this.apiItems = new Map(r.items.map((i) => [i.id, i]));
      this.items.set(r.items.map(itemFromApi).reverse());  // newest code first
      this.templates.set(r.templates.map((t) => templateFromApi(t, r.versions)).sort((a, b) => b.updated.localeCompare(a.updated)));
      this.options.set(r.options);
      this.categories.set(r.categories.map((c) => ({ name: c.name, description: c.description ?? '—' })));
      this.usage.set(r.usage);
      this.transfers.set(r.transfers.map((t) => ({ ...t, at: t.at ? localIso(new Date(t.at)) : null })));
      this.nextItemCode.set(r.next.code ?? '');
    }));
  }

  private allItems(): Observable<ApiItem[]> {
    const size = 200;
    const page = (n: number) => this.http.get<{ items: ApiItem[]; total: number }>(`${API}/items`, { params: { page: n, pageSize: size } });
    return page(1).pipe(switchMap((first) => first.total <= size
      ? of(first.items)
      : forkJoin(Array.from({ length: Math.ceil(first.total / size) - 1 }, (_, i) => page(i + 2))).pipe(map((rest) => [first, ...rest].flatMap((p) => p.items)))));
  }

  // ---------- items ----------

  createItem(f: ChecklistItem, done: (saved: ChecklistItem) => void): void {
    this.run(this.http.post<ApiItem>(`${API}/items`, itemToApi(f)), (saved) => done(itemFromApi(saved)));
  }

  saveItem(f: ChecklistItem, done: (saved: ChecklistItem) => void): void {
    this.run(this.http.put<ApiItem>(`${API}/items/${f.id}`, itemToApi(f, this.apiItems.get(f.id))), (saved) => done(itemFromApi(saved)));
  }

  /** The copy keeps what the form does not show too, such as weight and failure action */
  duplicateItem(id: string, name: string, done: (saved: ChecklistItem) => void): void {
    const i = this.apiItems.get(id);
    if (!i) return;
    const body = { name, definition: i.definition, category: i.category, tags: i.tags, modules: i.modules, status: i.active ? 'Active' : 'Inactive' };
    this.run(this.http.post<ApiItem>(`${API}/items`, body), (saved) => done(itemFromApi(saved)));
  }

  setItemsActive(items: ChecklistItem[], active: boolean, done: (refused: string[]) => void): void {
    this.run(batch(items, (i) => i.code, (i) => this.http.put(`${API}/items/${i.id}`, { active })), done);
  }

  deleteItem(id: string, done: () => void): void {
    this.run(this.http.delete(`${API}/items/${id}`), done);
  }

  importItems(rows: ChecklistItem[], done: (refused: string[]) => void): void {
    this.run(batch(rows, (i) => i.name, (i) => this.http.post(`${API}/items`, itemToApi(i))), done);
  }

  // ---------- templates ----------

  /** Items, usage and history of the selected template */
  loadDetail(id: string): void {
    if (!this.api) return;
    this.detailId = id;
    if (this.detail()?.id !== id) this.detail.set(null);
    if (!id) return;
    forkJoin({
      template: this.http.get<{ draft: ApiDraft; issues: TemplateIssue[]; outdatedLibraryItems: string[] }>(`${API}/templates/${id}`),
      usage: this.http.get<ApiUsage[]>(`${API}/templates/${id}/usage`), history: this.http.get<ApiHistory[]>(`${API}/templates/${id}/history`)
    }).subscribe({
      next: (r) => {
        if (this.detailId !== id) return;
        this.detail.set({
          id, draft: r.template.draft, usage: r.usage, history: r.history.map(historyFromApi), issues: r.template.issues ?? [], outdated: r.template.outdatedLibraryItems ?? []
        });
      },
      error: this.fail
    });
  }

  /** The draft as it is now, for the edit form */
  getDraft(id: string, done: (draft: ApiDraft) => void): void {
    this.http.get<{ draft: ApiDraft }>(`${API}/templates/${id}`).subscribe({ next: (t) => done(t.draft), error: this.fail });
  }

  /** Checks the saved draft as publishing would */
  validateTemplate(id: string, done: (issues: TemplateIssue[]) => void): void {
    this.http.post<TemplateIssue[]>(`${API}/templates/${id}/validate`, {}).subscribe({
      next: (issues) => {
        const d = this.detail();
        if (d?.id === id) this.detail.set({ ...d, issues });
        done(issues);
      },
      error: this.fail
    });
  }

  /** Copies the library's current definitions into the draft (library items only) */
  refreshItems(id: string, done: () => void): void {
    this.run(this.http.post(`${API}/templates/${id}/refresh-items`, {}), done);
  }

  createTemplate(body: TemplateBody, done: (id: string) => void): void {
    this.run(this.http.post<{ template: ApiTemplate }>(`${API}/templates`, body), (r) => done(r.template.id));
  }

  saveTemplate(id: string, body: TemplateBody, done: () => void): void {
    this.run(this.http.put(`${API}/templates/${id}`, body), done);
  }

  duplicateTemplate(id: string, name: string, done: (id: string) => void): void {
    this.run(this.http.post<{ template: ApiTemplate }>(`${API}/templates/${id}/clone`, { name }), (r) => done(r.template.id));
  }

  /** Makes the draft the live version; `version` left out: the label the draft has */
  publish(id: string, version: string | undefined, done: (label: string) => void): void {
    this.run(this.http.post<{ template: ApiTemplate }>(`${API}/templates/${id}/publish`, { version }), (r) => done(r.template.version));
  }

  /** A template that was never published is published to make it active */
  toggleTemplate(t: ChecklistTemplate, done: () => void): void {
    const action = t.status === 'Active' ? 'archive' : t.published ? 'unarchive' : 'publish';
    this.run(this.http.post(`${API}/templates/${t.id}/${action}`, {}), done);
  }

  deleteTemplates(list: ChecklistTemplate[], done: (refused: string[]) => void): void {
    this.run(batch(list, (t) => t.name, (t) => this.http.delete(`${API}/templates/${t.id}`)), done);
  }

  importTemplates(file: string, rows: TemplateBody[], done: (refused: string[]) => void): void {
    this.run(batch(rows, (t) => t.name, (t) => this.http.post(`${API}/templates`, t)).pipe(concatMap((refused) => {
      const imported = rows.length - refused.length;
      return this.http.post(`${API}/transfers`, { file, direction: 'Import', rows: imported, failed: !imported }).pipe(
        catchError((e) => { this.fail(e); return of(null); }), map(() => refused));
    })), done);
  }

  recordExport(file: string, rows: number): void {
    this.http.post<ApiTransfer>(`${API}/transfers`, { file, direction: 'Export', rows }).subscribe({
      next: (t) => this.transfers.update((list) => [{ ...t, at: t.at ? localIso(new Date(t.at)) : null }, ...list]), error: this.fail
    });
  }

  addCategory(c: { name: string; description: string }, done: () => void): void {
    this.run(this.http.post(`${API}/categories`, c), done);
  }

  // ---------- modules a template is reused in ----------

  saveMapping(id: string, body: { templateName?: string; category?: string; status?: string; modules: string[] }, done: () => void): void {
    this.run(this.http.put(`${API}/module-mappings/${id}`, body), done);
  }

  removeMapping(id: string, done: () => void): void {
    this.run(this.http.delete(`${API}/module-mappings/${id}`), done);
  }

  // ---------- helpers ----------

  private readonly fail = (e: unknown): void => this.toast.show(platformError(e));

  /** One change at a time; then everything is read again (also after a refusal), then `ok` */
  private run<T>(call: Observable<T>, ok: (value: T) => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); return; }
    this.saving.set(true);
    call.pipe(
      map((value) => ({ value })),
      catchError((e) => { this.fail(e); return of(null); }),
      concatMap((r) => this.read().pipe(catchError((e) => { this.fail(e); return of(null); }), map(() => r))),
      finalize(() => this.saving.set(false))
    ).subscribe((r) => {
      if (this.detailId && this.templates().some((t) => t.id === this.detailId)) this.loadDetail(this.detailId);
      if (r) ok(r.value);
    });
  }
}
