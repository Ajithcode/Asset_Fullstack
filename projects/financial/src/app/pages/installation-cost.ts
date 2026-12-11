import { ChartColumn, CircleCheck, Clock, Coins, FileText, HardHat, List, MapPin, Snowflake, SquareCheck, TriangleAlert, Users, Wrench, Settings } from 'lucide-angular';
import { FinLedger, sampleDay } from 'shared-ui';
import { FinPageConfig, Row } from '../shared/fin.models';
import { inr, daysInclusive, toNumber } from '../shared/fin-format';
import { CATEGORIES } from './common';

function compute(row: Row): Row {
  return { ...row, period: String(row['startDate'] ?? '').slice(-4) || '-' };
}

/** Splits the cost of an installation (site 10/85, labor 40/85, testing 20/85, misc the rest) */
function breakdown(total: number): [string, number][] {
  const site = Math.round((total * 10) / 85);
  const labor = Math.round((total * 40) / 85);
  const testing = Math.round((total * 20) / 85);
  return [['Site Preparation', site], ['Installation (Labor)', labor], ['Commissioning & Testing', testing], ['Misc. (Consumables, Travel, etc.)', total - site - labor - testing]];
}

export const INSTALLATION_COST = (l: FinLedger): FinPageConfig => {
  const rows = l.installation;
  const total = rows.reduce((t, r) => t + r.cost, 0);
  const ytd = rows.filter((r) => r.startIso >= sampleDay(-730)).reduce((t, r) => t + r.cost, 0);
  const count = (st: string) => rows.filter((r) => r.status === st).length;
  const pct = (n: number) => ` (${rows.length ? ((n / rows.length) * 100).toFixed(1) : '0.0'}%)`;
  return {
  slug: 'installation-cost',
  title: 'Installation Cost',
  subtitle: 'Track and manage installation, commissioning, and setup costs for assets.',
  icon: Wrench,
  addLabel: 'Add Installation',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Installations', value: String(rows.length), icon: HardHat, tone: 'purple' },
    { label: 'Total Installation Cost', value: inr(total), icon: Coins, tone: 'green' },
    { label: 'Last 24 Months', value: inr(ytd), icon: Coins, tone: 'purple' },
    { label: 'Avg. Installation per Asset', value: inr(rows.length ? Math.round(total / rows.length) : 0), icon: ChartColumn, tone: 'purple' },
    { label: 'Completed', value: String(count('Completed')), suffix: pct(count('Completed')), icon: CircleCheck, tone: 'green' },
    { label: 'In Progress', value: String(count('In Progress')), suffix: pct(count('In Progress')), icon: Clock, tone: 'amber' },
    { label: 'Delayed', value: String(count('Delayed')), suffix: pct(count('Delayed')), icon: TriangleAlert, tone: 'red' }
  ],
  tabs: [
    { label: 'Installation Register', icon: List, view: { kind: 'main' } },
    { label: 'Installation Tasks', icon: SquareCheck, view: { kind: 'group', by: 'installationType' } },
    { label: 'Site Readiness', icon: MapPin, view: { kind: 'group', by: 'site' } },
    { label: 'Commissioning & Handover', icon: Settings, view: { kind: 'group', by: 'status' } },
    { label: 'Cost Analysis', icon: ChartColumn, view: { kind: 'group', by: 'category' } },
    { label: 'Vendors & Teams', icon: Users, view: { kind: 'group', by: 'vendor' } }
  ],
  register: {
    columns: [
      { key: 'installationId', label: 'Installation ID', link: true },
      { key: 'asset', label: 'Asset ID / Name', required: true },
      { key: 'site', label: 'Site / Location', required: true },
      { key: 'installationType', label: 'Installation Type', options: ['Installation', 'Installation & Commissioning', 'Installation & Testing'] },
      { key: 'vendor', label: 'Vendor / Team', required: true },
      { key: 'cost', label: 'Install Cost (INR)', type: 'money', bold: true, required: true },
      { key: 'startDate', label: 'Start Date', type: 'date', required: true },
      { key: 'endDate', label: 'End Date', type: 'date' },
      { key: 'status', label: 'Status', status: true, options: ['Completed', 'In Progress', 'Delayed', 'Scheduled'] },
      { key: 'category', label: 'Asset Category', hidden: true, options: CATEGORIES },
      { key: 'workOrder', label: 'Work Order', hidden: true },
      { key: 'project', label: 'Project', hidden: true },
      { key: 'invoice', label: 'Vendor Invoice', hidden: true },
      { key: 'period', label: 'Period', hidden: true, computed: true }
    ],
    rows: rows.map((r) =>
      compute({
        installationId: r.id, asset: `${r.tag} – ${r.name}`, category: r.category, site: r.site, installationType: r.type, vendor: r.vendor, cost: r.cost,
        startDate: r.start, endDate: r.end, status: r.status, workOrder: r.workOrder, project: '-', invoice: '-'
      })),
    idKey: 'installationId',
    dateKey: 'startDate',
    searchKeys: ['installationId', 'asset', 'site', 'vendor', 'project'],
    searchPlaceholder: 'Search by asset, project, site, vendor...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'status', label: 'Status' }, { key: 'site', label: 'Site' }, { key: 'period', label: 'Period' }],
    editable: true,
    compute,
    defaults: () => ({ installationType: 'Installation', status: 'Scheduled', category: 'HVAC' }),
    card: { title: 'installationId', subtitle: 'asset', figure: 'cost', figureLabel: 'Install Cost' }
  },
  layout: [{
    cols: 'minmax(0, 2.1fr) minmax(0, 1fr)',
    cells: [
      [{ type: 'register' }],
      [
        (r) => {
          if (!r) return null;
          const days = daysInclusive(r['startDate'], r['endDate']);
          return {
            type: 'kv', title: String(r['installationId']), icon: FileText, badge: String(r['status']), image: Snowflake, cols: 1,
            fields: [
              { label: 'Asset', value: r['asset'] }, { label: 'Site / Location', value: r['site'] },
              { label: 'Installation Type', value: r['installationType'] }, { label: 'Vendor', value: r['vendor'] },
              { label: 'Installation Cost', value: inr(r['cost']) },
              { label: 'Duration', value: `${r['startDate']} – ${r['endDate'] || '…'}${days ? ` (${days} Days)` : ''}` }
            ]
          };
        },
        (r) => r && {
          type: 'table', title: 'Cost Breakdown (INR)', icon: Coins,
          columns: [{ label: 'Cost Component' }, { label: 'Amount', type: 'money' }],
          rows: breakdown(toNumber(r['cost'])),
          total: ['Total Installation Cost', toNumber(r['cost'])]
        },
        (r) => r && {
          type: 'kv', title: 'Related Information', icon: FileText, cols: 1,
          fields: [{ label: 'Work Order', value: r['workOrder'] }, { label: 'Project', value: r['project'] }, { label: 'Vendor Invoice', value: r['invoice'] }]
        }
      ]
    ]
  }]
};
};
