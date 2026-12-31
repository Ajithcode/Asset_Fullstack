import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, catchError, concatMap, finalize, forkJoin, from, last, map, of, switchMap, tap, toArray } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { platformApi, platformError } from '../../shared/platform-api';
import { MODULE_GROUPS, ModuleConfig } from './all-modules/all-modules.data';
import {
  API_SCOPES, ApiAudit, ApiModuleRow, ApiNumberingSettings, ApiRule, ApiSequence, ApiSummary, ModuleInput, auditFromApi, moduleFromApi, moduleToApi, prefixFromApi, ruleFromApi,
  ruleToApi, sequenceFromApi, seriesFromApi, settingsFromApi, settingsToApi
} from './numbering-api';
import { AuditRow, NUMBERING_MODULES, NUMBERING_SETTINGS, NumberSeries, NumberingRule, NumberingSettings, PrefixRow, RuleStatus, SequenceRow } from './numbering-common.data';
import { SEQUENCE_SCOPES } from './numbering-format';

const API = platformApi('numbering-engine');

interface Page<T> { items: T[]; pages: number; }

/**
 * The Numbering Engine API for its three pages (api mode, `api`). A numbering rule, a configurable format and a module's
 * configuration are one record on the server, so every change is followed by reading them all again. In mock mode the
 * pages keep their sample data themselves and only the lists of choices come from here.
 */
/** GET numbers: one number issued through the API */
export interface ApiIssuedNumber {
  id: string; number: string; module: string; recordType: string; reference: string | null; source: string; ruleCode: string | null;
  issuedAt: string; issuedBy: string; status: string; voidReason: string | null; voidedBy: string | null; voidedAt: string | null;
}

@Injectable({ providedIn: 'root' })
export class NumberingStore {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);

  readonly api = !isMockMode();
  readonly rules = signal<NumberingRule[]>([]);
  readonly modules = signal<ModuleConfig[]>([]);
  readonly series = signal<NumberSeries[]>([]);
  readonly sequences = signal<SequenceRow[]>([]);
  readonly prefixes = signal<PrefixRow[]>([]);
  readonly audit = signal<AuditRow[]>([]);
  readonly settings = signal<NumberingSettings>(NUMBERING_SETTINGS);
  readonly summary = signal<ApiSummary>({ numberSeries: 0, numbersGenerated: 0 });
  /** Modules a rule can belong to, and the same list as groups of All Modules */
  readonly moduleNames = signal<string[]>(this.api ? [] : NUMBERING_MODULES);
  readonly moduleGroups = signal<string[]>(this.api ? [] : MODULE_GROUPS);
  readonly scopes = this.api ? API_SCOPES : SEQUENCE_SCOPES;

  /** Issued Numbers tab (api mode): numbers given out through the engine's API, newest first */
  readonly issued = signal<ApiIssuedNumber[]>([]);
  readonly issuedLoading = signal(false);

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly saving = signal(false);
  private started = false;
  private readonly rowIds = new Map<string, number>();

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
    this.loadPrefixes();
    this.http.get<ApiNumberingSettings>(`${API}/settings`).subscribe({ next: (s) => this.settings.set(settingsFromApi(s)), error: this.fail });
  }

  private read(): Observable<unknown> {
    return forkJoin({
      rules: this.all<ApiRule>('rules'), modules: this.all<ApiModuleRow>('modules/configuration'), summary: this.http.get<ApiSummary>(`${API}/rules/summary`),
      sequences: this.http.get<ApiSequence[]>(`${API}/sequences`), audit: this.http.get<ApiAudit[]>(`${API}/audit`),
      groups: this.http.get<{ groups: string[] }>(`${API}/modules/configuration/groups`)
    }).pipe(tap((r) => {
      const rules = r.rules.map(ruleFromApi);
      this.rules.set(rules);
      this.modules.set(r.modules.map((m) => moduleFromApi(m, this.rowId(m), rules.find((x) => x.id === m.id))));
      this.summary.set(r.summary);
      this.series.set(r.sequences.map(seriesFromApi));
      this.sequences.set(r.sequences.filter((s) => s.inPeriod).map(sequenceFromApi));
      this.audit.set(r.audit.map(auditFromApi));
      this.moduleNames.set(r.groups.groups);
      this.moduleGroups.set(r.groups.groups);
    }));
  }

  private all<T>(path: string): Observable<T[]> {
    const page = (n: number) => this.http.get<Page<T>>(`${API}/${path}`, { params: { page: n, pageSize: 200 } });
    return page(1).pipe(switchMap((first) => first.pages <= 1
      ? of(first.items)
      : forkJoin(Array.from({ length: first.pages - 1 }, (_, i) => page(i + 2))).pipe(map((rest) => [first, ...rest].flatMap((p) => p.items)))));
  }

  private rowId(m: ApiModuleRow): number {
    const key = `${m.moduleGroup}|${m.entity}`.toLowerCase();
    if (!this.rowIds.has(key)) this.rowIds.set(key, this.rowIds.size + 1);
    return this.rowIds.get(key)!;
  }

  // ---------- rules and formats ----------

  /** `status` left out: active, unless another rule already numbers the same records */
  createRule(r: Omit<NumberingRule, 'id' | 'status'> & { status?: RuleStatus }, done: (saved: NumberingRule) => void): void {
    this.run(this.http.post<ApiRule>(`${API}/rules`, { ...ruleToApi({ ...r, status: r.status ?? 'Active' }), status: r.status }), (saved) => done(ruleFromApi(saved)));
  }

  saveRule(r: NumberingRule, done: () => void): void {
    this.run(this.http.put<ApiRule>(`${API}/rules/${r.id}`, ruleToApi(r, this.rules().find((x) => x.id === r.id))), done);
  }

  duplicateRule(id: string, copy: { name: string; status: RuleStatus | 'Pending'; entity?: string }, done: (saved: NumberingRule) => void): void {
    this.run(this.http.post<ApiRule>(`${API}/rules/${id}/duplicate`, copy), (saved) => done(ruleFromApi(saved)));
  }

  /** One after another; stops at the first refusal, and the tables show what was done */
  setRuleStatus(ids: string[], status: RuleStatus, done: () => void): void {
    this.run(from(ids).pipe(concatMap((id) => this.http.post(`${API}/rules/${id}/${status === 'Active' ? 'activate' : 'deactivate'}`, {})), last(null, null)), done);
  }

  deleteRule(id: string, done: () => void): void {
    this.run(this.http.delete(`${API}/rules/${id}`), done);
  }

  // ---------- all modules ----------

  /** Changes the module's format, or gives it one; `done` gets its row's id */
  saveModule(row: ModuleConfig | null, f: ModuleInput, done: (rowId: number) => void): void {
    const rule = this.rules().find((r) => r.id === row?.ruleId);
    const body = moduleToApi(f, rule);
    this.run(rule ? this.http.put(`${API}/modules/configuration/${rule.id}`, body) : this.http.post(`${API}/modules/configuration`, body),
      () => done(this.rowId({ entity: body.moduleEntity, moduleGroup: body.moduleGroup } as ApiModuleRow)));
  }

  /** `done` gets the refusals, as "Module: reason" */
  importModules(rows: ModuleInput[], done: (refused: string[]) => void): void {
    this.run(from(rows).pipe(
      concatMap((f) => this.http.post(`${API}/modules/configuration`, moduleToApi(f)).pipe(map(() => ''), catchError((e) => of(`${f.module}: ${platformError(e)}`)))),
      toArray()), (results) => done(results.filter(Boolean)));
  }

  // ---------- sequences, prefixes, settings ----------

  /** `counter` left out: the sequence the rule's next number comes from */
  sequence(action: 'skip' | 'reset' | 'lock', s: { ruleId?: string; counter?: string; locked?: boolean }, done: () => void): void {
    this.run(this.http.post(`${API}/sequences/${action}`, s), done);
  }

  addPrefix(p: PrefixRow, done: () => void): void {
    this.run(this.http.post(`${API}/prefixes`, p), () => { this.loadPrefixes(); done(); });
  }

  removePrefix(p: PrefixRow, done: () => void): void {
    this.run(this.http.delete(`${API}/prefixes/${p.id}`), () => { this.loadPrefixes(); done(); });
  }

  private loadPrefixes(): void {
    this.http.get<PrefixRow[]>(`${API}/prefixes`).subscribe({ next: (p) => this.prefixes.set(p.map(prefixFromApi)), error: this.fail });
  }

  saveSettings(s: NumberingSettings, done: () => void): void {
    this.run(this.http.put<ApiNumberingSettings>(`${API}/settings`, settingsToApi(s)), (saved) => { this.settings.set(settingsFromApi(saved)); done(); });
  }

  // ---------- issued numbers ----------

  loadIssued(params: { search?: string; status?: string }): void {
    if (!this.api || typeof window === 'undefined') return;
    this.issuedLoading.set(true);
    const query: Record<string, string | number> = { limit: 200 };
    if (params.search) query['search'] = params.search;
    if (params.status) query['status'] = params.status;
    this.http.get<ApiIssuedNumber[]>(`${API}/numbers`, { params: query }).pipe(finalize(() => this.issuedLoading.set(false)))
      .subscribe({ next: (rows) => this.issued.set(rows), error: this.fail });
  }

  /** Voids an issued number with a reason; the list is read again by the caller */
  voidNumber(id: string, reason: string, done: () => void): void {
    this.run(this.http.post<ApiIssuedNumber>(`${API}/numbers/${id}/void`, { reason }), done);
  }

  // ---------- helpers ----------

  private readonly fail = (e: unknown): void => this.toast.show(platformError(e));

  /** One change at a time; then everything is read again (also after a refusal: some of it may have been done), then `ok` */
  private run<T>(call: Observable<T>, ok: (value: T) => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); return; }
    this.saving.set(true);
    call.pipe(
      map((value) => ({ value })),
      catchError((e) => { this.fail(e); return of(null); }),
      concatMap((r) => this.read().pipe(catchError((e) => { this.fail(e); return of(null); }), map(() => r))),
      finalize(() => this.saving.set(false))
    ).subscribe((r) => { if (r) ok(r.value); });
  }
}
