import { dateTimeLabel } from '../../kit/format';
import type { Channel, DeliveryLog, ScheduledNotification } from './common/notification-common.data';
import type { ChannelSettings, NotificationRule } from './channels/channels.data';
import type { NotificationTemplate, VersionEntry } from './templates/templates.data';
import type { Condition, EventRule } from './event-based/event-based.data';
import type { EscalationRule } from './escalation/escalation.data';

/* What the Notification Engine API gives and takes (api/notification-engine), and the pages' records from it. */

export interface ApiEvent { module: string; code: string; label: string; category: string; published: boolean }
export interface ApiPlaceholder { token: string; label: string; description: string; sample: string; module: string }
export interface ApiOptions {
  modules: string[];
  events: ApiEvent[];
  eventCategories: string[];
  conditionFields: { key: string; label: string }[];
  /** Requestor, Assignee, Supervisor (known from the event) and the teams */
  groups: string[];
  teams: string[];
  people: { key: string; name: string; email: string | null; role: string | null }[];
  roles: string[];
  templates: { code: string; name: string; channels: Channel[]; status: string }[];
  categories: { name: string; description: string | null }[];
  placeholders: ApiPlaceholder[];
  executions: { value: string; label: string }[];
  retryPolicies: string[];
  escalationTypes: string[];
  resetOn: string[];
  workHours: { value: string; label: string }[];
}

export interface ApiRule {
  id: string; number: string | null; name: string; event: string | null; eventLabel: string | null; module: string | null; channelLabels: Channel[]; template: string | null; recipients: string[];
  executionLabel: string; retryPolicy: string; status: string; lastExecutedAt: string | null; description: string | null;
}
export interface ApiRuleSummary { totalNotifications: number; delivered: number; failed: number; skipped: number; pending: number; scheduled: number; templates: number; activeRules: number }
export interface ApiDaily { days: string[]; channels: Record<Channel, number[]>; statuses: Record<string, number> }
export interface ApiSetup {
  saved: boolean; emailEnabled: boolean; senderName: string | null; senderAddress: string | null; smsEnabled: boolean; smsSenderId: string | null; smsDailyLimit: number | null;
  inAppEnabled: boolean; retentionDays: number | null; quietStart: string | null; quietEnd: string | null; timeZone: string; updatedAt: string | null; updatedBy: string | null;
  /** The server's own configuration: shown, not changed here */
  server: {
    emailConfigured: boolean; smtpHost: string | null; smtpPort: number | null; senderName: string | null; senderAddress: string | null; smsConfigured: boolean; smsProvider: string;
    smsSenderId: string | null;
  };
}
export interface ApiMessage {
  id: string; number: string; channel: string; to: string; recipient: string | null; status: string; attempts: number; lastError: string | null; provider: string | null; queuedAt: string;
  sentAt: string | null; holdUntil: string | null; nextAttemptAt: string | null; ruleName: string | null; origin: string; combined: boolean; subject: string | null;
}
export interface ApiSchedule {
  id: string; number: string; name: string; module: string; frequency: string; time: string; dayOfWeek: string | null; dayOfMonth: number | null; channels: Channel[]; recipients: string[];
  template: string | null; message: string | null; status: string; nextRunAt: string | null; lastRunAt: string | null; lastResult: string | null;
}
export interface ApiTemplate {
  id: string; code: string; name: string; channelLabel: Channel | null; category: string | null; subject: string | null; message: string | null; status: string; updatedAt: string | null;
  version: number; usedBy: string[]; sentLast30Days: number;
}
export interface ApiVersion { templateId: string; code: string; version: number; note: string; changedBy: string | null; changedAt: string | null }
export interface ApiCondition { field: string; fieldLabel: string; symbol: string; value: string | null; window: string | null }
export interface ApiEventRule {
  id: string; number: string | null; name: string; module: string | null; event: string | null; eventLabel: string | null; eventType: string; status: string; priority: string | null;
  description: string | null; conditions: ApiCondition[]; actions: { channelLabel: Channel; enabled: boolean; recipients: string[] }[]; executionLabel: string; template: string | null;
  retryPolicy: string; throttleMinutes: number; lastExecutedAt: string | null; executions7Days: number; failures7Days: number;
}
export interface ApiEventSummary { totalRules: number; activeRules: number; pausedRules: number; failedExecutions: number; eventsLast7Days: number; notificationsSent: number }
export interface ApiHistoryEntry { at: string; text: string; ok: boolean }
export interface ApiEscalationRule {
  id: string; code: string; name: string; module: string | null; priority: string | null; triggerCondition: string | null; triggeringEvent: string | null; triggeringEventLabel: string | null;
  waitTimeUnit: string; status: string; description: string | null; levels: { escalateTo: string[]; channelLabels: Channel[]; from: number; to: number | null; templateCode: string | null }[];
  settings: { type: string; resetOn: string; workHours: string; skipWeekends: boolean; notifyPrevious: boolean };
}
export interface ApiEscalationSummary { totalEscalationRules: number; activeRules: number; pausedRules: number; breached: number; averageMinutes: number | null; autoResolvedPercent: number | null }
export interface ApiTestResult { sent: number; skipped: number; text: string }

/** "27 Nov 2026 16:30" in the reader's time zone; "–" when there is none */
export const when = (iso: string | null): string => (iso ? dateTimeLabel(new Date(iso)).replace(',', '') : '–');
export const utcOffset = (): number => -new Date().getTimezoneOffset();
/** "Supervisor, ops@corp.example" → its names */
export const names = (text: string): string[] => text.split(/[,;|\n]/).map((x) => x.trim()).filter(Boolean);

// ---------- notification rules ----------

export function ruleFromApi(r: ApiRule): NotificationRule {
  return {
    id: r.id, name: r.name, event: r.eventLabel ?? '', module: r.module ?? '', channels: r.channelLabels, template: r.template ?? '', status: r.status as NotificationRule['status'],
    lastExecuted: when(r.lastExecutedAt), recipients: r.recipients, execution: r.executionLabel, retryPolicy: r.retryPolicy, description: r.description ?? ''
  };
}

/** A retry policy that isn't one of the choices is left out: the server keeps the rule's own (or uses its standard one) */
const retry = (label: string, options: ApiOptions | null): string | null => (options?.retryPolicies.includes(label) ? label : null);

export function ruleToApi(r: Omit<NotificationRule, 'id' | 'lastExecuted'>, options: ApiOptions | null): object {
  return {
    name: r.name, event: r.event, template: r.template, channels: r.channels, recipients: r.recipients, execution: r.execution, retryPolicy: retry(r.retryPolicy, options), status: r.status,
    description: r.description || null
  };
}

// ---------- channel settings ----------

export function settingsFromApi(s: ApiSetup): ChannelSettings {
  return {
    emailEnabled: s.emailEnabled, smtpHost: s.server.smtpHost ?? '', smtpPort: s.server.smtpPort, senderName: s.senderName ?? '', senderEmail: s.senderAddress ?? '', useTls: true,
    smsEnabled: s.smsEnabled, smsProvider: s.server.smsProvider, smsSenderId: s.smsSenderId ?? '', smsDailyLimit: s.smsDailyLimit, inAppEnabled: s.inAppEnabled, retentionDays: s.retentionDays,
    pushToMobile: false, quietStart: s.quietStart ?? '', quietEnd: s.quietEnd ?? ''
  };
}

export function settingsToApi(s: ChannelSettings): object {
  return {
    emailEnabled: s.emailEnabled, senderName: s.senderName.trim() || null, senderAddress: s.senderEmail.trim() || null, smsEnabled: s.smsEnabled, smsSenderId: s.smsSenderId.trim() || null,
    smsDailyLimit: s.smsDailyLimit || null, inAppEnabled: s.inAppEnabled, retentionDays: s.retentionDays || null, quietStart: s.quietStart || null, quietEnd: s.quietEnd || null
  };
}

// ---------- delivery log, schedules ----------

const CHANNEL_LABELS: Record<string, Channel> = { Email: 'Email', Sms: 'SMS', InApp: 'In-App' };

export function logFromApi(m: ApiMessage): DeliveryLog {
  const status = m.status === 'Sent' ? 'Delivered' : m.status === 'Failed' || m.status === 'Skipped' ? 'Failed' : 'Pending';
  const detail = m.status === 'Held' ? `Held until ${when(m.holdUntil)}`
    : m.status === 'Retrying' ? `${m.lastError ?? 'Failed'} – next try ${when(m.nextAttemptAt)}`
    : m.status === 'Sent' ? (m.combined ? 'Sent in a combined message' : m.provider ? `Accepted by ${m.provider}` : 'Sent')
    : m.lastError ?? (m.status === 'Queued' ? 'Waiting to be sent' : m.status);
  const at = m.sentAt ?? m.queuedAt;
  return {
    id: m.id, no: m.number, at, time: when(at), rule: m.ruleName ?? (m.origin === 'Test' ? 'Test message' : m.subject ?? m.origin), channel: CHANNEL_LABELS[m.channel] ?? 'Email',
    recipient: m.recipient && m.recipient !== m.to ? `${m.recipient} (${m.to})` : m.to, status, detail, attempts: m.attempts,
    again: status === 'Failed' ? 'Retry' : m.status === 'Held' ? 'Send now' : null
  };
}

export function scheduleFromApi(s: ApiSchedule): ScheduledNotification {
  return {
    id: s.id, no: s.number, name: s.name, module: s.module, frequency: s.frequency as ScheduledNotification['frequency'], day: s.dayOfWeek ?? (s.dayOfMonth ? `day ${s.dayOfMonth}` : undefined),
    time: s.time, nextRun: when(s.nextRunAt), channels: s.channels, recipients: s.recipients.join(', '), status: s.status as ScheduledNotification['status'],
    last: s.lastRunAt ? `Last run ${when(s.lastRunAt)}: ${s.lastResult ?? 'done'}` : undefined
  };
}

// ---------- templates ----------

export function templateFromApi(t: ApiTemplate): NotificationTemplate {
  return {
    id: t.id, code: t.code, name: t.name, channel: t.channelLabel ?? 'Email', category: t.category ?? '', subject: t.subject ?? '', body: t.message ?? '',
    status: t.status === 'Inactive' ? 'Archived' : (t.status as NotificationTemplate['status']), lastUpdated: when(t.updatedAt), version: t.version, usedBy: t.usedBy, sentLast30: t.sentLast30Days
  };
}

export function templateToApi(t: Pick<NotificationTemplate, 'name' | 'channel' | 'category' | 'subject' | 'body' | 'status'>): object {
  return { name: t.name, channel: t.channel, category: t.category, subject: t.subject || null, message: t.body, status: t.status };
}

export const versionFromApi = (v: ApiVersion): VersionEntry =>
  ({ templateId: v.templateId, code: v.code, version: v.version, changedBy: v.changedBy ?? '–', date: when(v.changedAt), note: v.note });

// ---------- event rules ----------

export const throttleLabel = (minutes: number): string =>
  !minutes ? 'None' : minutes % 60 ? `${minutes} min` : minutes === 60 ? '1 hour' : `${minutes / 60} hours`;

export function throttleMinutes(label: string): number {
  const m = /^(\d+) (min|hour)/.exec(label);
  return m ? +m[1]! * (m[2] === 'hour' ? 60 : 1) : 0;
}

export function eventRuleFromApi(r: ApiEventRule): EventRule {
  const action = (c: Channel) => {
    const a = r.actions.find((x) => x.channelLabel === c && x.enabled);
    return { on: !!a, to: a?.recipients.join(', ') ?? '' };
  };
  return {
    id: r.id, no: r.number ?? undefined, name: r.name, event: r.eventLabel ?? '', eventType: r.eventType, module: r.module ?? '',
    conditions: r.conditions.map((c) => ({ field: c.fieldLabel, op: c.symbol as Condition['op'], value: c.value ?? '', window: c.window ?? '' })),
    actions: { Email: action('Email'), SMS: action('SMS'), 'In-App': action('In-App') }, status: r.status as EventRule['status'], priority: (r.priority ?? 'Medium') as EventRule['priority'],
    description: r.description ?? '', throttle: throttleLabel(r.throttleMinutes), lastTriggered: when(r.lastExecutedAt), executions7d: r.executions7Days, failures7d: r.failures7Days, history: [],
    kept: { execution: r.executionLabel, template: r.template, retryPolicy: r.retryPolicy }
  };
}

export function eventRuleToApi(r: EventRule, options: ApiOptions | null): object {
  return {
    name: r.name, module: r.module, event: r.event, eventType: r.eventType, priority: r.priority, description: r.description.trim() || null, status: r.status,
    conditions: r.conditions.map((c) => ({ field: c.field, operator: c.op, value: c.value, window: c.window || null })),
    actions: (Object.keys(r.actions) as Channel[]).map((c) => ({ channel: c, enabled: r.actions[c].on, recipients: names(r.actions[c].to) })),
    throttleMinutes: throttleMinutes(r.throttle), execution: r.kept?.execution ?? null, template: r.kept?.template ?? null, retryPolicy: retry(r.kept?.retryPolicy ?? '', options)
  };
}

/** Reads the exported "Asset Type = Vehicle AND Usage > 80% (1 hr)"; null when a part can't be read */
export function conditionsFromText(text: string): Condition[] | null {
  if (!text.trim()) return [];
  const parts = text.split(' AND ').map((p) => /^(.+?) (!=|>=|<=|=|>|<|is|contains|in) (.+?)(?: \(([^()]+)\))?$/.exec(p.trim()));
  return parts.some((p) => !p) ? null : parts.map((p) => ({ field: p![1]!, op: p![2] as Condition['op'], value: p![3]!, window: p![4] ?? '' }));
}

// ---------- escalation rules ----------

export function escalationFromApi(r: ApiEscalationRule): EscalationRule {
  const days = r.waitTimeUnit === 'Days' ? 24 : 1;
  return {
    id: r.id, no: r.code, name: r.name, module: r.module ?? '', trigger: r.triggerCondition ?? '', event: r.triggeringEventLabel ?? '', priority: (r.priority ?? 'High') as EscalationRule['priority'],
    status: r.status as EscalationRule['status'], unit: r.waitTimeUnit === 'Minutes' ? 'min' : 'hours', description: r.description ?? undefined,
    // A level lasts until the next one starts
    levels: r.levels.map((l, i) => ({
      escalateTo: l.escalateTo.join(', '), channels: l.channelLabels, until: i + 1 < r.levels.length ? r.levels[i + 1]!.from * days : null, template: l.templateCode ?? undefined
    })),
    settings: { ...r.settings }
  };
}

export function escalationToApi(r: Omit<EscalationRule, 'id'>): object {
  return {
    name: r.name, module: r.module, priority: r.priority, triggerCondition: r.trigger, triggeringEvent: r.event || null, waitTimeUnit: r.unit === 'min' ? 'Minutes' : 'Hours', status: r.status,
    description: r.description ?? null, settings: r.settings,
    levels: r.levels.map((l, i) => ({ escalateTo: names(l.escalateTo), channels: l.channels, from: i ? r.levels[i - 1]!.until : 0, to: l.until, templateCode: l.template ?? null }))
  };
}
