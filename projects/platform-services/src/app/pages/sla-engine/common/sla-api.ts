import { dateLabel, dateTimeLabel } from '../../../kit/format';
import type { AlertStatus, BreachAlert } from '../breach-alerts/breach-alerts.data';
import type { LiveRecord, LiveStatus } from '../monitoring/monitoring.data';
import type { RecentReport, ReportFormat, ReportKind, ReportType } from '../reporting/reporting.data';
import { DateRange, EscalationLevel, Holiday, PolicyStatus, PriorityTarget, RecordType, SlaPolicy, SlaPriority, WorkDay, splitDur } from './sla-common.data';

/** What the SLA Engine API sends and takes, and the conversion to the screens' own types. */

export interface ApiPolicy {
  id: string; code: string; name: string; description?: string | null; status: string; sourceModule?: string | null; recordType: string; conditions?: unknown[]; priority: number;
  targets: { key: string; targetMinutes: number }[]; calendarCode?: string | null; alerts?: unknown; businessService?: string | null; priorityLevel?: string | null;
  applicableTo?: string[]; updatedAt?: string | null;
}
export interface ApiPolicyOptions { statuses: string[]; businessServices: string[]; priorities: string[]; applicableTo: string[]; }
export interface ApiTarget { priority: string; responseMinutes: number; resolutionMinutes: number; atRiskPercent: number; pauseOnHold: boolean; }
export interface ApiSetup {
  targets: ApiTarget[]; targetsSaved: boolean; escalation: EscalationLevel[]; week: WorkDay[]; holidays: Holiday[]; pauseOutsideHours: boolean; timeZone: string | null;
}
export interface Person { key: string; name: string; }
export interface ApiSetupOptions { roles: string[]; channels: string[]; people: Person[]; complianceTargetPercent: number; }

export interface ApiCounts {
  key: string; label: string; total: number; withinSla: number; atRisk: number; breached: number; excluded: number; compliancePercent: number | null;
  averageResolutionHours: number | null; averageBreachedResolutionHours: number | null; breachedPercent: number | null;
}
export interface ApiOverview {
  from: string; to: string; status: ApiCounts; previous: ApiCounts; trend: { from: string; total: number; breached: number; compliancePercent: number | null }[];
  byBusinessService: ApiCounts[]; byPriority: ApiCounts[]; aging: { bucket: string; count: number }[]; openRecords: number; truncated: boolean;
}
export interface ApiTracker {
  id: string; number: string; recordType: string; recordId: string; reference: string | null; title: string | null; assetId: string | null; status: string; startedAt: string;
  minutesToNextDue: number | null; assignedUsers: string[]; assignedRoles: string[]; businessService: string; priority: string | null; slaStatus: string;
  owner: string | null; ownerName: string | null; escalationLevel: number;
}
export interface ApiBreach {
  id: string; number: string; kind: string; recordType: string; recordId: string; reference: string | null; dueAt: string; raisedAt: string; businessService: string;
  priority: string | null; boardStatus: string; summary: string; slaTarget: string; breachByMinutes: number; description: string; assignedTo: string | null;
  assignedToName: string | null; targetMinutes: number; escalationLevel: number; escalatedAt: string | null; excluded?: boolean; exclusionReason?: string | null;
}
export interface ApiBreachDetail {
  details: ApiBreach; tracker: { number: string; status: string; slaStatus: string } | null;
  timeline: { at: string; source: string; action: string; by: string; remarks: string | null }[]; relatedRecords: { otherAlerts: ApiBreach[] };
}
export interface ApiRun {
  id: string; name: string; reportType: string; from: string; to: string; period: string; generatedOn: string; generatedBy: string; format: string; fileName: string;
  filters: Record<string, string>;
}
export interface ReportBody { type: string; from: string; to: string; format: string; name: string; businessServices?: string[]; priority?: string; businessService?: string; groupBy?: string; }

/** What the SLA create / edit forms hold */
export interface PolicyInput {
  name: string; service: string; priority: string; response: number; resolution: number; applicableTo: string[]; status: string; description: string;
}

const minutesOf = (p: ApiPolicy, key: string): number => p.targets.find((t) => t.key === key)?.targetMinutes ?? 0;

export const policyFromApi = (p: ApiPolicy): SlaPolicy => ({
  id: p.id, name: p.name, service: p.businessService ?? '', priority: (p.priorityLevel ?? '') as SlaPriority, response: minutesOf(p, 'response'), resolution: minutesOf(p, 'resolution'),
  applicableTo: (p.applicableTo?.length ? p.applicableTo : [p.recordType]) as RecordType[], status: p.status as PolicyStatus, description: p.description ?? '',
  updated: p.updatedAt ? dateLabel(new Date(p.updatedAt)) : '—'
});

/** `saved` is the SLA being changed: what the form doesn't show (conditions, alerts, calendar …) stays as it is */
export function policyToApi(f: PolicyInput, saved?: ApiPolicy): object {
  return {
    ...(saved && {
      code: saved.code, sourceModule: saved.sourceModule, recordType: f.applicableTo.includes(saved.recordType) ? saved.recordType : null, priority: saved.priority,
      conditions: saved.conditions, alerts: saved.alerts, calendarCode: saved.calendarCode
    }),
    name: f.name.trim(), description: f.description.trim(), status: f.status, businessService: f.service, priorityLevel: f.priority, applicableTo: f.applicableTo,
    responseTarget: splitDur(f.response), resolutionTarget: splitDur(f.resolution)
  };
}

/** A draft copy, with every target and rule of the original */
export function policyCopy(p: ApiPolicy, name: string): object {
  return {
    name, description: p.description, status: 'Draft', sourceModule: p.sourceModule, recordType: p.recordType, priority: p.priority, conditions: p.conditions, targets: p.targets,
    alerts: p.alerts, calendarCode: p.calendarCode, businessService: p.businessService, priorityLevel: p.priorityLevel, applicableTo: p.applicableTo
  };
}

export const targetFromApi = (t: ApiTarget): PriorityTarget => ({
  priority: t.priority as SlaPriority, response: t.responseMinutes, resolution: t.resolutionMinutes, atRisk: t.atRiskPercent, pauseOnHold: t.pauseOnHold
});
export const targetToApi = (t: PriorityTarget): ApiTarget => ({
  priority: t.priority, responseMinutes: t.response, resolutionMinutes: t.resolution, atRiskPercent: t.atRisk, pauseOnHold: t.pauseOnHold
});

const at = (iso: string): string => dateTimeLabel(new Date(iso));

export const liveFromApi = (t: ApiTracker): LiveRecord => ({
  id: t.id, ref: t.reference ?? t.recordId, title: t.title ?? '—', type: t.recordType as RecordType, service: t.businessService, priority: (t.priority ?? 'Unspecified') as SlaPriority,
  minutesLeft: t.minutesToNextDue === null ? null : Math.round(t.minutesToNextDue), status: t.slaStatus as LiveStatus, owner: t.ownerName ?? t.owner ?? t.assignedRoles[0] ?? 'Unassigned',
  ownerKey: t.owner ?? '', asset: t.assetId ?? '—', opened: at(t.startedAt), escalated: t.escalationLevel > 0, paused: t.status === 'Paused'
});

export const alertFromApi = (b: ApiBreach): BreachAlert => ({
  id: b.id, no: b.number, service: b.businessService, title: b.summary, record: b.reference ?? b.recordId, overBy: b.breachByMinutes, priority: (b.priority ?? 'Unspecified') as SlaPriority,
  status: b.boardStatus as AlertStatus, since: at(b.kind === 'AtRisk' ? b.raisedAt : b.dueAt), target: b.slaTarget, targetMin: b.targetMinutes,
  assignedTo: b.assignedToName ?? b.assignedTo ?? 'Unassigned', description: b.description, escalationLevel: b.escalationLevel,
  excluded: !!b.excluded, exclusionReason: b.exclusionReason ?? null
});

/** The statuses an alert can still go to (the server never takes one back) */
export function nextStatuses(current: AlertStatus): AlertStatus[] {
  const steps: AlertStatus[] = ['Acknowledged', 'In Progress', 'Resolved'];
  return current === 'Resolved' ? [current] : [current, ...steps.slice(steps.indexOf(current) + 1)];
}

/** Alerts raised and escalated, newest first */
export function noticesFromApi(list: ApiBreach[]): { title: string; time: string }[] {
  return list.flatMap((b) => {
    const ref = b.reference ?? b.recordId;
    const raised = { title: `SLA ${b.kind === 'AtRisk' ? 'At Risk' : 'Breach'} – ${ref}`, time: b.raisedAt };
    return b.escalatedAt ? [raised, { title: `SLA Escalated L${b.escalationLevel} – ${ref}`, time: b.escalatedAt }] : [raised];
  }).sort((a, b) => Date.parse(b.time) - Date.parse(a.time)).map((n) => ({ title: n.title, time: at(n.time) }));
}

const ACTIONS: Record<string, string> = { OnHold: 'Record put on hold', OffHold: 'Record taken off hold', Started: 'SLA clock started', AtRisk: 'At risk' };
export const timelineFromApi = (d: ApiBreachDetail): { label: string; note: string; done: boolean }[] =>
  d.timeline.map((t) => ({ label: ACTIONS[t.action] ?? t.action, note: [at(t.at), t.by, t.remarks].filter(Boolean).join(' · '), done: true }));

// ===== Periods: whole UTC days, as the server counts them =====
const DAY_MS = 86_400_000;
const isoDay = (t: number): string => `${new Date(t).toISOString().slice(0, 10)}T00:00:00Z`;

export function rangeDates(key: string, now = new Date()): { from: string; to: string } {
  const today = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate());
  const days: Record<string, number> = { today: 0, '7d': 6, '30d': 29, '90d': 89, mtd: now.getUTCDate() - 1 };
  return { from: isoDay(today - (days[key] ?? 29) * DAY_MS), to: isoDay(today) };
}

const utcDay = (iso: string, year = true): string =>
  new Date(iso).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', timeZone: 'UTC', ...(year && { year: 'numeric' }) });

export function apiRanges(now = new Date()): DateRange[] {
  return [['today', 'Today'], ['7d', 'Last 7 Days'], ['30d', 'Last 30 Days'], ['mtd', 'This Month'], ['90d', 'Last 90 Days']].map(([key, name]) => {
    const { from, to } = rangeDates(key!, now);
    return { key: key!, label: `${name} (${from === to ? utcDay(to) : `${utcDay(from, false)} – ${utcDay(to)}`})` };
  });
}

/** Chart labels: the time of day when points are hours apart, else the day */
export function trendLabels(points: { from: string }[]): string[] {
  const hourly = points.some((p) => !p.from.includes('T00:00:00'));
  return points.map((p) => hourly ? new Date(p.from).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' }) : utcDay(p.from, false));
}

// ===== Reports =====
const KINDS: Record<ReportKind, string> = {
  compliance: 'compliance', breach: 'breach-analysis', performance: 'performance', service: 'service-wise', priority: 'priority-wise', aging: 'aging'
};
const TYPE_OF: Record<string, ReportType> = {
  'breach-analysis': 'Breach', performance: 'Performance', 'priority-wise': 'Performance', aging: 'Aging'
};
export const reportKindToApi = (k: ReportKind): string => KINDS[k];

export const runFromApi = (r: ApiRun): RecentReport => ({
  id: r.id, name: r.name, type: TYPE_OF[r.reportType] ?? 'Compliance', kind: (Object.keys(KINDS) as ReportKind[]).find((k) => KINDS[k] === r.reportType) ?? 'compliance',
  period: r.period, generatedOn: at(r.generatedOn), generatedBy: r.generatedBy, format: (r.format === 'Excel' ? 'XLSX' : r.format) as ReportFormat
});

/** The same report again: same type, period, filters and format */
export function repeatRun(r: ApiRun): ReportBody {
  const { businessServices, businessService, priority, groupBy } = r.filters ?? {};
  return { type: r.reportType, from: r.from, to: r.to, format: r.format, name: r.name, businessServices: businessServices?.split('; '), businessService, priority, groupBy };
}
