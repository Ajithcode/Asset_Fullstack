import {
  Award, Bell, CalendarCheck, CalendarDays, ChartLine, CircleAlert, CircleCheck, ClipboardCheck, Clock, FileClock, Info, Layers,
  MapPin, Scale, ShieldCheck, Target, TriangleAlert,
} from 'lucide-angular';
import { OvPage } from '../../ov/board/board.model';
import { lastDays } from '../figures';

// Compliance figures come from the compliance API once it is connected; until then the board shows zeros and empty lists.

const DAYS = lastDays(10, 3);

export const COMPLIANCE_OVERVIEW: OvPage = {
  crumb: 'Compliance Overview',
  title: 'Dashboard – Compliance Overview',
  subtitle: 'Regulatory, statutory and internal compliance status across assets, sites and operations.',
  icon: ShieldCheck,
  filters: { organization: true, site: true, period: 'Last 30 Days' },
  kpis: [
    { label: 'Overall Compliance', value: '0%', icon: ClipboardCheck, tone: 'blue' },
    { label: 'Compliant Items', value: '0', icon: CircleCheck, tone: 'green' },
    { label: 'Minor Non-compliance', value: '0', icon: TriangleAlert, tone: 'amber' },
    { label: 'Major Non-compliance', value: '0', icon: TriangleAlert, tone: 'red' },
    { label: 'Due for Compliance', value: '0', icon: CalendarCheck, tone: 'blue' },
    { label: 'Overdue Compliance', value: '0', icon: FileClock, tone: 'purple' },
  ],
  panels: [
    {
      title: 'Compliance by Category', icon: Layers, span: 4,
      widgets: [{
        kind: 'donut', center: '0%', centerLabel: 'Overall Compliance',
        slices: [],
      }],
    },
    {
      title: 'Compliance Trend', icon: ChartLine, span: 4,
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 0, max: 100, format: 'pct', legend: false, height: 200,
        series: [{ name: 'Compliance', values: DAYS.map(() => 0), area: true, tone: 'purple' }],
      }],
    },
    {
      title: 'Compliance by Site', icon: MapPin, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: [] }],
    },
    {
      title: 'Regulatory / Standards Compliance', icon: Scale, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Standard / Regulation' }, { label: 'Status' }, { label: 'Compliance', align: 'right' }],
        rows: [],
      }],
    },
    {
      title: 'Compliance Schedule', icon: CalendarDays, span: 4,
      widgets: [{
        kind: 'donut', center: '0', centerLabel: 'Due Items',
        slices: [],
      }],
    },
    {
      title: 'Certifications & Permits', icon: Award, span: 4,
      widgets: [{ kind: 'tiles', cols: 4, items: [
        { icon: FileClock, label: 'Total Certifications', value: '0', tone: 'purple' },
        { icon: CircleCheck, label: 'Valid', value: '0', tone: 'green' },
        { icon: Clock, label: 'Expiring (≤ 30 Days)', value: '0', tone: 'amber' },
        { icon: TriangleAlert, label: 'Expired', value: '0', tone: 'red' },
      ] }],
    },
    {
      title: 'Non-compliance & Actions', icon: Target, span: 6,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Ref. No.' }, { label: 'Asset / Location' }, { label: 'Requirement' }, { label: 'Severity', align: 'center' }, { label: 'Status', align: 'center' }],
        rows: [],
      }],
    },
    {
      title: 'Key Insights & Alerts', icon: Bell, span: 6, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: '0', text: 'major non-compliance items require immediate attention' },
        { icon: CircleAlert, tone: 'amber', strong: '0', text: 'compliance activities due in the next 60 days' },
        { icon: Info, tone: 'blue', strong: '0', text: 'certifications expiring within 30 days' },
        { icon: CalendarDays, tone: 'purple', strong: '0', text: 'overdue compliance items' },
      ] }],
    },
  ],
};
