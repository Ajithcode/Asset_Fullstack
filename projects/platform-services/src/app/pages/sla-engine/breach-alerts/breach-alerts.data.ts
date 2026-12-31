import { mockOnly, sampleDMY } from 'shared-ui';
import { BUSINESS_SERVICES, OWNERS, SlaPriority, pick, seededRandom } from '../common/sla-common.data';

export type AlertStatus = 'Open' | 'In Progress' | 'At Risk' | 'Acknowledged' | 'Resolved';
export const ALERT_STATUSES: AlertStatus[] = ['Open', 'In Progress', 'At Risk', 'Acknowledged', 'Resolved'];
export const ALERT_PRIORITIES: SlaPriority[] = ['High', 'Medium', 'Low'];

export interface BreachAlert {
  id: string;
  /** Alert ID as shown */
  no: string;
  service: string;
  title: string;
  record: string;
  /** Minutes past the target (negative = minutes left before the breach) */
  overBy: number;
  priority: SlaPriority;
  status: AlertStatus;
  since: string;
  target: string;
  /** Target length in minutes, used to place the alert on the escalation matrix */
  targetMin: number;
  assignedTo: string;
  description: string;
  escalationLevel: number;
  /** Left out of the compliance figures (api mode), with the reason given */
  excluded?: boolean;
  exclusionReason?: string | null;
}

export interface BreachNotice {
  title: string;
  time: string;
}

/** Headline figures that come from the wider SLA history */
export const BREACH_KPIS = { delta: '+18%', atRisk: 21, within: 1243, avgResolution: '7.4 hrs', change: '-24%' };

export const BREACH_TREND = {
  labels: ['21 Nov', '22 Nov', '23 Nov', '24 Nov', '25 Nov', '26 Nov', '27 Nov'],
  breaches: [28, 32, 26, 34, 38, 41, 46],
  rate: [2.1, 2.4, 2.0, 2.6, 2.9, 3.1, 3.5]
};

export const RECENT_NOTICES: BreachNotice[] = mockOnly<BreachNotice[]>(() => [
  { title: 'SLA Breach – INC-100478', time: `${sampleDMY(0)} 11:40` },
  { title: 'SLA Breach – MAINT-100276', time: `${sampleDMY(0)} 10:12` },
  { title: 'SLA At Risk – SR-100290', time: `${sampleDMY(0)} 09:48` }
], []);

export type DetailTab = 'details' | 'timeline' | 'escalation' | 'related';
export const DETAIL_TABS: { key: DetailTab; label: string }[] = [
  { key: 'details', label: 'Details' },
  { key: 'timeline', label: 'Timeline' },
  { key: 'escalation', label: 'Escalation' },
  { key: 'related', label: 'Related Records' }
];

type SeedAlert = Omit<BreachAlert, 'no'>;

const DESIGN_ALERTS: SeedAlert[] = [
  { id: 'BA-100478', service: 'Incident Management', title: 'SLA breached – Incident not resolved', record: 'INC-100478', overBy: 200, priority: 'High', status: 'Open', since: `${sampleDMY(0)} 11:40`, target: 'Resolution within 4 hrs', targetMin: 240, assignedTo: 'Demo Admin', description: 'Compressor stopped unexpectedly. Incident not resolved within the defined SLA.', escalationLevel: 2 },
  { id: 'BA-100476', service: 'Maintenance', title: 'SLA breached – Preventive maintenance overdue', record: 'MAINT-100276', overBy: 135, priority: 'High', status: 'Open', since: `${sampleDMY(0)} 10:12`, target: 'Resolution within 3 days', targetMin: 4320, assignedTo: 'Rohan Desai', description: 'Air filter replacement on AHU-0021 has passed its preventive maintenance window.', escalationLevel: 2 },
  { id: 'BA-100472', service: 'Service Request', title: 'SLA breached – Service request pending', record: 'SR-100281', overBy: 100, priority: 'Medium', status: 'In Progress', since: `${sampleDMY(0)} 09:20`, target: 'Resolution within 1 day', targetMin: 1440, assignedTo: 'Neha Kulkarni', description: 'Meeting room AV support request still pending vendor visit.', escalationLevel: 2 },
  { id: 'BA-100469', service: 'Defect Management', title: 'SLA breached – Defect not closed', record: 'DEF-100318', overBy: 310, priority: 'High', status: 'Open', since: `${sampleDMY(0)} 06:30`, target: 'Resolution within 6 hrs', targetMin: 360, assignedTo: 'Isha Verma', description: 'Loose handrail on stairs not rectified within the defect closure SLA.', escalationLevel: 3 },
  { id: 'BA-100463', service: 'Incident Management', title: 'SLA at risk – Approaching breach threshold', record: 'INC-100265', overBy: -30, priority: 'Medium', status: 'At Risk', since: `${sampleDMY(0)} 12:10`, target: 'Resolution within 8 hrs', targetMin: 480, assignedTo: 'Kabir Shah', description: 'Face terminal camera blurred; technician on site, parts awaited.', escalationLevel: 1 }
];

const TITLES: Record<string, string[]> = {
  'Incident Management': ['SLA breached – Incident not resolved', 'SLA breached – Response overdue'],
  'Service Request': ['SLA breached – Service request pending', 'SLA breached – Request not fulfilled'],
  Maintenance: ['SLA breached – Preventive maintenance overdue', 'SLA breached – Corrective work open'],
  'Defect Management': ['SLA breached – Defect not closed', 'SLA breached – Defect awaiting rectification']
};
const PREFIX: Record<string, string> = { 'Incident Management': 'INC', 'Service Request': 'SR', Maintenance: 'MAINT', 'Defect Management': 'DEF' };
const TARGETS: Record<SlaPriority, [string, number]> = {
  Critical: ['Resolution within 2 hrs', 120],
  High: ['Resolution within 4 hrs', 240],
  Medium: ['Resolution within 8 hrs', 480],
  Normal: ['Resolution within 1 day', 1440],
  Low: ['Resolution within 3 days', 4320]
};

/** 46 alerts: the five design rows, then generated ones so priorities total High 26 / Medium 14 / Low 6 */
export function buildAlerts(): BreachAlert[] {
  const rand = seededRandom(46);
  const pool: SlaPriority[] = [...Array<SlaPriority>(23).fill('High'), ...Array<SlaPriority>(12).fill('Medium'), ...Array<SlaPriority>(6).fill('Low')];
  // Deterministic shuffle
  for (let i = pool.length - 1; i > 0; i--) {
    const j = Math.floor(rand() * (i + 1));
    [pool[i], pool[j]] = [pool[j]!, pool[i]!];
  }
  let id = 100461;
  let rec = 100250;
  const statuses: AlertStatus[] = ['Open', 'Open', 'In Progress', 'Acknowledged', 'Resolved', 'Resolved'];
  const rows: SeedAlert[] = [
    ...DESIGN_ALERTS,
    ...pool.map((priority, i): SeedAlert => {
      const service = pick(rand, BUSINESS_SERVICES);
      const overBy = Math.round(15 + rand() * 480);
      const day = Math.floor(i / 7);
      const [target, targetMin] = TARGETS[priority];
      const record = `${PREFIX[service]}-${rec--}`;
      return {
        id: `BA-${id - i * 3}`,
        service,
        title: pick(rand, TITLES[service] ?? ['SLA breached']),
        record,
        overBy,
        priority,
        status: pick(rand, statuses),
        since: `${sampleDMY(-day)} ${String(7 + Math.floor(rand() * 11)).padStart(2, '0')}:${String(Math.floor(rand() * 60)).padStart(2, '0')}`,
        target,
        targetMin,
        assignedTo: pick(rand, OWNERS),
        description: `${record} exceeded its SLA target.`,
        escalationLevel: overBy > targetMin * 0.25 ? 3 : 2
      };
    })
  ];
  return rows.map((a) => ({ ...a, no: a.id }));
}
