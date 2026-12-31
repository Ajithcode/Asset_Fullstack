import { dateLabel } from '../../kit/format';
import type { ApprovalRequest, ApprovalStatus, Delegation, HistoryEntry } from './approvals/approvals.data';
import type { EscalationLevel, PolicyIcon, SlaPolicy, Violation } from './sla-escalation/sla-escalation.data';
import type { InstanceStatus, RelatedKind, WorkflowInstance } from './tasks-instances/tasks-instances.data';
import { KIND_LABEL, NodeKind, Side, TASK_ACTIONS, WfCondition, WfEdge, WfNode, WorkflowSettings, WorkflowSummary, makeNode } from './workflow-builder/workflow-builder.data';
import { localIso, stampLabel } from './workflow-common';

/** What the Workflow Engine API sends and takes, and how the pages show it. */

// ---------- Shared ----------

export interface Choice { key: string; name: string }
export interface FileRef { id: string; name: string }
export interface ApiFile extends FileRef { by: string; at: string }
export interface ApiComment { by: string; at: string; text: string }

export interface ApiOptions {
  me: string[];
  name: string;
  modules: string[];
  people: { key: string; name: string; role: string | null }[];
  roles: string[];
  groups: { id: string; name: string }[];
  calendars: { code: string; name: string; isDefault: boolean }[];
  workflows: { id: string; code: string; name: string; module: string | null; workflowType: string; status: string }[];
}

const HOUR = 3_600_000;
const hoursBetween = (from: string, to: string | number): number => (new Date(to).getTime() - new Date(from).getTime()) / HOUR;
/** The browser's offset from UTC in minutes, for where days and months begin */
export const utcOffset = (): number => -new Date().getTimezoneOffset();

// ---------- Runs and tasks ----------

export interface ApiRunTask {
  id: string; number: string; kind: string; outcomes: string[]; actions: string[]; assignees: string[]; assignedAt: string; dueAt: string | null; slaState: string;
  canAct: boolean; canSendBack: boolean; canHandOn: boolean; actingFor: string | null;
}

export interface ApiRunRow {
  id: string; number: string; definitionCode: string; workflow: string; workflowType: string; title: string | null; module: string | null; recordType: string | null;
  sourceNumber: string | null; assetCode: string | null; location: string | null; requester: string | null; startedAt: string; priority: string | null; status: string; sentBack: boolean;
  currentStep: string | null; requiredBy: string | null; estimatedCost: number | null; description: string | null; completedAt: string | null; task: ApiRunTask | null; mine: boolean;
  canCancel: boolean; attachments: ApiFile[]; comments: ApiComment[];
  trail: { label: string; by: string | null; at: string | null; state: 'done' | 'current' | 'todo'; remarks: string | null }[];
}

export interface ApiTask {
  id: string; number: string; workflow: string; task: string; module: string | null; priority: string; relatedCode: string | null; relatedName: string | null; assignee: string;
  assigneeName: string | null; assigneeRole: string | null; slaDue: string; description: string | null; status: string; storedStatus: string; completedAt: string | null; createdAt: string;
  createdBy: string | null; canEdit: boolean; mine: boolean; workOrder: string | null; stages: string[]; stageIndex: number; stageLog: { stage: string; at: string; by: string | null }[];
  attachments: ApiFile[]; comments: ApiComment[];
}

const allows = (actions: string[], action: string): boolean => !actions.length || actions.includes(action);

export function approvalFromApi(r: ApiRunRow, now: number): ApprovalRequest {
  const t = r.task;
  const status: ApprovalStatus = r.sentBack ? 'Sent Back' : r.status === 'Running' ? 'Pending' : r.status === 'Completed' ? 'Approved' : r.status === 'Rejected' ? 'Rejected' : 'Cancelled';
  const deciding = status === 'Pending' && !!t?.canAct && t.kind === 'Approval';
  const until = r.completedAt ? new Date(r.completedAt).getTime() : now;
  return {
    id: r.id, no: r.number, title: r.title ?? r.workflow, module: r.module ?? '—', workflow: r.workflow, requester: r.requester ?? '—', submitted: stampLabel(r.startedAt),
    priority: (r.priority ?? 'Medium') as ApprovalRequest['priority'], stage: r.status === 'Running' ? r.currentStep ?? '—' : 'Closed', agingHrs: Math.max(0, Math.floor(hoursBetween(r.startedAt, until))),
    status, refLabel: r.sourceNumber ? 'Reference No.' : 'Request No.', refNo: r.sourceNumber ?? r.number, asset: r.assetCode ?? '—', requestType: r.recordType ?? r.workflow,
    location: r.location ?? '—', requiredBy: r.requiredBy ? dateLabel(new Date(r.requiredBy)) : '—', cost: r.estimatedCost ?? 0, description: r.description ?? '—',
    slaHrs: t?.dueAt ? Math.round(hoursBetween(t.assignedAt, t.dueAt) * 10) / 10 : null, stepHrs: t ? Math.max(0, Math.round(hoursBetween(t.assignedAt, now) * 10) / 10) : 0,
    slaState: t?.slaState ?? 'None', attachments: r.attachments, trail: r.trail.map((e) => ({ label: e.label, by: e.by ?? '', time: e.at ? stampLabel(e.at) : '', state: e.state })),
    approver: t?.assignees.join(', ') || '—', taskId: t?.id ?? null, actingFor: t?.actingFor ?? null, mine: r.mine,
    can: {
      approve: deciding && allows(t.actions, 'Approve'), reject: deciding && allows(t.actions, 'Reject'), back: deciding && t.canSendBack, resubmit: status === 'Sent Back' && !!t?.canAct
    }
  };
}

const RELATED_KINDS: Record<string, RelatedKind> = {
  Maintenance: 'wrench', Inventory: 'package', Financial: 'cart', Procurement: 'cart', Calibration: 'gear', Inspection: 'clipboard', Assets: 'box', 'Vendor / AMC': 'users', People360: 'users'
};
const kindOf = (module: string | null): RelatedKind => RELATED_KINDS[module ?? ''] ?? 'file';
const commentsOf = (list: ApiComment[]) => list.map((c) => ({ ...c, at: stampLabel(c.at) }));

/** A run as the Tasks / Instances page lists it; its steps are what happened so far */
export function runToInstance(r: ApiRunRow, now: number): WorkflowInstance {
  const t = r.task;
  const due = t?.dueAt ?? null;
  const running = r.status === 'Running';
  const status: InstanceStatus = !running ? (r.status as InstanceStatus) : due && new Date(due).getTime() < now ? 'Overdue' : 'In Progress';
  const steps = r.trail.map((e) => ({ label: e.by ? `${e.label} (${e.by})` : e.label, at: e.at ? stampLabel(e.at) : '', state: e.state }));
  const current = r.trail.findIndex((e) => e.state === 'current');
  const task = t?.kind === 'Task' && t.canAct && !r.sentBack ? t : null;
  return {
    id: r.id, no: r.number, source: 'run', workflow: r.workflow, task: r.currentStep && running ? r.currentStep : r.title ?? r.workflow, module: r.module ?? '—',
    relatedCode: r.assetCode ?? r.sourceNumber ?? '—', relatedName: r.title ?? '', relatedKind: kindOf(r.module), assignee: t?.assignees.join(', ') || '—', assigneeRole: '',
    requester: r.requester ?? '—', status, priority: (r.priority ?? 'Medium') as WorkflowInstance['priority'], due: due ? localIso(due) : '', created: localIso(r.startedAt),
    completed: r.completedAt ? localIso(r.completedAt) : '', workOrder: '—', stages: r.trail.map((e) => e.label), stageIndex: current < 0 ? r.trail.length - 1 : current, steps,
    description: r.description ?? '—', attachments: r.attachments, comments: commentsOf(r.comments), mine: r.mine && !!t?.canAct, taskId: t?.id ?? null, outcomes: task?.outcomes ?? [],
    can: { advance: false, complete: task?.outcomes.length === 1, reassign: running && !!t?.canHandOn && !r.sentBack, cancel: r.canCancel, decide: running && !!t?.canAct && !task }
  };
}

export function taskToInstance(t: ApiTask): WorkflowInstance {
  const open = t.storedStatus === 'Pending' || t.storedStatus === 'In Progress';
  const done = t.storedStatus === 'Completed';
  const steps = t.stages.map((label, i) => {
    const log = t.stageLog[i];
    const state: 'done' | 'current' | 'todo' = done || i < t.stageIndex ? 'done' : i === t.stageIndex && open ? 'current' : 'todo';
    const who = state === 'current' ? t.assigneeName ?? t.assignee : log?.by;
    return { label: who && state !== 'todo' ? `${label} (${who})` : label, at: state === 'done' && log ? stampLabel(log.at) : state === 'current' ? 'In progress' : '', state };
  });
  return {
    id: t.id, no: t.number, source: 'task', workflow: t.workflow, task: t.task, module: t.module ?? '—', relatedCode: t.relatedCode ?? '—', relatedName: t.relatedName ?? '',
    relatedKind: kindOf(t.module), assignee: t.assigneeName ?? t.assignee, assigneeRole: t.assigneeRole ?? '', requester: t.createdBy ?? '—', status: t.status as InstanceStatus,
    priority: t.priority as WorkflowInstance['priority'], due: localIso(t.slaDue), created: localIso(t.createdAt), completed: t.completedAt ? localIso(t.completedAt) : '',
    workOrder: t.workOrder ?? '—', stages: t.stages, stageIndex: t.stageIndex, steps, description: t.description ?? '—', attachments: t.attachments, comments: commentsOf(t.comments),
    mine: t.mine, taskId: null, outcomes: [], can: { advance: open && t.canEdit, complete: open && t.canEdit, reassign: open && t.canEdit, cancel: open && t.canEdit, decide: false }
  };
}

/** ISO week: "W51" and the Monday it starts on */
export function weekOf(date: Date): { label: string; monday: number } {
  const monday = new Date(date.getFullYear(), date.getMonth(), date.getDate() - ((date.getDay() + 6) % 7));
  const thursday = new Date(monday.getFullYear(), monday.getMonth(), monday.getDate() + 3);
  const first = new Date(thursday.getFullYear(), 0, 4);
  const week = 1 + Math.round(((thursday.getTime() - first.getTime()) / 86_400_000 - 3 + ((first.getDay() + 6) % 7)) / 7);
  return { label: `W${String(week).padStart(2, '0')}`, monday: monday.getTime() };
}

/** Rows created and finished in each of the last eight weeks */
export function weeklyOf(rows: { created: string; completed?: string }[], now: number): { labels: string[]; created: number[]; completed: number[] } {
  const today = new Date(now);
  const weeks = Array.from({ length: 8 }, (_, i) => weekOf(new Date(today.getFullYear(), today.getMonth(), today.getDate() - 7 * (7 - i))));
  const count = (dates: (string | undefined)[]) => {
    const mondays = dates.filter((d): d is string => !!d).map((d) => weekOf(new Date(d)).monday);
    return weeks.map((w) => mondays.filter((m) => m === w.monday).length);
  };
  return { labels: weeks.map((w) => w.label), created: count(rows.map((r) => r.created)), completed: count(rows.map((r) => r.completed)) };
}

// ---------- Approvals ----------

export interface ApiApprovalSummary {
  pending: number; approvedThisMonth: number; rejectedThisMonth: number; averageApprovalHours: number | null; slaCompliantPercent: number | null;
}
export interface ApiHistory { runId: string; number: string; title: string | null; step: string | null; action: string; by: string | null; at: string; comment: string | null }
export interface ApiDelegation { id: string; to: string; workflow: string | null; from: string; until: string; reason: string | null; status: Delegation['status'] }

export const historyFromApi = (h: ApiHistory): HistoryEntry => ({
  id: h.number, title: h.title ?? '—', action: h.action, by: h.by ?? '—', at: stampLabel(h.at), comment: h.comment ?? ''
});
export const delegationFromApi = (d: ApiDelegation): Delegation => ({
  id: d.id, to: d.to, scope: d.workflow ?? 'All Workflows', from: d.from, until: d.until, reason: d.reason ?? '—', status: d.status
});

// ---------- SLA & Escalation ----------

export interface ApiRuleLevel { role: string; upToHours: number | null }
export interface ApiRule {
  id: string; code: string; name: string; module: string; description: string | null; workflowCode: string; workflowName: string; slaHours: number; escalationTemplateCode: string | null;
  calendarCode: string | null; status: string; warnAtPercent: number | null; autoEscalation: boolean; notifyOnBreach: boolean; channels: string[]; recipients: string[]; levels: ApiRuleLevel[];
  icon: string | null;
}
export interface ApiTemplate { code: string; name: string; status: string; levels: { level: number; name: string | null; toHours: number | null }[] }
export interface ApiOverview {
  compliance: number | null; completedWithin: number; breached: number; atRisk: number; averageResolutionHours: number | null; improvement: number | null;
  trend: { month: string; compliance: number | null; breaches: number }[];
}
export interface ApiBreach {
  taskId: string; number: string; runNumber: string; workflow: string; step: string; title: string | null; dueAt: string; completedAt: string | null; level: number; levelName: string;
  status: Violation['status']; canEscalate: boolean; canResolve: boolean;
}

const CHANNEL_NAMES: Record<string, string> = { InApp: 'In-App', Email: 'Email', Sms: 'SMS' };
const channelKey = (name: string): string => Object.keys(CHANNEL_NAMES).find((k) => CHANNEL_NAMES[k] === name) ?? name;
export const ALL_HOURS = 'Every hour (24 × 7)';

export const templateLevels = (t: ApiTemplate): EscalationLevel[] =>
  t.levels.map((l, i) => ({ role: l.name ?? `Level ${i + 1}`, upTo: i === t.levels.length - 1 ? null : l.toHours }));

export function ruleFromApi(r: ApiRule, templates: ApiTemplate[], calendars: ApiOptions['calendars']): SlaPolicy {
  const template = r.levels?.length ? undefined : templates.find((t) => t.code === r.escalationTemplateCode);
  return {
    id: r.id, name: r.name, icon: (r.icon ?? 'file') as PolicyIcon, status: r.status === 'Active' ? 'Active' : 'Inactive', module: r.module, workflow: r.workflowName,
    workflowCode: r.workflowCode, targetHrs: r.slaHours, startEvent: 'Task assigned', stopEvent: 'Task completed', warnAtPct: r.warnAtPercent ?? 80, calendarCode: r.calendarCode ?? '',
    businessHours: r.calendarCode ? calendars.find((c) => c.code === r.calendarCode)?.name ?? r.calendarCode : ALL_HOURS,
    exclude: r.calendarCode ? 'Non-working hours and holidays of the calendar' : 'Nothing', autoEscalation: r.autoEscalation, notifyOnBreach: r.notifyOnBreach,
    channels: (r.channels?.length ? r.channels : ['InApp']).map((c) => CHANNEL_NAMES[c] ?? c), recipients: ['Assignee', ...(r.recipients ?? [])].join(', '),
    levels: template ? templateLevels(template) : (r.levels ?? []).map((l) => ({ role: l.role, upTo: l.upToHours }))
  };
}

/** `saved` and its levels as shown: levels that came from a template and weren't changed stay the template's */
export function ruleToApi(p: SlaPolicy, saved?: ApiRule, shown?: SlaPolicy): object {
  const fromTemplate = !!saved?.escalationTemplateCode && !saved.levels?.length && JSON.stringify(p.levels) === JSON.stringify(shown?.levels);
  return {
    name: p.name.trim(), module: p.module, workflow: p.workflowCode, slaHours: p.targetHrs, calendarCode: p.calendarCode || null, description: saved?.description ?? null, status: p.status,
    warnAtPercent: p.warnAtPct, autoEscalation: p.autoEscalation, notifyOnBreach: p.notifyOnBreach, channels: p.channels.map(channelKey),
    recipients: p.recipients.split(',').map((r) => r.trim()).filter((r) => r && r.toLowerCase() !== 'assignee'), icon: p.icon,
    escalationTemplate: fromTemplate ? saved.escalationTemplateCode : null,
    levels: fromTemplate ? [] : p.levels.map((l, i, all) => ({ role: l.role.trim(), upToHours: i === all.length - 1 ? null : l.upTo }))
  };
}

export function breachFromApi(b: ApiBreach, now: number): Violation {
  return {
    id: b.taskId, instance: b.runNumber, workflow: `${b.workflow} – ${b.step}`, due: stampLabel(b.dueAt), delayHrs: Math.round(hoursBetween(b.dueAt, b.completedAt ?? now) * 10) / 10,
    level: b.level, levelName: b.levelName, status: b.status, canEscalate: b.canEscalate, canResolve: b.canResolve
  };
}

// ---------- Builder ----------

export interface ApiAssignee { type: string; value: string | null }
export interface ApiEscalation { afterHours: number; action?: string; to: ApiAssignee[]; [other: string]: unknown }
export interface ApiStep {
  key: string; name: string; type: string; description?: string | null; assignees?: ApiAssignee[]; outcomes?: string[]; slaHours?: number | null; slaCalendarCode?: string | null;
  escalations?: ApiEscalation[]; endResult?: string | null; kind?: string | null; sub?: string | null; priority?: string | null; dueIn?: string | null; actions?: string[];
  sendNotification?: boolean | null; allowReassignment?: boolean | null; reminderHours?: number | null; width?: number | null; height?: number | null; x: number; y: number;
}
export interface ApiTransition {
  from: string; to: string; outcome?: string | null; condition?: WfCondition | null; label?: string | null; fromSide?: string | null; toSide?: string | null;
}
export interface ApiGraph { steps: ApiStep[]; transitions: ApiTransition[] }
export interface ApiIssue { severity: string; stepKey: string | null; message: string }
export interface ApiDefinitionRow {
  id: string; code: string; name: string; module: string | null; status: string; publishedVersion: number | null; latestVersion: number; hasUnpublishedChanges: boolean; updatedAt: string | null;
  workflowType: string; instances: number;
}
export interface ApiDefinition extends Omit<ApiDefinitionRow, 'instances'> {
  description: string | null; recordType: string | null; triggerEvent: string | null; priority: string | null; draft: ApiGraph; issues: ApiIssue[];
}
/** A published version of a workflow (GET definitions/{id}/versions[/{version}]); `live` is the one new runs use */
export interface ApiVersion {
  id: string; definitionId: string; code: string; name: string; version: number; module: string | null; recordType: string | null; triggerEvent: string | null;
  graph: ApiGraph; notes: string | null; publishedBy: string | null; publishedAt: string; live: boolean;
}
export interface ApiSetup {
  saved: boolean; defaultSla: string | null; defaultSlaHours: number | null; calendarCode: string | null; numberPrefix: string; retainDays: number; allowParallelVersions: boolean;
  autoArchive: boolean; notifyOnStart: boolean; notifyOnComplete: boolean; auditTrail: boolean;
}

/** Due-time choice of a step without its own SLA */
export const BY_RULE = 'By SLA rule / default';
export const NO_DEFAULT_SLA = 'None';
export const CONDITION_OPERATORS: Choice[] = [
  { key: 'gt', name: 'is more than' }, { key: 'gte', name: 'is at least' }, { key: 'lt', name: 'is less than' }, { key: 'lte', name: 'is at most' }, { key: 'eq', name: 'is' },
  { key: 'ne', name: 'is not' }, { key: 'contains', name: 'contains' }, { key: 'exists', name: 'is given' }, { key: 'notExists', name: 'is not given' }
];

export const isPublished = (d: ApiDefinitionRow | ApiDefinition): boolean => d.status === 'Published' && !d.hasUnpublishedChanges;

export function definitionRow(d: ApiDefinitionRow): WorkflowSummary {
  const live = isPublished(d);
  return {
    id: d.id, name: d.name, module: d.module ?? '—', type: d.workflowType, version: `v${(live || d.status === 'Archived') && d.publishedVersion ? d.publishedVersion : d.latestVersion + 1}.0`,
    status: d.status === 'Archived' ? 'Inactive' : live ? 'Published' : 'Draft', instances: d.instances, updated: d.updatedAt ? dateLabel(new Date(d.updatedAt)) : '—'
  };
}

/** "4 Hours" counts every hour; "2 Business Days" 8 working hours a day in the calendar, or whole days without one */
export function dueHours(label: string, calendar: string | null): { hours: number | null; calendar: string | null } {
  const m = /^([\d.]+)\s+(Business Day|Hour)s?$/.exec(label.trim());
  if (!m) return { hours: null, calendar: null };
  const n = Number(m[1]);
  return m[2] === 'Hour' ? { hours: n, calendar: null } : { hours: n * (calendar ? 8 : 24), calendar };
}

const KIND_OF_TYPE: Record<string, NodeKind> = { Start: 'start', End: 'end', Approval: 'user', Task: 'user', Condition: 'decision', Automatic: 'system', Timer: 'timer' };
const ASSIGN_NAMES: Record<string, string> = { Role: 'Role', User: 'User', Group: 'User Group', Manager: "Requester's Manager", Requester: 'Requester', DataField: 'Data Field' };
export const API_ASSIGNEE_TYPES = ['Role', 'User', 'User Group', "Requester's Manager", 'Requester'];
const assignKey = (name: string): string => Object.keys(ASSIGN_NAMES).find((k) => ASSIGN_NAMES[k] === name) ?? 'Role';
/** 'Request Info' is left out: nothing on the server acts on it (comments do that job) */
export const API_ACTIONS = TASK_ACTIONS.filter((a) => a !== 'Request Info');
/** Whose tasks can be approved: with an Approve action the element is an approval, else a task that is marked done */
export const isApproval = (n: WfNode): boolean => n.kind === 'user' && n.actions.includes('Approve');
const isDecision = (k: NodeKind): boolean => k === 'decision' || k === 'exclusive';
const size = (kind: NodeKind, rejected: boolean): [number, number] =>
  kind === 'join' ? [30, 30] : isDecision(kind) || kind === 'parallel' ? [190, 84] : kind === 'end' && rejected ? [170, 52] : kind === 'start' || kind === 'end' ? [220, 52] : [270, 52];

export function graphFromApi(g: ApiGraph): { nodes: WfNode[]; edges: WfEdge[] } {
  const nodes = g.steps.map((s) => {
    const kind = s.kind && s.kind in KIND_LABEL ? (s.kind as NodeKind) : KIND_OF_TYPE[s.type] ?? 'system';
    const [w, h] = size(kind, s.endResult === 'Rejected');
    const who = s.assignees?.[0];
    const to = s.escalations?.[0]?.to?.find((a) => a.type === 'Role');
    const every = s.type === 'Approval' ? API_ACTIONS : ['Delegate'];
    return makeNode(s.key, kind, kind === 'join' ? '' : s.name, s.sub ?? (s.endResult === 'Rejected' ? 'Request Rejected' : KIND_LABEL[kind]), s.x, s.y, s.width ?? w, s.height ?? h, {
      description: s.description ?? '', priority: (s.priority ?? 'Medium') as WfNode['priority'], dueIn: s.dueIn ?? (s.slaHours ? `${s.slaHours} Hours` : BY_RULE),
      enableEscalation: !!s.escalations?.length, sendNotification: s.sendNotification !== false, allowReassignment: s.allowReassignment !== false,
      assigneeType: who ? ASSIGN_NAMES[who.type] ?? who.type : 'Role', assignee: who?.value ?? '', actions: s.actions?.length ? [...s.actions] : kind === 'user' ? [...every] : [],
      reminderHrs: s.reminderHours ?? 0, escalateTo: to?.value ?? '', step: s
    });
  });
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const edges = g.transitions.map((t): WfEdge => {
    const [a, b] = [byId.get(t.from), byId.get(t.to)];
    const straight = !a || !b || a.x === b.x;
    return {
      from: t.from, to: t.to, fromSide: (t.fromSide ?? (straight ? 'bottom' : b.x > a.x ? 'right' : 'left')) as Side, toSide: (t.toSide ?? 'top') as Side,
      label: t.label ?? edgeLabel(a, t.outcome, t.condition), outcome: t.outcome ?? undefined, condition: t.condition ?? undefined
    };
  });
  return { nodes: fits(nodes) ? nodes : layout(nodes, edges), edges };
}

function edgeLabel(from: WfNode | undefined, outcome?: string | null, condition?: WfCondition | null): string | undefined {
  if (from && isDecision(from.kind)) return condition ? 'Yes' : 'No';
  return outcome && outcome !== 'Approved' && outcome !== 'Done' ? outcome : undefined;
}

/** Drawn on this canvas: nothing outside it or on top of each other */
function fits(nodes: WfNode[]): boolean {
  const box = (n: WfNode) => ({ l: n.x - n.w / 2, r: n.x + n.w / 2, t: n.y, b: n.y + n.h });
  return nodes.every((n, i) => box(n).l >= 0 && box(n).r <= CANVAS_W && n.y >= 0
    && nodes.slice(i + 1).every((m) => box(n).r <= box(m).l || box(m).r <= box(n).l || box(n).b <= box(m).t || box(m).b <= box(n).t));
}

export const CANVAS_W = 740;

/** Rows by distance from Start, for designs that were not drawn on this canvas */
function layout(nodes: WfNode[], edges: WfEdge[]): WfNode[] {
  const row = new Map<string, number>(nodes.filter((n) => n.kind === 'start').map((n) => [n.id, 0]));
  const queue = [...row.keys()];
  while (queue.length) {
    const from = queue.shift()!;
    for (const e of edges.filter((x) => x.from === from && !row.has(x.to))) { row.set(e.to, row.get(from)! + 1); queue.push(e.to); }
  }
  const last = Math.max(0, ...row.values()) + 1;
  const rows = new Map<number, WfNode[]>();
  for (const n of nodes) { const r = row.get(n.id) ?? last; rows.set(r, [...(rows.get(r) ?? []), n]); }
  const placed: WfNode[] = [];
  let y = 10;
  for (const r of [...rows.keys()].sort((a, b) => a - b)) {
    const list = rows.get(r)!;
    const cell = CANVAS_W / list.length;
    list.forEach((n, i) => placed.push({ ...n, x: Math.round(cell * (i + 0.5)), y, w: Math.min(n.w, cell - 16) }));
    y += Math.max(...list.map((n) => n.h)) + 34;
  }
  return nodes.map((n) => placed.find((p) => p.id === n.id)!);
}

/**
 * Every approval needs a way on after a rejection: adds an arrow to the "Rejected" end where one is missing (and that end
 * when there is none), and takes them away again when nothing needs them.
 */
export function withRejections(nodes: WfNode[], edges: WfEdge[]): { nodes: WfNode[]; edges: WfEdge[] } {
  const byId = new Map(nodes.map((n) => [n.id, n]));
  let list = edges.filter((e) => {
    const from = byId.get(e.from);
    return !(e.outcome === 'Rejected' && from?.kind === 'user' && !isApproval(from) && !from.step?.outcomes?.includes('Rejected'));
  });
  const missing = nodes.filter((n) => isApproval(n) && !list.some((e) => e.from === n.id && e.outcome === 'Rejected'));
  let end = nodes.find((n) => n.kind === 'end' && n.step?.endResult === 'Rejected');
  let all = nodes;
  if (missing.length && !end) {
    const main = nodes.find((n) => n.kind === 'end');
    end = makeNode('rejected', 'end', 'Rejected', 'Request Rejected', 640, main?.y ?? 200, 170, 52, { step: { key: 'rejected', name: 'Rejected', type: 'End', endResult: 'Rejected', x: 0, y: 0 } });
    all = [...nodes, end];
  }
  list = [...list, ...missing.map((n): WfEdge => ({ from: n.id, to: end!.id, fromSide: 'right', toSide: 'top', label: 'Rejected', outcome: 'Rejected' }))];
  if (end && !list.some((e) => e.to === end!.id)) all = all.filter((n) => n !== end);
  return { nodes: all, edges: list };
}

function stepOf(n: WfNode, calendar: string | null): ApiStep {
  const raw = n.step;
  const user = n.kind === 'user';
  const approval = isApproval(n);
  const type = n.kind === 'start' ? 'Start' : n.kind === 'end' ? 'End' : user ? (approval ? 'Approval' : 'Task') : isDecision(n.kind) ? 'Condition' : n.kind === 'timer' ? 'Timer' : 'Automatic';
  const due = raw && (raw.dueIn ?? (raw.slaHours ? `${raw.slaHours} Hours` : BY_RULE)) === n.dueIn ? { hours: raw.slaHours ?? null, calendar: raw.slaCalendarCode ?? null } : dueHours(n.dueIn, calendar);
  const timed = (user || n.kind === 'timer') && due.hours !== null;
  const people = user || n.kind === 'notification';
  const who = { type: assignKey(n.assigneeType), value: n.assignee || null };
  const named = who.type === 'Manager' || who.type === 'Requester' || !!who.value;
  const levels = raw?.escalations ?? [];
  const to = [{ type: 'Role', value: n.escalateTo || null }];
  const sameTarget = levels[0]?.to?.find((a) => a.type === 'Role')?.value === (n.escalateTo || undefined);
  return {
    ...raw, key: n.id, name: n.name.trim() || KIND_LABEL[n.kind], type, kind: n.kind, sub: n.sub.trim() || null, description: n.description.trim() || null, x: n.x, y: n.y, width: n.w, height: n.h,
    priority: user ? n.priority : null, dueIn: timed ? n.dueIn : null, slaHours: timed ? due.hours : null, slaCalendarCode: timed ? due.calendar : null,
    assignees: people && named ? [who, ...(raw?.assignees ?? []).slice(1)] : [], actions: user ? n.actions : [],
    outcomes: type === 'Task' ? (raw?.type === 'Task' ? raw.outcomes ?? [] : []) : [],
    escalations: !user || !timed || !n.enableEscalation ? [] : levels.length ? (sameTarget ? levels : [{ ...levels[0]!, to }, ...levels.slice(1)]) : [{ afterHours: 1, action: 'Notify', to }],
    reminderHours: user && n.reminderHrs > 0 ? n.reminderHrs : null, sendNotification: n.sendNotification, allowReassignment: n.allowReassignment,
    endResult: n.kind === 'end' ? raw?.endResult ?? 'Completed' : null
  };
}

export function graphToApi(nodes: WfNode[], edges: WfEdge[], calendar: string | null): ApiGraph {
  const byId = new Map(nodes.map((n) => [n.id, n]));
  return {
    steps: nodes.map((n) => stepOf(n, calendar)),
    transitions: edges.map((e) => {
      const from = byId.get(e.from);
      const main = e.outcome !== 'Rejected';
      const task = from?.kind === 'user' && !isApproval(from);
      const outcome = !from || from.kind !== 'user' ? null : main && isApproval(from) ? 'Approved' : task && e.outcome === 'Approved' ? null : e.outcome ?? null;
      return { from: e.from, to: e.to, fromSide: e.fromSide, toSide: e.toSide, label: e.label ?? null, outcome, condition: from && isDecision(from.kind) ? e.condition ?? null : null };
    })
  };
}

export const settingsFromApi = (s: ApiSetup): WorkflowSettings => ({
  defaultSla: s.defaultSla ?? NO_DEFAULT_SLA, calendar: s.calendarCode ?? '', numberPrefix: s.numberPrefix, retainDays: s.retainDays, allowParallelVersions: s.allowParallelVersions,
  autoArchive: s.autoArchive, notifyOnStart: s.notifyOnStart, notifyOnComplete: s.notifyOnComplete, auditTrail: s.auditTrail
});

export function settingsToApi(s: WorkflowSettings): object {
  const due = dueHours(s.defaultSla, s.calendar || null);
  const { calendar, ...rest } = s;
  return { ...rest, calendarCode: calendar || null, defaultSla: due.hours === null ? null : s.defaultSla, defaultSlaHours: due.hours, numberPrefix: s.numberPrefix.trim() };
}
