import {
  Bell, CalendarDays, ChartColumn, CircleAlert, CircleCheck, CirclePause, ClipboardList, Clock, Hourglass, Info, Target, TriangleAlert,
  UserCog, Wrench,
} from 'lucide-angular';
import { RoleBoard } from '../../../ov/board/board.model';
import { ALL_SITES, DAYS, FIG, assetLabel, bannerFilters, fmtDate, n, p, technicianRows } from './shared';

const ME = technicianRows()[0];
const mine = ME?.wos ?? [];
const st = (s: string) => mine.filter((w) => w.status === s).length;
const overdue = mine.filter((w) => w.overdue).length;
const next5 = mine.filter((w) => w.status !== 'Completed').sort((a, b) => a.due.localeCompare(b.due)).slice(0, 5);
const kinds = ['Preventive', 'Corrective', 'Predictive'].map((k) => ({ k, c: mine.filter((w) => w.kind === k).length }));
const pr = (v: string) => ({ text: v === 'Critical' ? 'High' : v, status: (v === 'Critical' || v === 'High' ? 'red' : v === 'Low' ? 'green' : 'amber') as 'red' | 'green' | 'amber' });

export const TECHNICIAN: RoleBoard = {
  key: 'technician',
  label: 'Technician',
  icon: UserCog,
  heading: 'Technician',
  subtitle: 'My assigned work orders, tasks, schedules and performance.',
  boardTitle: 'Technician Dashboard',
  boardSubtitle: 'My work, schedules, asset assignments and service performance.',
  filters: bannerFilters('pin', ALL_SITES),
  kpis: [
    { label: 'My Work Orders', value: n(mine.length), icon: ClipboardList, tone: 'purple' },
    { label: 'Completed', value: n(st('Completed')), icon: CircleCheck, tone: 'green', suffix: `(${p(st('Completed'), mine.length)})` },
    { label: 'In Progress', value: n(st('In Progress')), icon: Hourglass, tone: 'purple', suffix: `(${p(st('In Progress'), mine.length)})`, suffixTone: 'blue' },
    { label: 'On Hold', value: n(st('On Hold')), icon: CirclePause, tone: 'amber', suffix: `(${p(st('On Hold'), mine.length)})`, suffixTone: 'orange' },
    { label: 'Overdue', value: n(overdue), icon: TriangleAlert, tone: 'red', suffix: `(${p(overdue, mine.length)})` },
    { label: 'Avg. Completion Time', value: '6.4 hrs', icon: Clock, tone: 'purple', delta: '-18.5%' },
  ],
  panels: [
    {
      title: 'My Work Orders by Type', icon: Wrench, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: kinds.map((x) => ({ label: x.k === 'Preventive' ? 'Preventive (PM)' : x.k === 'Corrective' ? 'Corrective (CM)' : x.k, value: `${x.c} (${p(x.c, mine.length)})`, pct: Math.round((x.c / (Math.max(...kinds.map((y) => y.c)) || 1)) * 100) })) }],
    },
    {
      title: 'My Work Order Status', icon: Target, span: 4,
      widgets: [{
        kind: 'donut', center: n(mine.length), centerLabel: 'Work Orders',
        slices: [
          { name: 'Completed', value: st('Completed'), tone: 'green', pct: `(${p(st('Completed'), mine.length)})` },
          { name: 'In Progress', value: st('In Progress'), tone: 'blue', pct: `(${p(st('In Progress'), mine.length)})` },
          { name: 'On Hold', value: st('On Hold'), tone: 'amber', pct: `(${p(st('On Hold'), mine.length)})` },
          { name: 'Open', value: st('Open'), tone: 'violet', pct: `(${p(st('Open'), mine.length)})` },
        ],
      }],
    },
    {
      title: 'My Performance Trend', icon: ChartColumn, span: 4, delta: '+5.8%', deltaNote: 'vs. previous 30 days',
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 70, max: 100, format: 'pct', badge: '92.6%', legend: false, height: 190,
        series: [{ name: 'Performance', values: [83.5, 85, 87, 87, 87, 88.5, 89.5, 90, 91.5, 92.6], area: true, tone: 'purple' }],
      }],
    },
    {
      title: 'My Assigned Work Orders (Next 5)', icon: ClipboardList, span: 5, viewAll: true,
      widgets: [{ kind: 'table', columns: [{ label: 'WO No.' }, { label: 'Asset / Location' }, { label: 'Task Description' }, { label: 'Priority', align: 'center' }, { label: 'Due Date' }], rows: next5.map((w) => [w.code, assetLabel(w.assetTag), w.title, pr(w.priority), fmtDate(w.due)]) }],
    },
    {
      title: "Today's Tasks", icon: CalendarDays, span: 3,
      widgets: [{ kind: 'checklist', items: [
        { text: 'Safety Check & Site Preparation', done: true },
        ...(next5[0] ? [{ text: `Service – ${assetLabel(next5[0].assetTag)}` }] : []),
        { text: 'Replace Consumables & Test Run' },
        { text: 'Update Readings in Asset360' },
        { text: 'Close Work Order & Capture Evidence' },
      ] }],
    },
    {
      title: 'Alerts & Notifications', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(overdue), text: 'overdue work orders', chevron: true },
        { icon: CircleAlert, tone: 'amber', strong: n(mine.filter((w) => w.status !== 'Completed' && (w.priority === 'Critical' || w.priority === 'High')).length), text: 'high-priority work orders open', chevron: true },
        { icon: Info, tone: 'blue', strong: n(st('On Hold')), text: 'work orders on hold', chevron: true },
        { icon: Wrench, tone: 'blue', strong: n(FIG.woOpenByKind('Preventive')), text: 'PM work orders open across the plant', chevron: true },
      ] }],
    },
  ],
};
