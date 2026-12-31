import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, catchError, concatMap, finalize, forkJoin, map, of, tap } from 'rxjs';
import { DateScopeService, isMockMode } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { batch, platformApi, platformError } from '../../shared/platform-api';
import type { Channel, DeliveryLog, ScheduledNotification } from './common/notification-common.data';
import type { ChannelSettings } from './channels/channels.data';
import type { VersionEntry } from './templates/templates.data';
import {
  ApiDaily, ApiEscalationRule, ApiEscalationSummary, ApiEventRule, ApiEventSummary, ApiHistoryEntry, ApiMessage, ApiOptions, ApiRule, ApiRuleSummary, ApiSchedule, ApiSetup, ApiTemplate,
  ApiTestResult, ApiVersion, escalationFromApi, eventRuleFromApi, logFromApi, ruleFromApi, scheduleFromApi, settingsToApi, templateFromApi, utcOffset, versionFromApi, when
} from './notification-api';

const API = platformApi('notification-engine');
/** The most rows a list shows (the server's limit) */
const LIST = { pageSize: 1000 };
/** The period the headline figures of the Email / SMS / In-App page cover */
export const SUMMARY_DAYS = 30;

/** The page that is open, and the shared tab on it: what is read */
export type NotificationPage = 'channels' | 'templates' | 'event-rules' | 'escalation-rules';
export type NotificationTab = 'logs' | 'schedules';
/** The lists whose records are saved, switched and deleted alike */
export type NotificationList = 'notification-rules' | 'event-rules' | 'escalation-rules' | 'templates' | 'schedules';
interface Named { id?: string; name: string }

/** POST rules/test: one rule an event would fire, whom it would tell and with what wording (nothing is sent) */
export interface ApiRuleTestResult {
  ruleId: string; ruleName: string; channels: string[]; templateCode: string | null; escalationPolicyCode: string | null; inAppUsers: string[]; inAppRoles: string[];
  emails: string[]; smsNumbers: string[]; unreachable: string[];
  wording: { title: string; message: string | null; emailSubject: string; emailBody: string; smsText: string; templateCode: string | null } | null;
  warnings: string[];
}

/** GET alerts: an escalation alert (an event a rule escalates until someone acknowledges or resolves it) */
export interface ApiAlert {
  id: string; number: string; title: string; severity: string; eventType: string; sourceModule: string; reference: string | null; assetId: string | null; link: string | null;
  ruleName: string; policyCode: string; status: string; level: number; levels: number; raisedAt: string; nextEscalationAt: string | null;
  acknowledgedBy: string | null; acknowledgedAt: string | null; resolvedBy: string | null; resolvedAt: string | null; revision: number;
}

/**
 * Server data of the Notification Engine pages (api mode; in mock mode the pages change their own sample data). Every
 * change goes to the server and what the page shows is read again.
 */
@Injectable({ providedIn: 'root' })
export class NotificationStore {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  private readonly dates = inject(DateScopeService);

  readonly api = !isMockMode();
  readonly options = signal<ApiOptions | null>(null);
  readonly modules = computed(() => this.options()?.modules ?? []);
  /** Who a rule, a level or a schedule can name: the groups, roles and people ("Requestor" … only where an event names them) */
  readonly everyone = computed(() => this.reachable(this.options()?.groups ?? []));
  readonly fixedPeople = computed(() => this.reachable(this.options()?.teams ?? []));

  private readonly ruleRows = signal<ApiRule[]>([]);
  readonly rules = computed(() => this.ruleRows().map(ruleFromApi));
  readonly ruleSummary = signal<ApiRuleSummary | null>(null);
  readonly daily = signal<ApiDaily | null>(null);
  readonly setup = signal<ApiSetup | null>(null);

  private readonly templateRows = signal<ApiTemplate[]>([]);
  readonly templates = computed(() => this.templateRows().map(templateFromApi));
  private readonly versionRows = signal<ApiVersion[]>([]);
  readonly versions = computed(() => this.versionRows().map(versionFromApi));

  private readonly eventRows = signal<ApiEventRule[]>([]);
  readonly eventRules = computed(() => this.eventRows().map(eventRuleFromApi));
  readonly eventSummary = signal<ApiEventSummary | null>(null);
  /** History of the event rule that is shown */
  readonly history = signal<{ id: string; entries: { time: string; text: string; ok: boolean }[] } | null>(null);

  private readonly escalationRows = signal<ApiEscalationRule[]>([]);
  readonly escalationRules = computed(() => this.escalationRows().map(escalationFromApi));
  readonly escalationSummary = signal<ApiEscalationSummary | null>(null);

  private readonly messages = signal<ApiMessage[]>([]);
  readonly logs = computed(() => this.messages().map(logFromApi));
  private readonly scheduleRows = signal<ApiSchedule[]>([]);
  readonly schedules = computed(() => this.scheduleRows().map(scheduleFromApi));
  /** The latest messages of one notification rule (its Delivery tab) */
  readonly ruleLogs = signal<{ id: string; rows: DeliveryLog[] } | null>(null);

  /** Escalation › Alerts (api mode): read when that tab opens */
  readonly alerts = signal<ApiAlert[]>([]);
  readonly alertsLoading = signal(false);
  readonly alertsError = signal<string | null>(null);
  private alertStatus = '';

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly saving = signal(false);
  private page: NotificationPage = 'channels';
  private tab: NotificationTab | null = null;
  private loaded = false;
  private reading = 0;

  /** Text of an empty table: `none` once the server has answered */
  emptyText(none: string): string {
    return this.loading() ? 'Loading…' : this.error() ?? none;
  }

  /** Said under an event no module sends today (or one the catalogue doesn't know) */
  eventNote(label: string): string {
    const event = this.options()?.events.find((e) => e.label === label || e.code === label);
    return !this.api || !label || !this.options() || event?.published ? '' : event ? 'No module sends this event yet: nothing goes out until one does.' : 'This event is not in the catalogue.';
  }

  private reachable(groups: string[]): { value: string; label: string }[] {
    const o = this.options();
    const seen = new Set<string>();
    return [...[...groups, ...(o?.roles ?? [])].map((r) => ({ value: r, label: r })), ...(o?.people ?? []).map((p) => ({ value: p.key, label: p.role ? `${p.name} (${p.role})` : p.name }))]
      .filter((x) => !seen.has(x.value.toLowerCase()) && !!seen.add(x.value.toLowerCase()));
  }

  /** Reads what a page shows; each page calls it when it opens */
  open(page: NotificationPage): void {
    if (page !== this.page) this.loaded = false;
    this.page = page;
    this.tab = null;
    this.refresh();
  }

  /** The Schedule-Based or Delivery Logs tab was opened (null: left) */
  openTab(tab: NotificationTab | null): void {
    this.tab = tab;
    if (tab) this.refresh();
  }

  refresh(): void {
    if (!this.api || typeof window === 'undefined') return;
    this.loading.set(true);
    this.error.set(null);
    const mine = this.reading + 1;
    this.read().pipe(finalize(() => { if (mine === this.reading) this.loading.set(false); })).subscribe({
      error: (e) => { if (mine === this.reading) { this.error.set(this.loaded ? null : platformError(e)); this.fail(e); } }
    });
  }

  private read(): Observable<unknown> {
    const mine = ++this.reading;  // a later read replaces this one
    const get = <T>(path: string, use: (v: T) => void, params: Record<string, string | number> = {}) => this.http.get<T>(`${API}/${path}`, { params }).pipe(map((v) => () => use(v)));
    const list = <T>(path: string, use: (v: T[]) => void) => get<{ items: T[] }>(path, (v) => use(v.items), LIST);
    const parts = [get<ApiOptions>('options', (v) => this.options.set(v))];
    if (this.page === 'channels') {
      parts.push(
        list<ApiRule>('notification-rules', (v) => this.ruleRows.set(v)), get<ApiRuleSummary>('notification-rules/summary', (v) => this.ruleSummary.set(v), { days: SUMMARY_DAYS }),
        get<ApiDaily>('messages/daily', (v) => this.daily.set(v), { days: 7, utcOffsetMinutes: utcOffset() }), get<ApiSetup>('channels/setup', (v) => this.setup.set(v)),
        list<ApiTemplate>('templates/board', (v) => this.templateRows.set(v)));
    } else if (this.page === 'templates') {
      parts.push(list<ApiTemplate>('templates/board', (v) => this.templateRows.set(v)), get<ApiVersion[]>('templates/versions', (v) => this.versionRows.set(v)));
    } else if (this.page === 'event-rules') {
      parts.push(list<ApiEventRule>('event-rules', (v) => this.eventRows.set(v)), get<ApiEventSummary>('event-rules/summary', (v) => this.eventSummary.set(v)));
    } else {
      parts.push(list<ApiEscalationRule>('escalation-rules', (v) => this.escalationRows.set(v)),
        get<ApiEscalationSummary>('escalation-rules/summary', (v) => this.escalationSummary.set(v), { days: 7 }));
    }
    if (this.tab === 'schedules') parts.push(get<ApiSchedule[]>('schedules', (v) => this.scheduleRows.set(v)));
    if (this.tab === 'logs') {
      const range = this.dates.range();
      parts.push(get<ApiMessage[]>('messages', (v) => this.messages.set(v), { limit: 1000, ...(range && isFinite(range[0]) ? { from: iso(range[0]) } : {}), ...(range && isFinite(range[1]) ? { to: iso(range[1]) } : {}) }));
    }
    return forkJoin(parts).pipe(tap((all) => {
      if (mine !== this.reading) return;
      this.loaded = true;
      all.forEach((use) => use());
    }));
  }

  /** The Delivery tab of a notification rule */
  loadRuleLogs(id: string): void {
    this.http.get<ApiMessage[]>(`${API}/messages`, { params: { ruleId: id, limit: 20 } }).subscribe({ next: (v) => this.ruleLogs.set({ id, rows: v.map(logFromApi) }), error: this.fail });
  }

  /** The History tab of an event rule */
  loadHistory(id: string): void {
    this.http.get<{ entries: ApiHistoryEntry[] }>(`${API}/event-rules/${id}/history`).subscribe({
      next: (v) => this.history.set({ id, entries: v.entries.map((e) => ({ time: when(e.at), text: e.text, ok: e.ok })) }), error: this.fail
    });
  }

  // ---------- records ----------

  /** Creates (no `id`) or changes a record; `ok` gets what the server saved */
  save(list: NotificationList, id: string | null | undefined, body: object, ok: (saved: { id: string; code?: string }) => void): void {
    this.run(id ? this.http.put<{ id: string }>(`${API}/${list}/${id}`, body) : this.http.post<{ id: string }>(`${API}/${list}`, body), ok);
  }

  /** Creates several (imports); `ok` gets the refusals as "name: reason" */
  create(list: NotificationList, rows: { name: string; body: object }[], ok: (refused: string[]) => void): void {
    this.run(batch(rows, (r) => r.name, (r) => this.http.post(`${API}/${list}`, r.body)), ok);
  }

  setStatus(list: NotificationList, rows: Named[], status: string, ok: (refused: string[]) => void): void {
    this.one(rows, (r) => this.http.post(`${API}/${list}/${r.id}/status`, { status }), ok);
  }

  remove(list: NotificationList, rows: Named[], ok: (refused: string[]) => void): void {
    this.one(rows, (r) => this.http.delete(`${API}/${list}/${r.id}`), ok);
  }

  /** Sends the record's message to the person who is signed in, and nobody else */
  test(list: NotificationList, id: string): void {
    this.run(this.http.post<ApiTestResult>(`${API}/${list}/${id}/test`, {}), (r) => this.toast.show(`Test to you: ${r.text}`));
  }

  // ---------- channels, templates, messages ----------

  saveSettings(s: ChannelSettings, ok: () => void): void {
    this.run(this.http.put(`${API}/channels/setup`, settingsToApi(s)), ok);
  }

  testChannel(channel: Channel): void {
    this.http.post<{ sent: boolean; error: string | null }>(`${API}/channels/test`, { channel }).subscribe({
      next: (r) => this.toast.show(r.sent ? `Test ${channel} message sent to you` : `Test ${channel} not sent: ${r.error}`), error: this.fail
    });
  }

  addCategory(c: { name: string; description: string }, ok: () => void): void {
    this.run(this.http.post(`${API}/templates/categories`, c), ok);
  }

  removeCategory(name: string, ok: () => void): void {
    this.run(this.http.delete(`${API}/templates/categories`, { params: { name } }), ok);
  }

  restore(v: VersionEntry, ok: (saved: { code: string; revision: number }) => void): void {
    this.run(this.http.post<{ code: string; revision: number }>(`${API}/templates/${v.templateId}/versions/${v.version}/restore`, {}), ok);
  }

  /** Sends a failed message again, or a held one now */
  resend(log: DeliveryLog, ok: () => void): void {
    this.run(this.http.post(`${API}/messages/${log.id}/retry`, {}), ok);
  }

  toggleSchedule(s: ScheduledNotification, ok: () => void): void {
    this.run(this.http.post(`${API}/schedules/${s.id}/status`, { status: s.status === 'Active' ? 'Paused' : 'Active' }), ok);
  }

  /** Dry run of an event: which rules it would fire and whom they would tell; nothing is saved or sent */
  testEvent(body: { eventType: string; sourceModule: string | null; severity: string; title: string; message: string | null }, ok: (results: ApiRuleTestResult[]) => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); return; }
    this.saving.set(true);
    this.http.post<ApiRuleTestResult[]>(`${API}/rules/test`, body).pipe(finalize(() => this.saving.set(false))).subscribe({ next: ok, error: this.fail });
  }

  // ---------- escalation alerts ----------

  /** Alerts with this status ('' = all, newest first; the server's limit is 200) */
  loadAlerts(status = this.alertStatus): void {
    if (!this.api || typeof window === 'undefined') return;
    this.alertStatus = status;
    this.alertsLoading.set(true);
    this.http.get<ApiAlert[]>(`${API}/alerts`, { params: { limit: 200, ...(status ? { status } : {}) } }).pipe(finalize(() => this.alertsLoading.set(false))).subscribe({
      next: (rows) => { if (status === this.alertStatus) { this.alerts.set(rows); this.alertsError.set(null); } },
      error: (e) => { this.alertsError.set(platformError(e)); this.fail(e); }
    });
  }

  /** Acknowledge (remarks optional) or resolve (remarks required) an alert, then read the alerts again */
  alertAction(alert: ApiAlert, action: 'acknowledge' | 'resolve', remarks: string, ok: () => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); return; }
    this.saving.set(true);
    this.http.post<ApiAlert>(`${API}/alerts/${alert.id}/${action}`, { remarks: remarks.trim() || null }).pipe(finalize(() => this.saving.set(false))).subscribe({
      next: () => { ok(); this.loadAlerts(); },
      error: (e) => { this.fail(e); this.loadAlerts(); }
    });
  }

  // ---------- helpers ----------

  private readonly fail = (e: unknown): void => this.toast.show(platformError(e));

  /** One row: its refusal is shown by itself; several: one after another, with the refusals given to `ok` */
  private one(rows: Named[], call: (row: Named) => Observable<unknown>, ok: (refused: string[]) => void): void {
    this.run(rows.length === 1 ? call(rows[0]!).pipe(map(() => [] as string[])) : batch(rows, (r) => r.name, call), ok);
  }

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

const iso = (ms: number): string => new Date(ms).toISOString();
