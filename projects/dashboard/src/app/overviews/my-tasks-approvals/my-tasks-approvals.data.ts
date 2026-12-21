import {
  Box, CalendarDays, CalendarX, CircleCheck, ClipboardCheck, Clock, Ellipsis, FilePen, FileSearch, FileText, Info, Plus, Search,
  Settings, ShieldCheck, Target, TriangleAlert, UserRound, Wrench, Zap,
} from 'lucide-angular';
import { SAMPLE_DISPOSALS, SAMPLE_INSPECTIONS, SAMPLE_PEOPLE, SAMPLE_WORK_ORDERS, sampleDay } from 'shared-ui';
import { OvPage } from '../../ov/board/board.model';
import { assetLabel, fmtDate, n, p } from '../figures';

type Prio = 'High' | 'Medium' | 'Low';
interface Task { id: string; text: string; module: 'Maintenance' | 'Inspection'; priority: Prio; due: string; status: 'Open' | 'In Progress' | 'Pending'; overdue: boolean }
const prio = (c: string): Prio => (c === 'Critical' || c === 'High' ? 'High' : c === 'Low' ? 'Low' : 'Medium');
const today = sampleDay(0);
const in3 = sampleDay(3);
const in7 = sampleDay(7);

/** The demo user's tasks: open work orders and inspections due within the next 7 days (or overdue), from the shared sample dataset. */
const TASKS: Task[] = [
  ...SAMPLE_WORK_ORDERS.filter((w) => w.status !== 'Completed' && w.due <= in7).map((w): Task => ({
    id: w.code, text: `${w.kind === 'Preventive' ? 'Complete PM' : w.kind === 'Corrective' ? 'Complete repair' : 'Review condition alert'} – ${assetLabel(w.assetTag)}`,
    module: 'Maintenance', priority: prio(w.priority), due: w.due, status: w.status === 'In Progress' ? 'In Progress' : w.status === 'On Hold' ? 'Pending' : 'Open', overdue: w.overdue,
  })),
  ...SAMPLE_INSPECTIONS.filter((i) => i.status !== 'Completed' && i.dayOffset <= 7).map((i): Task => ({
    id: i.code, text: `${i.status === 'In Progress' ? 'Finish' : 'Carry out'} inspection – ${assetLabel(i.assetTag)}`,
    module: 'Inspection', priority: i.status === 'Overdue' ? 'High' : 'Medium', due: sampleDay(i.dayOffset), status: i.status === 'In Progress' ? 'In Progress' : 'Open', overdue: i.status === 'Overdue',
  })),
].sort((a, b) => a.due.localeCompare(b.due));
const doneThisWeek = SAMPLE_WORK_ORDERS.filter((w) => w.completed && w.completed >= sampleDay(-7)).length + SAMPLE_INSPECTIONS.filter((i) => i.status === 'Completed' && i.dayOffset >= -7).length;
const T = TASKS.length;
const byModule = (m: string) => TASKS.filter((t) => t.module === m).length;
const overdue = TASKS.filter((t) => t.overdue).length;
const dueToday = TASKS.filter((t) => t.due === today).length;
const due3 = TASKS.filter((t) => t.due > today && t.due <= in3).length;
const inProg = TASKS.filter((t) => t.status === 'In Progress').length;
const APPROVALS = SAMPLE_DISPOSALS.filter((d) => d.status === 'Pending').map((d, i) => ({
  id: `APR-${String(1421 + i).padStart(5, '0')}`, text: `Asset Disposal – ${assetLabel(d.assetTag)}`, by: SAMPLE_PEOPLE[1 + (i % (SAMPLE_PEOPLE.length - 1))].name, age: `${Math.max(1, d.daysAgo) * 24}h`,
}));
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
        { label: 'Maintenance', value: String(byModule('Maintenance')), pct: 100, icon: Wrench },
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
