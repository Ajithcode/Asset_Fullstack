import {
  Award, Bell, Boxes, CalendarDays, ChartLine, CircleAlert, CircleCheck, CirclePause, ClipboardCheck, ClipboardList,
  Hourglass, Info, Settings, ShieldAlert, TriangleAlert, Wrench,
} from 'lucide-angular';
import { OvPage } from '../../ov/board/board.model';
import { FIG, assetLabel, fmtDate, n, p, lastDays } from '../figures';

const DAYS = lastDays(10, 3);

const I = FIG.insp;
const findings = FIG.inspRemarks + FIG.inspFail;
const catMax = FIG.inspByCategory[0]?.count || 1;
const KIND_TONES = ['green', 'blue', 'amber', 'violet'] as const;
const actClosed = Math.ceil(findings / 2);
const actOverdue = FIG.inspFail ? 1 : 0;
const actProgress = Math.ceil((findings - actClosed - actOverdue) / 2);
const actPending = Math.max(0, findings - actClosed - actOverdue - actProgress);
const prio = (c: string) => ({ text: c === 'Critical' ? 'High' : c, pill: (c === 'Critical' || c === 'High' ? 'red' : c === 'Low' ? 'green' : 'amber') as 'red' | 'amber' | 'green' });

export const INSPECTION_OVERVIEW: OvPage = {
  crumb: 'Inspection Overview',
  title: 'Dashboard – Inspection Overview',
  subtitle: 'Complete view of inspections, compliance, findings and corrective actions.',
  icon: ClipboardCheck,
  filters: { organization: true, site: true, period: 'Last 30 Days' },
  kpis: [
    { label: 'Total Inspections', value: n(I.total), icon: ClipboardList, tone: 'purple', delta: '+7.9%' },
    { label: 'Completed', value: n(I.completed), icon: CircleCheck, tone: 'green', suffix: `(${p(I.completed, I.total)})` },
    { label: 'In Progress', value: n(I.inProgress), icon: Hourglass, tone: 'purple', suffix: `(${p(I.inProgress, I.total)})`, suffixTone: 'blue' },
    { label: 'Scheduled', value: n(I.scheduled), icon: CirclePause, tone: 'amber', suffix: `(${p(I.scheduled, I.total)})` },
    { label: 'Overdue', value: n(I.overdue), icon: TriangleAlert, tone: 'red', suffix: `(${p(I.overdue, I.total)})` },
    { label: 'Compliance Rate', value: p(I.completed - FIG.inspFail, I.completed), icon: Award, tone: 'purple', delta: '+1.8%' },
  ],
  panels: [
    {
      title: 'Inspections by Type', icon: Settings, span: 4,
      widgets: [{
        kind: 'donut', center: n(I.total), centerLabel: 'Inspections',
        slices: FIG.inspByKind.map((k, i) => ({ name: k.name, value: k.count, tone: KIND_TONES[i % KIND_TONES.length], pct: `(${p(k.count, I.total)})` })),
      }],
    },
    {
      title: 'Inspection Compliance Trend', icon: ChartLine, span: 4, delta: '+1.8%', deltaNote: 'vs. previous 30 days',
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 80, max: 100, format: 'pct', badge: p(I.completed - FIG.inspFail, I.completed), legend: false, height: 200,
        series: [{ name: 'Compliance', values: [88.0, 88.9, 89.7, 90.5, 91.2, 91.8, 92.6, 93.2, 93.9, Math.round(((I.completed - FIG.inspFail) / (I.completed || 1)) * 1000) / 10], area: true, tone: 'violet' }],
      }],
    },
    {
      title: 'Inspection Results', icon: Award, span: 4,
      widgets: [{
        kind: 'donut', center: n(I.completed), centerLabel: 'Completed',
        slices: [
          { name: 'Passed', value: FIG.inspPassed, tone: 'green', pct: `(${p(FIG.inspPassed, I.completed)})` },
          { name: 'Passed with remarks', value: FIG.inspRemarks, tone: 'amber', pct: `(${p(FIG.inspRemarks, I.completed)})` },
          { name: 'Failed', value: FIG.inspFail, tone: 'red', pct: `(${p(FIG.inspFail, I.completed)})` },
        ],
      }],
    },
    {
      title: 'Findings by Severity', icon: ShieldAlert, span: 3,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: ['Minor\n(Low)', 'Major\n(Medium)', 'Critical\n(High)'], min: 0, max: Math.max(4, findings + 2),
        showValues: true, legend: false, height: 190, barTones: ['green', 'amber', 'red'],
        series: [{ name: 'Findings', values: [FIG.inspRemarks, FIG.inspFail, 0], tone: 'green' }],
      }],
    },
    {
      title: 'Corrective Action Status', icon: Wrench, span: 3,
      widgets: [{
        kind: 'donut', center: n(findings), centerLabel: 'Findings',
        slices: [
          { name: 'Closed', value: actClosed, tone: 'green', pct: `(${p(actClosed, findings)})` },
          { name: 'In Progress', value: actProgress, tone: 'blue', pct: `(${p(actProgress, findings)})` },
          { name: 'Pending', value: actPending, tone: 'amber', pct: `(${p(actPending, findings)})` },
          { name: 'Overdue', value: actOverdue, tone: 'red', pct: `(${p(actOverdue, findings)})` },
        ],
      }],
    },
    {
      title: 'Inspections by Asset Category', icon: Boxes, span: 3,
      widgets: [{ kind: 'hbars', ramp: true, rows: FIG.inspByCategory.map((c) => ({ label: c.name, value: `${n(c.count)} (${p(c.count, I.total)})`, pct: Math.round((c.count / catMax) * 100) })) }],
    },
    {
      title: 'Inspection Schedule Status', icon: CalendarDays, span: 3, stack: true,
      widgets: [
        { kind: 'lead', value: p(I.total - I.overdue, I.total), label: 'Schedule Adherence', icon: CalendarDays, tone: 'purple', delta: '+1.6%' },
        { kind: 'stats', rows: [
          { label: 'On Schedule', value: `${n(I.total - I.overdue)} (${p(I.total - I.overdue, I.total)})`, icon: CircleCheck, tone: 'green' },
          { label: 'Missed', value: `${n(I.overdue)} (${p(I.overdue, I.total)})`, icon: CircleAlert, tone: 'red' },
        ] },
      ],
    },
    {
      title: 'Upcoming Inspections (Next 7 Days)', icon: CalendarDays, span: 7, viewAll: true,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Inspection ID' }, { label: 'Asset / Location' }, { label: 'Inspection Type' }, { label: 'Due Date' }, { label: 'Priority', align: 'center' }],
        rows: FIG.inspUpcoming.map((i) => [i.code, assetLabel(i.assetTag), i.title.split(' - ')[0].replace(' inspection', ''), fmtDate(i.due), prio(i.priority)]),
      }],
    },
    {
      title: 'Inspection Alerts & Actions', icon: Bell, span: 5, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(I.overdue), text: 'overdue inspections require immediate attention' },
        { icon: CircleAlert, tone: 'amber', strong: n(FIG.inspFail), text: 'failed inspections pending corrective action' },
        { icon: Info, tone: 'blue', strong: n(I.inProgress), text: 'inspections in progress' },
        { icon: CalendarDays, tone: 'purple', strong: n(FIG.inspDue7), text: 'inspections scheduled in next 7 days' },
      ] }],
    },
  ],
};
