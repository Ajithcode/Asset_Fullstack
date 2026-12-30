import {
  Box, CalendarDays, CalendarX, CircleCheck, ClipboardCheck, Clock, FilePen, FileSearch, Info, Plus, Search,
  Target, TriangleAlert, UserRound, Workflow, Wrench, Zap,
} from 'lucide-angular';
import { Cell, OvPage, Tone } from '../../ov/board/board.model';
import { OvCtx, apiError } from '../../ov/board/ov-api';
import { DASH, assetText, bar, day, num, pct, sevTone, share } from '../../ov/board/ov-fmt';

// ===== GET /api/dashboards/my-tasks-approvals (MyTasksResponse) =====
/** Also the rows of /tasks (MyTaskRow) */
interface TaskRow {
  type: string; id: string; number: string | null; title: string; assetName: string | null; assetTag: string | null; module: string; priority: string | null;
  due: string | null; status: string | null; state: string; link: string | null;
}
interface Decision { approveUrl: string; rejectUrl: string; approveCommentField: string; rejectCommentField: string; rejectNeedsReason: boolean }
/** Also the rows of /approvals (MyApprovalRow) */
interface ApprovalRow {
  source: string; id: string; number: string | null; type: string; title: string | null; assetName: string | null; assetTag: string | null; assets: number; module: string;
  requestedBy: string | null; requestedAt: string | null; ageHours: number | null; due: string | null; priority: string | null; decision: Decision | null;
}
interface Slice { name: string; count: number; percent: number }
export interface MyTasksDto {
  cards: { openTasks: number; pendingApprovals: number; dueToday: number; overdue: number; completed: number; completionRate: number | null };
  tasks: TaskRow[];
  approvals: ApprovalRow[];
  status: Slice[];
  byModule: Slice[];
  upcoming: { overdue: number; dueToday: number; dueNext3Days: number; approvalsOver24Hours: number };
}

const MODULE_ICONS: Record<string, typeof Wrench> = { Maintenance: Wrench, Inspection: Search, Workflow };
const STATUS_TONES: Record<string, Tone> = { Completed: 'green', 'In Progress': 'blue', Open: 'amber', Overdue: 'red' };
const STATE_TONES: Record<string, Tone> = { Overdue: 'red', 'In Progress': 'blue', Open: 'grey' };

const moduleCell = (m: string): Cell => ({ text: m, icon: MODULE_ICONS[m] ?? Box, iconTone: 'purple' });
const prio = (p: string | null): Cell => (p ? { text: p, pill: sevTone(p) as Tone } : DASH);
const ageText = (h: number | null): string => (h == null ? DASH : h >= 48 ? `${Math.floor(h / 24)}d ${h % 24}h` : `${h}h`);
const request = (a: ApprovalRow): string => {
  const what = [a.type, a.title].filter(Boolean).join(' – ');
  const asset = a.assetName || a.assetTag ? ` · ${assetText(a.assetName, a.assetTag)}${a.assets > 1 ? ` +${a.assets - 1}` : ''}` : '';
  return what + asset;
};

/**
 * Approve / Reject of an approval: POST to the service that owns it (MyApprovalDecision), with the comment under the field that
 * service expects. A reason is asked for when the reject call requires one.
 */
function decide(a: ApprovalRow, approve: boolean, ctx: OvCtx): void {
  const d = a.decision;
  if (!d) return;
  const path = approve ? d.approveUrl : d.rejectUrl;
  const url = ctx.api.serviceUrl(path);
  if (!url) {
    ctx.toast('This approval has to be decided in its own module.');
    return;
  }
  const label = a.number ?? a.type;
  const needs = !approve && d.rejectNeedsReason;
  const comment = window.prompt(`${approve ? 'Approve' : 'Reject'} ${label}${needs ? ' – reason (required)' : ' – comment (optional)'}`, '');
  if (comment === null) return;
  if (needs && !comment.trim()) {
    ctx.toast('A reason is required to reject.');
    return;
  }
  const field = approve ? d.approveCommentField : d.rejectCommentField;
  ctx.api.post(url, comment.trim() ? { [field]: comment.trim() } : {}).subscribe({
    next: () => {
      ctx.toast(`${label} ${approve ? 'approved' : 'rejected'}.`);
      ctx.reload();
    },
    error: (err) => ctx.toast(apiError(err, `Could not ${approve ? 'approve' : 'reject'} ${label}.`)),
  });
}

const taskRow = (t: TaskRow): Cell[] => [
  { text: t.number ?? t.id, checkbox: true }, t.title + (t.assetName || t.assetTag ? ` · ${assetText(t.assetName, t.assetTag)}` : ''), moduleCell(t.module),
  prio(t.priority), day(t.due), { text: t.state, status: STATE_TONES[t.state] ?? 'grey' },
];

export function buildMyTasksApprovals(d: MyTasksDto | null, ctx: OvCtx): OvPage {
  const c = d?.cards;
  const tasks = d?.tasks ?? [];
  const approvals = d?.approvals ?? [];
  const mods = d?.byModule ?? [];
  const modMax = Math.max(0, ...mods.map((m) => m.count));
  const statusTotal = (d?.status ?? []).reduce((t, s) => t + s.count, 0);
  const up = d?.upcoming;
  const period = ctx.periodLabel || 'This Week';

  const openTasks = (state?: string) =>
    ctx.list({
      title: state ? `${state} Tasks` : 'My Tasks', path: 'tasks', params: state ? { state } : {},
      columns: [{ label: 'Task ID' }, { label: 'Task / Description' }, { label: 'Module' }, { label: 'Priority', align: 'center' }, { label: 'Due Date' }, { label: 'Status', align: 'center' }],
      row: (t: TaskRow) => taskRow(t).map((cell, i) => (i === 0 && typeof cell !== 'string' ? cell.text : cell)),
    });
  const openApprovals = () =>
    ctx.list({
      title: 'My Approvals', path: 'approvals',
      columns: [{ label: 'Approval ID' }, { label: 'Request / Details' }, { label: 'Module' }, { label: 'Requested By' }, { label: 'Requested' }, { label: 'Age' }, { label: 'Priority', align: 'center' }],
      row: (a: ApprovalRow) => [a.number ?? a.id, request(a), moduleCell(a.module), a.requestedBy ?? DASH, day(a.requestedAt), ageText(a.ageHours), prio(a.priority)],
    });

  return {
    crumb: 'My Tasks / Approvals',
    title: 'Dashboard – My Tasks / Approvals',
    subtitle: 'Your assigned tasks, pending approvals and action items across Asset360 modules.',
    icon: ClipboardCheck,
    filters: { organization: true, site: true, period },
    kpis: [
      { label: 'My Open Tasks', value: num(c?.openTasks ?? 0), icon: ClipboardCheck, tone: 'purple' },
      { label: 'Pending Approvals', value: num(c?.pendingApprovals ?? 0), icon: UserRound, tone: 'purple' },
      { label: 'Due Today', value: num(c?.dueToday ?? 0), icon: CalendarDays, tone: 'red', valueTone: 'red' },
      { label: 'Overdue', value: num(c?.overdue ?? 0), icon: CalendarX, tone: 'red', valueTone: 'red' },
      { label: `Completed (${period})`, value: num(c?.completed ?? 0), icon: CircleCheck, tone: 'green' },
      { label: 'My Task Completion', value: pct(c?.completionRate), icon: Target, tone: 'purple' },
    ],
    panels: [
      {
        title: `My Tasks (${num(c?.openTasks ?? 0)})`, icon: ClipboardCheck, span: 6, viewAll: true, onViewAll: () => openTasks(),
        widgets: [{
          kind: 'table',
          tabColumn: 2,
          tabs: [{ label: `All (${num(c?.openTasks ?? 0)})` }, ...mods.map((m) => ({ label: `${m.name} (${num(m.count)})`, match: m.name }))],
          columns: [
            { label: 'Task ID' }, { label: 'Task / Description' }, { label: 'Module' }, { label: 'Priority', align: 'center' },
            { label: 'Due Date' }, { label: 'Status', align: 'center' },
          ],
          rows: tasks.map(taskRow),
        }],
      },
      {
        title: `My Approvals (${num(c?.pendingApprovals ?? 0)})`, icon: UserRound, span: 6, viewAll: true, onViewAll: () => openApprovals(),
        widgets: [{
          kind: 'table',
          columns: [
            { label: 'Approval ID' }, { label: 'Request / Details' }, { label: 'Module' }, { label: 'Requested By' }, { label: 'Age' },
            { label: 'Action', align: 'center' },
          ],
          rows: approvals.map((a) => [a.number ?? a.id, request(a), moduleCell(a.module), a.requestedBy ?? DASH, ageText(a.ageHours),
            a.decision
              ? { text: '', actions: true, onApprove: () => decide(a, true, ctx), onReject: () => decide(a, false, ctx) }
              : { text: '', actions: true }]),
        }],
      },
      {
        title: 'Task Status Overview', icon: ClipboardCheck, span: 4,
        widgets: [{
          kind: 'donut', center: num(statusTotal), centerLabel: 'Tasks',
          slices: (d?.status ?? []).map((s) => ({ name: s.name, value: s.count, tone: STATUS_TONES[s.name] ?? 'grey', pct: share(s.percent) })),
        }],
      },
      {
        title: 'Tasks by Module', icon: Wrench, span: 4,
        widgets: [{ kind: 'hbars', ramp: true, rows: mods.map((m) => ({ label: m.name, value: `${num(m.count)} ${share(m.percent)}`, pct: bar(m.count, modMax), icon: MODULE_ICONS[m.name] ?? Box })) }],
      },
      {
        title: 'Upcoming & At-Risk', icon: CalendarDays, span: 4,
        widgets: [{ kind: 'alerts', items: [
          { icon: TriangleAlert, tone: 'red', strong: num(up?.overdue ?? 0), text: 'tasks are overdue', onClick: () => openTasks('Overdue') },
          { icon: Clock, tone: 'amber', strong: num(up?.dueToday ?? 0), text: 'tasks are due today', onClick: () => openTasks() },
          { icon: CalendarDays, tone: 'purple', strong: num(up?.dueNext3Days ?? 0), text: 'tasks due in next 3 days', onClick: () => openTasks() },
          { icon: Info, tone: 'blue', strong: num(up?.approvalsOver24Hours ?? 0), text: 'approvals pending > 24 hours', onClick: () => openApprovals() },
        ] }],
      },
      {
        title: 'Quick Actions', icon: Zap, span: 12,
        widgets: [{ kind: 'actions', items: [
          { icon: Plus, label: 'Create Work Order' },
          { icon: CalendarDays, label: 'Schedule Maintenance' },
          { icon: FileSearch, label: 'Create Inspection' },
          { icon: Box, label: 'Raise Purchase Request' },
          { icon: CircleCheck, label: 'Submit for Approval' },
          { icon: FilePen, label: 'Update Task Status' },
        ] }],
      },
    ],
  };
}
