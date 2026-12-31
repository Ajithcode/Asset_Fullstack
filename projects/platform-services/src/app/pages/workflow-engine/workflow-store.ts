import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, catchError, concatMap, finalize, forkJoin, map, of, tap } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { batch, platformApi, platformError } from '../../shared/platform-api';
import type { ApprovalRequest } from './approvals/approvals.data';
import type { SlaPolicy, Violation } from './sla-escalation/sla-escalation.data';
import type { WorkflowInstance } from './tasks-instances/tasks-instances.data';
import type { WorkflowSettings } from './workflow-builder/workflow-builder.data';
import {
  ApiApprovalSummary, ApiBreach, ApiDefinition, ApiDefinitionRow, ApiDelegation, ApiGraph, ApiHistory, ApiIssue, ApiOptions, ApiOverview, ApiRule, ApiRunRow, ApiSetup, ApiTask,
  ApiTemplate, ApiVersion, FileRef, approvalFromApi, breachFromApi, definitionRow, delegationFromApi, historyFromApi, ruleFromApi, ruleToApi, runToInstance, settingsToApi, taskToInstance, utcOffset
} from './workflow-api';

const API = platformApi('workflow-engine');
/** The most rows a list shows (the server's limit) */
export const LIST_LIMIT = 1000;

/** The page that is open: what is read */
export type WorkflowPage = 'builder' | 'approvals' | 'tasks' | 'sla';

export interface DefinitionInput { name: string; module: string; type: string; description: string }

/**
 * Server data of the Workflow Engine pages (api mode; in mock mode the pages change their own sample data). Every change
 * goes to the server and what the page shows is read again.
 */
@Injectable({ providedIn: 'root' })
export class WorkflowStore {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);

  readonly api = !isMockMode();
  readonly options = signal<ApiOptions | null>(null);
  readonly modules = computed(() => this.options()?.modules ?? []);
  readonly people = computed(() => this.options()?.people ?? []);
  readonly calendars = computed(() => this.options()?.calendars ?? []);

  readonly setup = signal<ApiSetup | null>(null);
  private readonly definitions = signal<ApiDefinitionRow[]>([]);
  readonly workflows = computed(() => this.definitions().map(definitionRow));

  private readonly runs = signal<ApiRunRow[]>([]);
  private readonly tasks = signal<ApiTask[]>([]);
  /** When the lists were read: ages and time left count to here */
  readonly readAt = signal(Date.now());
  readonly approvals = computed(() => this.runs().map((r) => approvalFromApi(r, this.readAt())));
  readonly instances = computed(() =>
    [...this.runs().map((r) => runToInstance(r, this.readAt())), ...this.tasks().map(taskToInstance)].sort((a, b) => b.created.localeCompare(a.created)));
  readonly summary = signal<ApiApprovalSummary | null>(null);
  private readonly historyRows = signal<ApiHistory[]>([]);
  readonly history = computed(() => this.historyRows().map(historyFromApi));
  private readonly delegationRows = signal<ApiDelegation[]>([]);
  readonly delegations = computed(() => this.delegationRows().map(delegationFromApi));

  private readonly rules = signal<ApiRule[]>([]);
  readonly templates = signal<ApiTemplate[]>([]);
  readonly policies = computed(() => this.rules().map((r) => ruleFromApi(r, this.templates(), this.calendars())));
  readonly overview = signal<ApiOverview | null>(null);
  private readonly breaches = signal<ApiBreach[]>([]);
  readonly violations = computed(() => this.breaches().map((b) => breachFromApi(b, this.readAt())));

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly saving = signal(false);
  private page: WorkflowPage = 'builder';
  private loaded = false;
  private reading = 0;

  /** Text of an empty table: `none` once the server has answered */
  emptyText(none: string): string {
    return this.loading() ? 'Loading…' : this.error() ?? none;
  }

  /** Reads what a page shows; each page calls it when it opens */
  open(page: WorkflowPage, ok?: () => void): void {
    if (!this.api || typeof window === 'undefined') return;
    if (page !== this.page) { this.runs.set([]); this.loaded = false; }
    this.page = page;
    this.loading.set(true);
    this.error.set(null);
    const mine = this.reading + 1;
    this.read().pipe(finalize(() => { if (mine === this.reading) this.loading.set(false); })).subscribe({
      next: () => { if (mine === this.reading) ok?.(); },
      error: (e) => { if (mine === this.reading) { this.error.set(this.loaded ? null : platformError(e)); this.fail(e); } }
    });
  }

  private read(): Observable<unknown> {
    const mine = ++this.reading;  // a later read replaces this one
    const get = <T>(path: string, use: (v: T) => void, params: Record<string, string | number> = {}) => this.http.get<T>(`${API}/${path}`, { params }).pipe(map((v) => () => use(v)));
    const parts = [get<ApiOptions>('setup/options', (v) => this.options.set(v))];
    if (this.page === 'builder') {
      parts.push(get<ApiDefinitionRow[]>('definitions', (v) => this.definitions.set(v)), get<ApiSetup>('setup', (v) => this.setup.set(v)));
    } else if (this.page === 'approvals') {
      parts.push(
        get<ApiRunRow[]>('instances/rows', (v) => this.runs.set(v), { type: 'Approval Workflow', limit: LIST_LIMIT }), get<ApiHistory[]>('approvals/history', (v) => this.historyRows.set(v)),
        get<ApiApprovalSummary>('approvals/summary', (v) => this.summary.set(v), { utcOffsetMinutes: utcOffset() }), get<ApiDelegation[]>('delegations', (v) => this.delegationRows.set(v)));
    } else if (this.page === 'tasks') {
      parts.push(get<ApiRunRow[]>('instances/rows', (v) => this.runs.set(v), { limit: LIST_LIMIT }),
        get<{ items: ApiTask[] }>('task-instances', (v) => this.tasks.set(v.items), { limit: LIST_LIMIT }));
    } else {
      parts.push(
        get<ApiRule[]>('sla-rules', (v) => this.rules.set(v)), get<ApiTemplate[]>('escalation-templates', (v) => this.templates.set(v.filter((t) => t.status === 'Active'))),
        get<ApiOverview>('sla/overview', (v) => this.overview.set(v), { utcOffsetMinutes: utcOffset() }), get<ApiBreach[]>('sla/breaches', (v) => this.breaches.set(v)));
    }
    return forkJoin(parts).pipe(tap((all) => {
      if (mine !== this.reading) return;
      this.loaded = true;
      this.readAt.set(Date.now());
      all.forEach((use) => use());
    }));
  }

  // ---------- Workflow Builder ----------

  loadDefinition(id: string, ok: (d: ApiDefinition) => void): void {
    this.http.get<ApiDefinition>(`${API}/definitions/${id}`).subscribe({ next: ok, error: this.fail });
  }

  /** Published versions of a workflow, newest first */
  loadVersions(id: string, ok: (list: ApiVersion[]) => void): void {
    this.http.get<ApiVersion[]>(`${API}/definitions/${id}/versions`)
      .subscribe({ next: (list) => ok([...list].sort((a, b) => b.version - a.version)), error: this.fail });
  }

  /** One published version, with its design */
  loadVersion(id: string, version: number, ok: (v: ApiVersion) => void): void {
    this.http.get<ApiVersion>(`${API}/definitions/${id}/versions/${version}`).subscribe({ next: ok, error: this.fail });
  }

  createDefinition(f: DefinitionInput, ok: (d: ApiDefinition) => void): void {
    this.run(this.http.post<ApiDefinition>(`${API}/definitions`, this.definitionBody(f)), ok);
  }

  saveDefinition(d: ApiDefinition, f: DefinitionInput, draft: ApiGraph, ok: (d: ApiDefinition) => void): void {
    this.run(this.put(d, f, draft), ok);
  }

  /** `draft` null: nothing changed since the last save */
  publishDefinition(d: ApiDefinition, f: DefinitionInput, draft: ApiGraph | null, ok: (d: ApiDefinition) => void): void {
    const publish = this.http.post<unknown>(`${API}/definitions/${d.id}/publish`, {});
    this.run((draft ? this.put(d, f, draft).pipe(concatMap(() => publish)) : publish).pipe(concatMap(() => this.http.get<ApiDefinition>(`${API}/definitions/${d.id}`))), ok);
  }

  testRun(draft: ApiGraph, data: object, ok: (r: { passed: boolean; issues: ApiIssue[]; path: { name: string }[]; result: string | null }) => void): void {
    this.http.post<{ passed: boolean; issues: ApiIssue[]; path: { name: string }[]; result: string | null }>(`${API}/definitions/test-run`, { graph: draft, data }).subscribe({ next: ok, error: this.fail });
  }

  cloneDefinition(id: string, name: string, ok: () => void): void {
    this.run(this.http.post(`${API}/definitions/${id}/clone`, { name }), ok);
  }

  deleteDefinition(id: string, ok: () => void): void {
    this.run(this.http.delete(`${API}/definitions/${id}`), ok);
  }

  setActive(id: string, active: boolean, ok: () => void): void {
    this.run(this.http.post(`${API}/definitions/${id}/${active ? 'unarchive' : 'archive'}`, {}), ok);
  }

  importDefinitions(rows: DefinitionInput[], ok: (refused: string[]) => void): void {
    this.run(batch(rows, (r) => r.name, (r) => this.http.post(`${API}/definitions`, this.definitionBody(r))), ok);
  }

  saveSettings(s: WorkflowSettings, ok: () => void): void {
    this.run(this.http.put(`${API}/setup`, settingsToApi(s)), ok);
  }

  private definitionBody(f: DefinitionInput): object {
    return { name: f.name.trim(), module: f.module, workflowType: f.type, description: f.description.trim() || null };
  }

  private put(d: ApiDefinition, f: DefinitionInput, draft: ApiGraph): Observable<ApiDefinition> {
    const { recordType, triggerEvent, priority } = d;
    return this.http.put<ApiDefinition>(`${API}/definitions/${d.id}`, { ...this.definitionBody(f), recordType, triggerEvent, priority, draft });
  }

  // ---------- Approvals ----------

  decide(rows: ApprovalRequest[], outcome: 'Approved' | 'Rejected', remarks: string, ok: (refused: string[]) => void): void {
    const byTask = new Map(rows.map((r) => [r.taskId, r.no]));
    this.run(this.http.post<{ results: { taskId: string; done: boolean; error: string | null }[] }>(`${API}/approvals/decide`, { taskIds: [...byTask.keys()], outcome, remarks: remarks || null })
      .pipe(map((r) => r.results.filter((x) => !x.done).map((x) => `${byTask.get(x.taskId)}: ${x.error}`))), ok);
  }

  sendBack(r: ApprovalRequest, remarks: string, ok: () => void): void {
    this.run(this.http.post(`${API}/tasks/${r.taskId}/send-back`, { remarks }), ok);
  }

  resubmit(r: ApprovalRequest, remarks: string, ok: () => void): void {
    this.run(this.http.post(`${API}/approvals/${r.id}/resubmit`, { remarks }), ok);
  }

  submitRequest(body: object, ok: (r: { id: string; number: string }) => void): void {
    this.run(this.http.post<{ instance: { id: string; number: string } }>(`${API}/approvals`, body).pipe(map((r) => r.instance)), ok);
  }

  addDelegation(body: object, ok: () => void): void {
    this.run(this.http.post(`${API}/delegations`, { ...body, utcOffsetMinutes: utcOffset() }), ok);
  }

  endDelegation(id: string, ok: () => void): void {
    this.run(this.http.post(`${API}/delegations/${id}/end`, {}), ok);
  }

  // ---------- Tasks / Instances ----------

  createTasks(rows: { name: string; body: object }[], ok: (refused: string[]) => void): void {
    this.run(batch(rows, (r) => r.name, (r) => this.http.post(`${API}/task-instances`, r.body)), ok);
  }

  createTask(body: object, ok: (t: ApiTask) => void): void {
    this.run(this.http.post<ApiTask>(`${API}/task-instances`, body), ok);
  }

  advance(r: WorkflowInstance, ok: (t: ApiTask) => void): void {
    this.run(this.http.post<ApiTask>(`${API}/task-instances/${r.id}/advance`, {}), ok);
  }

  complete(rows: WorkflowInstance[], outcome: string | undefined, ok: (refused: string[]) => void): void {
    this.run(batch(rows, (r) => r.no, (r) => (r.source === 'run'
      ? this.http.post(`${API}/tasks/${r.taskId}/decide`, { outcome: outcome ?? r.outcomes?.[0] }) : this.http.post(`${API}/task-instances/${r.id}/complete`, {}))), ok);
  }

  cancel(r: WorkflowInstance, ok: () => void): void {
    this.run(this.http.post(`${API}/${r.source === 'run' ? 'instances' : 'task-instances'}/${r.id}/cancel`, r.source === 'run' ? { reason: 'Cancelled in Tasks / Instances' } : {}), ok);
  }

  reassign(r: WorkflowInstance, assignee: string, ok: () => void): void {
    this.run(r.source === 'run' ? this.http.post(`${API}/tasks/${r.taskId}/reassign`, { users: [assignee], roles: [], reason: 'Reassigned in Tasks / Instances' })
      : this.http.post(`${API}/task-instances/${r.id}/reassign`, { assignee }), ok);
  }

  // ---------- Comments and files (of runs and tasks) ----------

  comment(r: WorkflowInstance, text: string, ok: () => void): void {
    this.run(this.http.post(`${this.notes(r)}/comments`, { text }), ok);
  }

  attach(r: { id: string; source?: string }, files: File[], ok: (refused: string[]) => void): void {
    const body = new FormData();
    files.forEach((f) => body.append('files', f, f.name));
    this.run(this.http.post<{ failed: { fileName: string; error: string }[] }>(`${this.notes(r)}/attachments`, body).pipe(map((x) => x.failed.map((f) => `${f.fileName}: ${f.error}`))), ok);
  }

  removeFile(r: { id: string; source?: string }, file: FileRef, ok: () => void): void {
    this.run(this.http.delete(`${this.notes(r)}/attachments/${file.id}`), ok);
  }

  download(r: { id: string; source?: string }, file: FileRef): void {
    this.http.get(`${this.notes(r)}/attachments/${file.id}`, { responseType: 'blob' }).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = file.name;
        a.click();
        URL.revokeObjectURL(url);
      },
      error: this.fail
    });
  }

  private notes(r: { id: string; source?: string }): string {
    return `${API}/${r.source === 'task' ? 'task-instances' : 'instances'}/${r.id}`;
  }

  // ---------- SLA & Escalation ----------

  savePolicy(p: SlaPolicy, ok: (id: string) => void): void {
    const body = ruleToApi(p, this.rules().find((r) => r.id === p.id), this.policies().find((x) => x.id === p.id));
    this.run(p.id ? this.http.put<ApiRule>(`${API}/sla-rules/${p.id}`, body) : this.http.post<ApiRule>(`${API}/sla-rules`, body), (r) => ok(r.id));
  }

  deletePolicy(id: string, ok: () => void): void {
    this.run(this.http.delete(`${API}/sla-rules/${id}`), ok);
  }

  escalate(v: Violation, ok: (r: { level: number; levelName: string }) => void): void {
    this.run(this.http.post<{ level: number; levelName: string }>(`${API}/sla/tasks/${v.id}/escalate`, {}), ok);
  }

  resolve(v: Violation, ok: () => void): void {
    this.run(this.http.post(`${API}/sla/tasks/${v.id}/resolve`, {}), ok);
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
      finalize(() => { this.saving.set(false); this.loading.set(false); })
    ).subscribe((r) => { if (r) ok(r.value); });
  }
}
