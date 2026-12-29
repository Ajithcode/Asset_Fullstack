import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { Alert, AlertCategory, AlertRule, AlertSeverity, AlertStatus, Channel } from './alert.model';

/**
 * Alerts & Notifications API of the WIP service (port 5440): /api/alert-masters (alerts, rules, channels).
 */

/** AlertResponse (camelCase) */
interface AlertDto {
  id: string;
  alertId: string;
  title: string;
  description: string | null;
  category: string;
  severity: string;
  relatedType: string | null;
  relatedId: string | null;
  relatedTo: string | null;
  location: string | null;
  time: string | null;
  status: string;
  allowedActions: string[] | null;
}

/** AlertRuleResponse */
interface RuleDto {
  id: string;
  ruleId: string;
  ruleName: string;
  condition: string;
  category: string;
  severity: string;
  enabled: boolean;
}

/** AlertChannelResponse */
interface ChannelDto {
  channel: string;
  enabled: boolean;
  recipients: string[] | null;
  minSeverity: string | null;
}

/** Tab counts that come with the list. */
export interface AlertTabs {
  active: number;
  acknowledged: number;
  inProgress: number;
  resolved: number;
  all: number;
  unresolved: number;
}

/** GET /api/alert-masters/summary */
export interface AlertSummary {
  critical: number;
  high: number;
  medium: number;
  low: number;
  resolvedToday: number;
  totalLast30Days: number;
  trend: { date: string; label: string; critical: number; high: number; medium: number; low: number; total: number }[];
  byCategory: { name: string; count: number; percent: number }[];
  byStatus: { name: string; count: number; percent: number }[];
}

/** An alert with its API id and the actions its status allows. */
export type ApiAlert = Alert & { uid?: string; allowed?: string[] };
export type ApiRule = AlertRule & { uid?: string; ruleId?: string };
export type ApiChannel = Channel & { channel?: string; recipients?: string[]; minSeverity?: string | null };

/** API channel name → screen key / label. */
const CHANNELS: Record<string, { key: string; label: string }> = {
  'In-App': { key: 'app', label: 'In-App Notification' },
  Email: { key: 'email', label: 'Email' },
  SMS: { key: 'sms', label: 'SMS' },
  'Mobile Push': { key: 'push', label: 'Mobile Push' },
  'Microsoft Teams': { key: 'teams', label: 'Microsoft Teams' },
  Slack: { key: 'slack', label: 'Slack' },
};

function toAlert(d: AlertDto): ApiAlert {
  return {
    uid: d.id,
    id: d.alertId,
    title: d.title,
    detail: d.description ?? '',
    category: d.category as AlertCategory,
    severity: d.severity as AlertSeverity,
    relatedTo: d.relatedTo ?? d.relatedId ?? '',
    location: d.location ?? '',
    at: localIso(d.time),
    status: d.status as AlertStatus,
    allowed: d.allowedActions ?? [],
  };
}

const toRule = (r: RuleDto): ApiRule => ({
  uid: r.id, ruleId: r.ruleId, name: r.ruleName, condition: r.condition, enabled: r.enabled, severity: r.severity as AlertSeverity, category: r.category as AlertCategory,
});

const toChannel = (c: ChannelDto): ApiChannel => ({
  key: CHANNELS[c.channel]?.key ?? c.channel, label: CHANNELS[c.channel]?.label ?? c.channel, enabled: c.enabled,
  channel: c.channel, recipients: c.recipients ?? [], minSeverity: c.minSeverity,
});

@Injectable({ providedIn: 'root' })
export class AlertNotificationApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/alert-masters`;

  /** Newest first, every status (pageSize 200 is the API cap). */
  list(): Observable<{ items: ApiAlert[]; tabs: AlertTabs | null }> {
    const params = new HttpParams().set('tab', 'all').set('sortBy', 'time').set('sortDir', 'desc').set('page', 1).set('pageSize', 200);
    return this.http
      .get<{ items: AlertDto[]; tabs?: AlertTabs }>(this.base, { params })
      .pipe(map((r) => ({ items: (r.items ?? []).map(toAlert), tabs: r.tabs ?? null })));
  }

  summary(): Observable<AlertSummary> {
    return this.http.get<AlertSummary>(`${this.base}/summary`);
  }

  /** PATCH /{id}/status — the API applies acknowledge / start / resolve / reopen. */
  setStatus(uid: string, status: AlertStatus): Observable<ApiAlert> {
    return this.http.patch<AlertDto>(`${this.base}/${encodeURIComponent(uid)}/status`, { status }).pipe(map(toAlert));
  }

  remove(uid: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(uid)}`);
  }

  /** POST /{id}/start — work begins on the alert (In Progress). */
  start(uid: string): Observable<ApiAlert> {
    return this.http.post<AlertDto>(`${this.base}/${encodeURIComponent(uid)}/start`, { note: null, userName: null }).pipe(map(toAlert));
  }

  /** POST /bulk-acknowledge or /bulk-resolve (BulkAlertRequest); alerts whose status does not allow it come back as skipped. */
  bulk(action: 'acknowledge' | 'resolve', uids: string[]): Observable<{ updated: number; skipped: string[] }> {
    return this.http.post<{ updated: number; skipped: string[] }>(`${this.base}/bulk-${action}`, { ids: uids, note: null, userName: null });
  }

  /** Server CSV (GET /export); tab is the API's list tab (all, unresolved, acknowledged, inprogress, resolved). */
  exportCsv(f: { tab: string; severity: string; category: string }): Observable<Blob> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.base}/export`, { params, responseType: 'blob' });
  }

  rules(): Observable<ApiRule[]> {
    return this.http.get<RuleDto[]>(`${this.base}/rules`).pipe(map((r) => (r ?? []).map(toRule)));
  }

  createRule(f: { name: string; condition: string; severity: string; category: string }): Observable<ApiRule> {
    return this.http
      .post<RuleDto>(`${this.base}/rules`, { ruleName: f.name.trim(), condition: f.condition.trim(), severity: f.severity, category: f.category, enabled: true })
      .pipe(map(toRule));
  }

  setRuleEnabled(uid: string, enabled: boolean): Observable<ApiRule> {
    return this.http.patch<RuleDto>(`${this.base}/rules/${encodeURIComponent(uid)}/enabled`, { enabled }).pipe(map(toRule));
  }

  channels(): Observable<ApiChannel[]> {
    return this.http.get<ChannelDto[]>(`${this.base}/channels`).pipe(map((r) => (r ?? []).map(toChannel)));
  }

  /** PUT /channels with the one channel changed; recipients and minimum severity are sent back unchanged. */
  saveChannel(c: ApiChannel, enabled: boolean): Observable<ApiChannel[]> {
    const body = { channels: [{ channel: c.channel ?? c.label, enabled, recipients: c.recipients ?? null, minSeverity: c.minSeverity ?? null }] };
    return this.http.put<ChannelDto[]>(`${this.base}/channels`, body).pipe(map((r) => (r ?? []).map(toChannel)));
  }
}
