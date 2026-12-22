import {
  Award, Bell, CalendarCheck, CalendarDays, ChartLine, CircleAlert, CircleCheck, ClipboardCheck, Clock, FileClock, Info, Layers,
  Leaf, MapPin, Scale, ShieldCheck, Target, TriangleAlert,
} from 'lucide-angular';
import { SAMPLE_ASSETS, SAMPLE_SITES } from 'shared-ui';
import { OvPage } from '../../ov/board/board.model';
import { assetLabel, lastDays } from '../figures';

/** First asset of a type, as "name (tag)". */
const ofType = (type: string): string => assetLabel(SAMPLE_ASSETS.find((a) => a.type === type)?.tag ?? '');
const SITE_SCORES = [98.7, 97.6, 96.9];

const DAYS = lastDays(10, 3);

export const COMPLIANCE_OVERVIEW: OvPage = {
  crumb: 'Compliance Overview',
  title: 'Dashboard – Compliance Overview',
  subtitle: 'Regulatory, statutory and internal compliance status across assets, sites and operations.',
  icon: ShieldCheck,
  filters: { organization: true, site: true, period: 'Last 30 Days' },
  kpis: [
    { label: 'Overall Compliance', value: '96.8%', icon: ClipboardCheck, tone: 'blue', delta: '+1.9%' },
    { label: 'Compliant Items', value: '7,620', icon: CircleCheck, tone: 'green' },
    { label: 'Minor Non-compliance', value: '148', icon: TriangleAlert, tone: 'amber', suffix: '(1.9%)' },
    { label: 'Major Non-compliance', value: '52', icon: TriangleAlert, tone: 'red', suffix: '(0.7%)' },
    { label: 'Due for Compliance', value: '126', icon: CalendarCheck, tone: 'blue' },
    { label: 'Overdue Compliance', value: '44', icon: FileClock, tone: 'purple', delta: '-12.0%', good: true },
  ],
  panels: [
    {
      title: 'Compliance by Category', icon: Layers, span: 4,
      widgets: [{
        kind: 'donut', center: '96.8%', centerLabel: 'Overall Compliance',
        slices: [
          { name: 'Safety (HSE)', value: 42, tone: 'green', text: '98.5%', pct: '' },
          { name: 'Statutory / Regulatory', value: 20, tone: 'blue', text: '97.2%', pct: '' },
          { name: 'Quality (ISO)', value: 14, tone: 'amber', text: '96.6%', pct: '' },
          { name: 'Environmental (EMS)', value: 12, tone: 'orange', text: '95.8%', pct: '' },
          { name: 'Asset / Equipment', value: 8, tone: 'purple', text: '96.1%', pct: '' },
          { name: 'Other', value: 4, tone: 'grey', text: '95.9%', pct: '' },
        ],
      }],
    },
    {
      title: 'Compliance Trend', icon: ChartLine, span: 4, delta: '+1.9%', deltaNote: 'vs. previous 30 days',
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 90, max: 100, format: 'pct', badge: '96.8%', legend: false, height: 200,
        series: [{ name: 'Compliance', values: [94.6, 95.0, 95.1, 95.1, 95.5, 95.7, 95.8, 96.0, 96.2, 96.8], area: true, tone: 'purple' }],
      }],
    },
    {
      title: 'Compliance by Site', icon: MapPin, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: SAMPLE_SITES.map((x, i) => ({ label: `${x.name} (${x.city})`, value: `${SITE_SCORES[i]}%`, pct: SITE_SCORES[i] })) }],
    },
    {
      title: 'Regulatory / Standards Compliance', icon: Scale, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Standard / Regulation' }, { label: 'Status' }, { label: 'Compliance', align: 'right' }],
        rows: [
          ['ISO 9001 (Quality)', { text: 'Compliant', status: 'green', icon: CircleCheck }, '97.6%'],
          ['ISO 14001 (Environment)', { text: 'Compliant', status: 'green', icon: CircleCheck }, '95.9%'],
          ['ISO 45001 (HSE)', { text: 'Compliant', status: 'green', icon: CircleCheck }, '98.3%'],
          ['Fire Safety Authority', { text: 'Compliant', status: 'green', icon: CircleCheck }, '97.8%'],
          ['Local Authority / Municipal Corporation', { text: 'Compliant', status: 'green', icon: CircleCheck }, '96.5%'],
        ],
      }],
    },
    {
      title: 'Compliance Schedule', icon: CalendarDays, span: 4,
      widgets: [{
        kind: 'donut', center: '126', centerLabel: 'Due Items',
        slices: [
          { name: 'Next 7 Days', value: 28, tone: 'green', pct: '(22.2%)' },
          { name: '8 – 30 Days', value: 66, tone: 'blue', pct: '(52.4%)' },
          { name: '31 – 60 Days', value: 20, tone: 'amber', pct: '(15.9%)' },
          { name: '> 60 Days', value: 12, tone: 'red', pct: '(9.5%)' },
        ],
      }],
    },
    {
      title: 'Certifications & Permits', icon: Award, span: 4,
      widgets: [{ kind: 'tiles', cols: 4, items: [
        { icon: FileClock, label: 'Total Certifications', value: '38', tone: 'purple' },
        { icon: CircleCheck, label: 'Valid', value: '36', tone: 'green' },
        { icon: Clock, label: 'Expiring (≤ 30 Days)', value: '1', tone: 'amber' },
        { icon: TriangleAlert, label: 'Expired', value: '1', tone: 'red' },
      ] }],
    },
    {
      title: 'Non-compliance & Actions', icon: Target, span: 6,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Ref. No.' }, { label: 'Asset / Location' }, { label: 'Requirement' }, { label: 'Severity', align: 'center' }, { label: 'Status', align: 'center' }],
        rows: [
          ['NC-02658', ofType('Transformer'), 'Statutory Electrical Safety Test', { text: 'Major', pill: 'red' }, { text: 'Open', pill: 'red' }],
          ['NC-02659', ofType('Fire Pump'), 'Civil Defence Compliance', { text: 'Major', pill: 'red' }, { text: 'In Progress', pill: 'blue' }],
          ['NC-02660', ofType('UPS'), 'Periodic Safety Test', { text: 'Minor', pill: 'amber' }, { text: 'Open', pill: 'red' }],
          ['NC-02661', ofType('Chiller'), 'Refrigerant / Environmental Check', { text: 'Minor', pill: 'amber' }, { text: 'In Progress', pill: 'blue' }],
          ['NC-02662', ofType('AHU'), 'Filter & Air Quality Compliance', { text: 'Minor', pill: 'amber' }, { text: 'Pending', pill: 'grey' }],
        ],
      }],
    },
    {
      title: 'Key Insights & Alerts', icon: Bell, span: 6, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: '52', text: 'major non-compliance items require immediate attention' },
        { icon: CircleAlert, tone: 'amber', strong: '126', text: 'compliance activities due in the next 60 days' },
        { icon: Info, tone: 'blue', strong: '1', text: 'certification expiring within 30 days' },
        { icon: CalendarDays, tone: 'purple', strong: '44', text: 'overdue compliance items (↓ 12.0% vs. previous period)' },
        { icon: Leaf, tone: 'green', text: 'Environmental compliance at 95.8% (↑ 2.1% improvement)' },
      ] }],
    },
  ],
};
