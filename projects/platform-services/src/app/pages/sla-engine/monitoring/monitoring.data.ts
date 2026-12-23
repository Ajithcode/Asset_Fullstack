import { SAMPLE_ASSETS, sampleDMY } from 'shared-ui';
import { OWNERS, RecordType, SERVICE_OF, SlaPriority, pick, seededRandom } from '../common/sla-common.data';

export type LiveStatus = 'Within SLA' | 'At Risk' | 'Breached';

export interface LiveRecord {
  id: string;
  ref: string;
  title: string;
  type: RecordType;
  service: string;
  priority: SlaPriority;
  /** Minutes left on the resolution target (overdue records keep the minutes since breach). From the server: of the next target, negative once overdue, null when none runs */
  minutesLeft: number | null;
  status: LiveStatus;
  owner: string;
  /** User key of the owner ('' when nobody) */
  ownerKey: string;
  asset: string;
  opened: string;
  escalated: boolean;
  paused?: boolean;
}

/** Headline figures that are not derivable from the live list */
export const COMPLIANCE = { value: '96.4%', delta: '+2.8%' };
export const AVG_RESOLUTION = { value: '3.6 hrs', delta: '-24%' };
export const SLA_TARGET = '≥ 95%';

/** Compliance per business service (design figures) */
export const SERVICE_COMPLIANCE: Record<string, number> = {
  'Incident Management': 97.1,
  'Service Request': 96.0,
  Maintenance: 95.6,
  'Defect Management': 96.9
};

/** SLA Aging (Open) */
export const AGING = [
  { label: '> 4 hrs', value: 12, color: '#ef4444' },
  { label: '2 – 4 hrs', value: 18, color: '#f5c542' },
  { label: '1 – 2 hrs', value: 32, color: '#b89cf2' },
  { label: '≤ 1 hr', value: 59, color: '#d9ccfa' }
];

type SeedRecord = Omit<LiveRecord, 'id' | 'ownerKey'>;

const DESIGN_ROWS: SeedRecord[] = [
  { ref: 'INC-100478', title: 'UPS switched to bypass unexpectedly', type: 'Incident', service: 'Incident Management', priority: 'High', minutesLeft: 12, status: 'At Risk', owner: 'Demo Admin', asset: 'AST-0011 UPS 100 kVA', opened: `${sampleDMY(0)} 07:40`, escalated: false },
  { ref: 'DEF-100331', title: 'Temperature sensor reading out of range', type: 'Defect', service: 'Defect Management', priority: 'Medium', minutesLeft: 200, status: 'Within SLA', owner: 'Isha Verma', asset: 'PMP-0087 Chilled Water Pump', opened: `${sampleDMY(0)} 06:55`, escalated: false },
  { ref: 'SR-100290', title: 'Access request for plant room', type: 'Service Request', service: 'Service Request', priority: 'Normal', minutesLeft: 370, status: 'Within SLA', owner: 'Neha Kulkarni', asset: 'AST-0028 CCTV Camera - Dome', opened: `${sampleDMY(0)} 09:48`, escalated: false },
  { ref: 'MAINT-100276', title: 'Air filter replacement (Preventive)', type: 'Maintenance', service: 'Maintenance', priority: 'Low', minutesLeft: 1560, status: 'Within SLA', owner: 'Rohan Desai', asset: 'AHU-0021 Air Handling Unit', opened: `${sampleDMY(-1)} 14:10`, escalated: false },
  { ref: 'INC-100265', title: 'Dome camera image blurred', type: 'Incident', service: 'Incident Management', priority: 'High', minutesLeft: 5, status: 'Breached', owner: 'Kabir Shah', asset: 'AST-0059 CCTV Camera - Dome', opened: `${sampleDMY(0)} 05:20`, escalated: true }
];

/** Totals per record type for the period: [total, breached, at risk] (design: 520/15, 312/12, 268/12, 210/7) */
const MIX: [RecordType, number, number, number][] = [
  ['Incident', 520, 15, 8],
  ['Service Request', 312, 12, 5],
  ['Maintenance', 268, 12, 5],
  ['Defect', 210, 7, 3]
];

const TITLES: Record<RecordType, string[]> = {
  Incident: ['Water leak in plant room', 'Lift stuck between floors', 'Power trip on transformer AST-0008', 'Fire alarm panel fault', 'CCTV camera offline', 'Chiller high pressure alarm', 'Door access controller down'],
  'Service Request': ['Desk relocation request', 'Meeting room AV support', 'New access card request', 'Office temperature too warm', 'Pest control request', 'Key cabinet access'],
  Maintenance: ['Quarterly AHU service', 'Generator load test', 'Fire pump weekly run', 'Lift monthly inspection', 'Cooling tower cleaning', 'UPS battery check'],
  Defect: ['Cracked floor tile in lobby', 'Loose handrail on stairs', 'Paint peeling in corridor', 'Door closer misaligned', 'Ceiling tile stained', 'Valve seepage at riser']
};
const PREFIX: Record<RecordType, string> = { Incident: 'INC', 'Service Request': 'SR', Maintenance: 'MAINT', Defect: 'DEF' };
const ASSETS = SAMPLE_ASSETS.filter((_, i) => i % 6 === 0).map((a) => a.tag);
const PRIORITY_POOL: SlaPriority[] = ['High', 'Medium', 'Medium', 'Normal', 'Normal', 'Normal', 'Low', 'Low'];

/** 1,310 SLA records: the five design rows first, then generated rows matching the design totals */
export function buildLiveRecords(): LiveRecord[] {
  const rand = seededRandom(1310);
  const rows = [...DESIGN_ROWS];
  let seq = 100264;
  for (const [type, total, breached, atRisk] of MIX) {
    const already = DESIGN_ROWS.filter((r) => r.type === type);
    const need = {
      Breached: breached - already.filter((r) => r.status === 'Breached').length,
      'At Risk': atRisk - already.filter((r) => r.status === 'At Risk').length
    };
    const count = total - already.length;
    for (let i = 0; i < count; i++) {
      // Spread breached / at-risk records through the list rather than bunching them
      const status: LiveStatus = i % 17 === 3 && need.Breached > 0 ? 'Breached' : i % 19 === 7 && need['At Risk'] > 0 ? 'At Risk' : 'Within SLA';
      if (status !== 'Within SLA') need[status]--;
      const minutesLeft = status === 'Breached' ? Math.round(5 + rand() * 300) : status === 'At Risk' ? Math.round(5 + rand() * 40) : Math.round(45 + rand() * 4000);
      const day = Math.floor(rand() * 6);
      rows.push({
        ref: `${PREFIX[type]}-${seq--}`,
        title: pick(rand, TITLES[type]),
        type,
        service: SERVICE_OF[type],
        priority: pick(rand, PRIORITY_POOL),
        minutesLeft,
        status,
        owner: pick(rand, OWNERS),
        asset: pick(rand, ASSETS),
        opened: `${sampleDMY(-day)} ${String(6 + Math.floor(rand() * 12)).padStart(2, '0')}:${String(Math.floor(rand() * 60)).padStart(2, '0')}`,
        escalated: status === 'Breached'
      });
    }
    // Any remainder (short lists) is filled from the end so the totals always match
    for (const s of ['Breached', 'At Risk'] as const) {
      for (let k = rows.length - 1; need[s] > 0 && k >= 0; k--) {
        const r = rows[k]!;
        if (r.type === type && r.status === 'Within SLA' && !DESIGN_ROWS.includes(r)) {
          rows[k] = { ...r, status: s, minutesLeft: s === 'At Risk' ? 25 : 90, escalated: s === 'Breached' };
          need[s]--;
        }
      }
    }
  }
  return rows.map((r) => ({ ...r, id: r.ref, ownerKey: r.owner }));
}
