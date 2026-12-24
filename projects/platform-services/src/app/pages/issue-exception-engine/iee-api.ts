import { dateTimeLabel } from '../../kit/format';
import type {
  Attachment, Capa, CapaStatus, CapaType, Closure, Evidence, EvidenceKind, FishboneKey, HistoryEntry, IeeRecord, InvPhase, Preliminary, Priority, Rca, RcaStatus, RecStatus, RecType, TimelineEntry
} from './iee-data';

/* What the Issue & Exception Engine API gives (api/issue-exception-engine), and the pages' records from it. */

export interface ApiPerson { key: string; name: string | null }
export interface ApiFile { id: string; fileName: string; url: string | null; sizeBytes: number | null; source: string | null; addedAt: string }
export interface ApiRecord {
  id: string; number: string; type: string; category: string; title: string; priority: string; status: string; assignedTo: ApiPerson; asset: string | null; location: string | null;
  reportedBy: ApiPerson; createdAt: string | null; dueAt: string | null; slaStatus: string | null; updatedAt: string | null; resolvedAt: string | null; escalationLevel: number; reopenCount: number;
  stage: string;
}
export interface ApiInvestigation {
  id: string; number: string; owner: ApiPerson; investigationType: string; severity: string; status: string; currentPhase: string | null; notes: string | null; startedAt: string; completedAt: string | null;
  evidence: ApiFile[];
  preliminary: { operatingState: string | null; faultCode: string | null; temperature: string | null; pressure: string | null; runHours: string | null; observation: string | null } | null;
}
export interface ApiRootCause {
  id: string; number: string; owner: ApiPerson; status: string; rootCauseText: string; whys: { question: string; answer: string }[]; fiveWhys: string[]; fishbone: { category: string; causes: string[] }[];
  downtime: string | null; productionImpact: string | null; recurrenceRisk: string | null; createdAt: string | null; completedAt: string | null;
}
export interface ApiCapa {
  id: string; number: string; title: string; capaType: string; priority: string; status: string; owner: ApiPerson; dueDate: string; description: string | null;
  tasks: { id: string; label: string; owner: ApiPerson; done: boolean }[];
}
export interface ApiClosure {
  resolutionSummary: string | null; verificationMethod: string | null; verifiedBy: ApiPerson | null; verificationDate: string | null; closureRemarks: string | null; resolutionStatus: string;
  attachments: ApiFile[];
}
export interface ApiRecurrence { after: number; before: number; effectiveness: number | null }
export interface ApiRow {
  record: ApiRecord; description: string | null; attachments: ApiFile[]; history: { at: string; by: string | null; action: string; note: string | null }[];
  investigation: ApiInvestigation | null; rootCause: ApiRootCause | null; rootCauseRecurrence: ApiRecurrence | null;
  capas: { capa: ApiCapa; overdue: boolean; recurrence: ApiRecurrence | null }[]; capaStatus: string; closure: ApiClosure | null;
  signOffs: { role: string; state: string; by: string | null; at: string | null }[]; blockers: string[]; closedAt: string | null; totalClosureTime: string | null;
}
export interface ApiBoard { items: ApiRow[]; total: number; page: number; pageSize: number }
export interface ApiOptions {
  types: string[]; categories: string[]; priorities: string[]; statuses: string[]; editableStatuses: string[]; resolutionHours: Record<string, number>; locations: string[];
  escalation: { level: string; when: string; notify: string }[]; investigationTypes: string[]; investigationPhases: string[]; investigationStatuses: string[]; capaTypes: string[]; capaStatuses: string[];
  verificationMethods: string[]; observationDays: number;
}

/** "27 Nov 2026 16:30" in the reader's time zone; "–" when there is none */
export const when = (iso: string | null | undefined): string => (iso ? dateTimeLabel(new Date(iso)).replace(',', '') : '–');
const short = (iso: string | null): string => when(iso).replace(/ \d{4} /, ' ');
/** An API time as the value of a datetime-local field, and back */
export function localTime(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
}
export const fromLocal = (value: string): string => new Date(value).toISOString();
const HOUR = 3_600_000;
const between = (from: string | null, to: string | null, unit: number): number | null => (from && to ? Math.max(0, (Date.parse(to) - Date.parse(from)) / unit) : null);

/** Minutes → "45m", "1h 24m", "1d 6h" */
export function span(mins: number): string {
  if (mins < 60) return `${mins}m`;
  if (mins < 1440) return `${Math.floor(mins / 60)}h ${String(mins % 60).padStart(2, '0')}m`;
  return `${Math.floor(mins / 1440)}d ${Math.floor((mins % 1440) / 60)}h`;
}

const RCA_SHOWN: Record<string, RcaStatus> = { 'Under Review': 'Awaiting Approval' };
export const rcaStatusFromApi = (s: string): RcaStatus => RCA_SHOWN[s] ?? (s as RcaStatus);
export const rcaStatusToApi = (s: string): string => (s === 'Awaiting Approval' ? 'Under Review' : s);

export function kindOf(fileName: string): EvidenceKind {
  const ext = fileName.toLowerCase().split('.').pop() ?? '';
  return ['jpg', 'jpeg', 'png', 'webp', 'gif', 'bmp', 'svg', 'mp4', 'mov'].includes(ext) ? 'photo' : ext === 'pdf' ? 'pdf' : ['txt', 'log'].includes(ext) ? 'log' : 'doc';
}
const sizeOf = (bytes: number | null): string => (bytes === null ? '' : bytes < 1_048_576 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1_048_576).toFixed(1)} MB`);
const fileFromApi = (f: ApiFile): Attachment => ({ name: f.fileName, size: sizeOf(f.sizeBytes), kind: kindOf(f.fileName), url: f.url });
const evidenceFromApi = (f: ApiFile): Evidence => ({ name: f.fileName, source: f.source ?? 'Upload', addedOn: short(f.addedAt), kind: kindOf(f.fileName), url: f.url });

/** "Why did it stop? Overheated" (as whys were kept before) → its question and answer */
export function whyFromText(text: string): { q: string; a: string } {
  const at = text.indexOf('?');
  return at < 0 ? { q: text, a: '' } : { q: text.slice(0, at + 1).trim(), a: text.slice(at + 1).trim() };
}

function timeline(i: ApiInvestigation, rca: ApiRootCause | null): TimelineEntry[] {
  const analysed = i.status === 'Audit' || i.status === 'Completed' || !!rca;
  const files = i.evidence.length;
  return [
    { label: 'Investigation Started', detail: `${when(i.startedAt)} – By ${nameOf(i.owner)}`, state: 'done' },
    files ? { label: 'Evidence Collected', detail: `${when(i.evidence[files - 1]!.addedAt)} – ${files} file${files > 1 ? 's' : ''}`, state: 'done' }
      : { label: 'Evidence Collected', detail: analysed ? 'No files' : 'In progress', state: analysed ? 'done' : 'current' },
    { label: 'Analysis In Progress', detail: analysed ? 'Done' : i.status === 'Analysis' ? i.currentPhase ?? 'In progress' : 'Pending', state: analysed ? 'done' : i.status === 'Analysis' ? 'current' : 'todo' },
    { label: 'RCA & Recommendations (Next)', detail: rca ? `${rca.number} – ${rcaStatusFromApi(rca.status)}` : 'Pending', state: !rca ? 'todo' : rca.status === 'Completed' ? 'done' : 'current' }
  ];
}

const nameOf = (p: ApiPerson | null | undefined): string => p?.name || p?.key || '';

function prelim(p: ApiInvestigation['preliminary']): Preliminary | undefined {
  if (!p || !Object.values(p).some(Boolean)) return undefined;
  return { state: p.operatingState ?? '–', faultCode: p.faultCode ?? '–', temperature: p.temperature ?? '–', pressure: p.pressure ?? '–', runHours: p.runHours ?? '–', observation: p.observation ?? '–' };
}

function rcaFromApi(r: ApiRootCause, recurrence: ApiRecurrence | null): Rca {
  const fishbone = { 'Man (People)': [], Machine: [], Method: [], Material: [], Measurement: [], Environment: [] } as Record<FishboneKey, string[]>;
  for (const b of r.fishbone) fishbone[b.category as FishboneKey] = b.causes;
  return {
    key: r.id, id: r.number, status: rcaStatusFromApi(r.status), owner: nameOf(r.owner), date: when(r.createdAt), closureDate: when(r.completedAt), fishbone,
    whys: r.whys.length ? r.whys.map((w) => ({ q: w.question, a: w.answer })) : r.fiveWhys.map(whyFromText), rootCause: r.rootCauseText, downtime: r.downtime ?? '–',
    impact: r.productionImpact ?? '–', recurrenceRisk: r.recurrenceRisk ?? '–', prevented: recurrence?.effectiveness == null ? null : recurrence.after === 0, days: between(r.createdAt, r.completedAt, 24 * HOUR)
  };
}

/** "2 (-78%)": how often it came back, against the time before */
function recurrenceText(r: ApiRecurrence | null): string {
  if (!r) return '–';
  const change = Math.round((100 * (r.after - r.before)) / r.before);
  return `${r.after} (${change > 0 ? '+' : ''}${change}%)`;
}

function capaFromApi({ capa: c, overdue, recurrence }: ApiRow['capas'][number], observationDays: number): Capa {
  return {
    key: c.id, id: c.number, title: c.title, type: c.capaType as CapaType, priority: c.priority as Priority, status: c.status as CapaStatus, due: c.dueDate.slice(0, 10), owner: nameOf(c.owner),
    ownerKey: c.owner.key, overdue, description: c.description ?? '', tasks: c.tasks.map((t) => ({ id: t.id, label: t.label, owner: nameOf(t.owner), done: t.done })),
    effectiveness: recurrence?.effectiveness ?? null, observationDays, recurrence: recurrenceText(recurrence)
  };
}

const DONE = ['Resolved', 'Closed', 'Cancelled'];

/** Which records are on their way to closing (or closed): those worked on beyond the report, or resolved */
const closing = (r: ApiRow): boolean => r.record.status !== 'Cancelled' && (!!r.closure || !!r.investigation || !!r.rootCause || r.capas.length > 0 || DONE.includes(r.record.status));

function closureFromApi(row: ApiRow, name: (key: string | null) => string): Closure {
  const c = row.closure;
  const r = row.record;
  return {
    capaStatus: row.capaStatus as Closure['capaStatus'], resolution: (c?.resolutionStatus ?? 'Not Started') as Closure['resolution'],
    status: r.status === 'Closed' ? 'Closed' : row.blockers.length ? 'Pending Closure' : 'Ready to Close',
    summary: c?.resolutionSummary ?? '', method: c?.verificationMethod ?? '', verifiedBy: nameOf(c?.verifiedBy), verifiedByKey: c?.verifiedBy?.key ?? '', verifiedOn: localTime(c?.verificationDate),
    verifiedAt: c?.verificationDate ?? null, remarks: c?.closureRemarks ?? '', openedOn: when(r.createdAt), closedOn: when(row.closedAt), totalTime: row.totalClosureTime ?? '–',
    slaStatus: (r.slaStatus ?? '–') as Closure['slaStatus'], attachments: (c?.attachments ?? []).map(fileFromApi), blockers: row.blockers, days: between(r.createdAt, row.closedAt, 24 * HOUR),
    approvals: row.signOffs.map((s) => ({ role: s.role, name: s.by ? name(s.by) : 'Not signed off yet', state: s.state === 'Approved' ? 'Approved' : 'Pending', on: s.at ? when(s.at) : '' }))
  };
}

/** @param name the person's name for a user key or user name, as the history has it */
export function recordFromApi(row: ApiRow, name: (key: string | null) => string, observationDays: number, now = Date.now()): IeeRecord {
  const r = row.record;
  const i = row.investigation;
  const capas = row.capas.map((c) => capaFromApi(c, observationDays));
  const history: HistoryEntry[] = row.history.map((h) => ({ at: when(h.at), text: h.note ? `${h.action} – ${h.note}` : h.action, by: h.by ? name(h.by) : '–' }));
  return {
    id: r.id, ref: r.number, title: r.title, type: r.type as RecType, category: r.category, priority: r.priority as Priority, status: r.status as RecStatus,
    slaMins: r.dueAt && !DONE.includes(r.status) ? Math.floor((Date.parse(r.dueAt) - now) / 60_000) : null, sla: r.slaStatus, level: r.escalationLevel,
    assignee: nameOf(r.assignedTo), assigneeKey: r.assignedTo.key, updated: short(r.updatedAt), asset: r.asset || '–', location: r.location || '–', reportedBy: nameOf(r.reportedBy),
    createdOn: when(r.createdAt), slaDue: when(r.dueAt), description: row.description ?? '', history, files: row.attachments.map(fileFromApi),
    createdAt: r.createdAt, resolvedAt: r.resolvedAt, closedAt: row.closedAt, reopened: r.reopenCount,
    inv: i ? {
      id: i.id, phase: i.status as InvPhase, owner: nameOf(i.owner), ownerKey: i.owner.key, startTime: localTime(i.startedAt), type: i.investigationType, severity: i.severity as Priority,
      currentPhase: i.currentPhase ?? '', notes: i.notes ?? '', age: span(Math.max(0, Math.floor(((i.completedAt ? Date.parse(i.completedAt) : now) - Date.parse(i.startedAt)) / 60_000))),
      hours: between(i.startedAt, i.completedAt, HOUR)
    } : undefined,
    evidence: i?.evidence.map(evidenceFromApi), timeline: i ? timeline(i, row.rootCause) : undefined, prelim: prelim(i?.preliminary ?? null),
    rca: row.rootCause ? rcaFromApi(row.rootCause, row.rootCauseRecurrence) : undefined,
    capas, capa: capas.find((c) => c.status === 'Open' || c.status === 'In Progress') ?? capas.at(-1),
    closure: closing(row) ? closureFromApi(row, name) : undefined
  };
}

// ---------- figures ----------

export const average = (values: (number | null | undefined)[]): number | null => {
  const known = values.filter((v): v is number => v !== null && v !== undefined);
  return known.length ? known.reduce((a, b) => a + b, 0) / known.length : null;
};
export const figure = (value: number | null, unit: string, decimals = 1): string => (value === null ? '–' : `${value.toFixed(decimals)}${unit}`);
export const share = (part: number, whole: number): string => (whole ? `${((100 * part) / whole).toFixed(1)}%` : '–');
export const resolutionHours = (r: IeeRecord): number | null => between(r.createdAt ?? null, r.resolvedAt ?? r.closedAt ?? null, HOUR);
/** Within the last 7 days */
export const lately = (iso: string | null | undefined, now = Date.now()): boolean => !!iso && now - Date.parse(iso) <= 7 * 24 * HOUR;

/** The last 6 months: their names, and how many of `times` fall in each */
export function months(now = new Date()): { labels: string[]; count: (times: (string | null | undefined)[]) => number[] } {
  const starts = Array.from({ length: 6 }, (_, i) => new Date(now.getFullYear(), now.getMonth() - 5 + i, 1));
  const key = (d: Date) => d.getFullYear() * 12 + d.getMonth();
  return {
    labels: starts.map((d) => d.toLocaleDateString('en-GB', { month: 'short' })),
    count: (times) => starts.map((s) => times.filter((t) => t && key(new Date(t)) === key(s)).length)
  };
}
