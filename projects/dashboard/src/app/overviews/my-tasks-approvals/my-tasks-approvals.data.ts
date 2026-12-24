import {
  Box, CalendarDays, CalendarX, CircleCheck, ClipboardCheck, Clock, Ellipsis, FilePen, FileSearch, FileText, Info, Plus, Search,
  Settings, ShieldCheck, Target, TriangleAlert, UserRound, Wrench, Zap,
} from 'lucide-angular';
import { OvPage } from '../../ov/board/board.model';
import { fmtDate, n, p } from '../figures';

type Prio = 'High' | 'Medium' | 'Low';
interface Task { id: string; text: string; module: 'Maintenance' | 'Inspection'; priority: Prio; due: string; status: 'Open' | 'In Progress' | 'Pending'; overdue: boolean }
/** "YYYY-MM-DD" for today + `offset` days (local time). */
const isoDay = (offset: number) => { const d = new Date(); d.setDate(d.getDate() + offset); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
const today = isoDay(0);
const in3 = isoDay(3);

/** The signed-in user's tasks: empty until the tasks API is connected to this board. */
const TASKS: Task[] = [];
const doneThisWeek = 0;
const T = TASKS.length;
const byModule = (m: string) => TASKS.filter((t) => t.module === m).length;
const overdue = TASKS.filter((t) => t.overdue).length;
const dueToday = TASKS.filter((t) => t.due === today).length;
const due3 = TASKS.filter((t) => t.due > today && t.due <= in3).length;
const inProg = TASKS.filter((t) => t.status === 'In Progress').length;
/** Pending approvals: empty until the approvals API is connected to this board. */
const APPROVALS: { id: string; text: string; by: string; age: string }[] = [];
const priPill = (v: Prio) => (v === 'High' ? 'red' : v === 'Low' ? 'green' : 'amber') as 'red' | 'amber' | 'green';
const stat = (v: Task['status']) => (v === 'In Progress' ? 'blue' : v === 'Pending' ? 'grey' : 'red') as 'blue' | 'grey' | 'red';

export const MY_TASKS_APPROVALS: OvPage = {
  crumb: 'My Tasks / Approvals',
  title: 'Dashboard – My Tasks / Approvals',
  subtitle: 'Your assigned tasks, pending approvals and action items across Asset360 modules.',
  icon: ClipboardCheck,
  filters: { organization: true, site: true, period: 'This Week' },
  kpis: [
    { label: 'My Open Tasks', value: n(T), icon: ClipboardCheck, tone: 'purple' },
    { label: 'Pending Approvals', value: n(APPROVALS.length), icon: UserRound, tone: 'purple' },
    { label: 'Due Today', value: n(dueToday), icon: CalendarDays, tone: 'red', valueTone: 'red' },
    { label: 'Overdue', value: n(overdue), icon: CalendarX, tone: 'red', valueTone: 'red' },
    { label: 'Completed (This Week)', value: n(doneThisWeek), icon: CircleCheck, tone: 'green' },
    { label: 'My Task Completion', value: p(doneThisWeek, doneThisWeek + T), icon: Target, tone: 'purple' },
  ],
  panels: [
    {
      title: `My Tasks (${T})`, icon: ClipboardCheck, span: 6, viewAll: true,
      widgets: [{
        kind: 'table',
        tabColumn: 2,
        tabs: [
          { label: `All (${T})` },
          { label: `Maintenance (${byModule('Maintenance')})`, match: 'Maintenance' },
          { label: `Inspection (${byModule('Inspection')})`, match: 'Inspection' },
        ],
        columns: [
          { label: 'Task ID' }, { label: 'Task / Description' }, { label: 'Module' }, { label: 'Priority', align: 'center' },
          { label: 'Due Date' }, { label: 'Status', align: 'center' },
        ],
        rows: TASKS.slice(0, 12).map((t) => [{ text: t.id, checkbox: true }, t.text, t.module === 'Maintenance' ? { text: 'Maintenance', icon: Wrench, iconTone: 'purple' as const } : { text: 'Inspection', icon: Search, iconTone: 'purple' as const }, { text: t.priority, pill: priPill(t.priority) }, fmtDate(t.due), { text: t.status, status: stat(t.status) }]),
      }],
    },
    {
      title: `My Approvals (${APPROVALS.length})`, icon: UserRound, span: 6, viewAll: true,
      widgets: [{
        kind: 'table',
        columns: [
          { label: 'Approval ID' }, { label: 'Request / Details' }, { label: 'Module' }, { label: 'Requested By' }, { label: 'Age' },
          { label: 'Action', align: 'center' },
        ],
        rows: APPROVALS.map((x) => [x.id, x.text, { text: 'Assets', icon: Box, iconTone: 'purple' as const }, x.by, x.age, { text: '', actions: true }]),
      }],
    },
    {
      title: 'Task Status Overview', icon: ClipboardCheck, span: 4,
      widgets: [{
        kind: 'donut', center: n(T + doneThisWeek), centerLabel: 'Tasks',
        slices: [
          { name: 'Completed', value: doneThisWeek, tone: 'green', pct: `(${p(doneThisWeek, T + doneThisWeek)})` },
          { name: 'In Progress', value: inProg, tone: 'blue', pct: `(${p(inProg, T + doneThisWeek)})` },
          { name: 'Pending / Open', value: Math.max(0, T - inProg - overdue), tone: 'amber', pct: `(${p(Math.max(0, T - inProg - overdue), T + doneThisWeek)})` },
          { name: 'Overdue', value: overdue, tone: 'red', pct: `(${p(overdue, T + doneThisWeek)})` },
        ],
      }],
    },
    {
      title: 'Tasks by Module', icon: Wrench, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: [
        { label: 'Maintenance', value: String(byModule('Maintenance')), pct: byModule('Maintenance') ? 100 : 0, icon: Wrench },
        { label: 'Inspection', value: String(byModule('Inspection')), pct: Math.round((byModule('Inspection') / (byModule('Maintenance') || 1)) * 100), icon: Search },
      ] }],
    },
    {
      title: 'Upcoming & At-Risk', icon: CalendarDays, span: 4,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: String(overdue), text: 'tasks are overdue' },
        { icon: Clock, tone: 'amber', strong: String(dueToday), text: 'tasks are due today' },
        { icon: CalendarDays, tone: 'purple', strong: String(due3), text: 'tasks due in next 3 days' },
        { icon: Info, tone: 'blue', strong: String(APPROVALS.filter((x) => parseInt(x.age, 10) > 24).length), text: 'approvals pending > 24 hours' },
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
