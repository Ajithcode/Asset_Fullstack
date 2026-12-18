/**
 * Sample queue data for WIP Queue & Aging (until the IoT & Tracking / WIP queue API is wired up).
 * Items already in ../shared/wip-reference.data that are waiting at a station seed the queues; the extra
 * entries below fill out the other stations so queue length, aging and bottlenecks can be shown.
 */
import { WIP_ITEMS, jobRef } from '../shared/wip-reference.data';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

export type QueuePriority = 'High' | 'Medium' | 'Low';

export interface QueueEntry {
  itemId: string;
  productCode: string;
  jobCode: string;
  /** Carrier asset ID ('' when the item is not on a carrier) */
  carrier: string;
  workCenter: string;
  station: string;
  /** Arrival at the station queue, from IoT & Tracking (FD) */
  arrival: string;
  locSource: string;
  priority: QueuePriority;
  /** Position in the station queue (lower = earlier) */
  seq: number;
  expedited: boolean;
  issue: string;
}

export interface QueueSla {
  code: string;
  name: string;
  rule: string;
  limitMin: number;
}

/** Simulated "now" for the sample data (matches the latest IoT read in the reference data). */
export const QUEUE_NOW = rd('2026-11-18T08:41');

/** Queue SLAs, from the shared SLA engine */
export const QUEUE_SLAS: QueueSla[] = [
  { code: 'SLA-Q-START', name: 'Queue start', rule: 'Start within 15 minutes of arrival', limitMin: 15 },
  { code: 'SLA-Q-BUFFER', name: 'Buffer max', rule: 'Buffer max 2 h at any station', limitMin: 120 }
];

/** Max dwell (minutes) allowed in a station queue before the item is flagged */
export const STATION_MAX_DWELL: Record<string, number> = {
  'ST-01 Receiving': 20,
  'ST-02 Kitting': 20,
  'ST-03 Assembly': 30,
  'ST-04 Testing': 30,
  'ST-05 QC': 20,
  'ST-06 Packing': 15,
  'ST-M1 Charging': 60,
  'ST-M2 Mixing': 90,
  'ST-M3 Discharge': 45,
  'ST-Q1 Sampling': 30,
  'ST-Q2 Testing': 45,
  'ST-P1 Pack': 30,
  'ST-P2 Label': 20,
  'ST-P3 Palletise': 30
};

const fromReference: QueueEntry[] = WIP_ITEMS.filter((i) => i.status === 'Queued' || i.status === 'Waiting' || i.status === 'Rework').map((i) => {
  const j = jobRef(i.jobCode);
  return {
    itemId: i.id,
    productCode: i.productCode,
    jobCode: i.jobCode,
    carrier: i.carrier,
    workCenter: j ? j.workCenter : '',
    station: i.station,
    arrival: i.stageEntry,
    locSource: i.locationSource,
    priority: i.priority,
    seq: 0,
    expedited: false,
    issue: ''
  };
});

type Extra = Pick<QueueEntry, 'itemId' | 'productCode' | 'jobCode' | 'carrier' | 'workCenter' | 'station' | 'arrival' | 'locSource' | 'priority'>;

const extra: Extra[] = mockOnly(() => [
  { itemId: 'WIP-B28-0001', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: '', workCenter: 'WC-ASM-01', station: 'ST-01 Receiving', arrival: rd('2026-11-18T08:35'), locSource: 'Barcode', priority: 'Low' },
  { itemId: 'WIP-B28-0002', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: '', workCenter: 'WC-ASM-01', station: 'ST-01 Receiving', arrival: rd('2026-11-18T08:37'), locSource: 'Barcode', priority: 'Low' },
  { itemId: 'WIP-B27-0073', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'AST-0019', workCenter: 'WC-ASM-01', station: 'ST-02 Kitting', arrival: rd('2026-11-18T08:22'), locSource: 'BLE AoA (via carrier)', priority: 'Medium' },
  { itemId: 'WIP-B27-0064', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'AST-0017', workCenter: 'WC-ASM-01', station: 'ST-03 Assembly', arrival: rd('2026-11-18T07:58'), locSource: 'BLE AoA (via carrier)', priority: 'High' },
  { itemId: 'WIP-B27-0063', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'AST-0017', workCenter: 'WC-ASM-01', station: 'ST-03 Assembly', arrival: rd('2026-11-18T08:05'), locSource: 'BLE AoA (via carrier)', priority: 'Medium' },
  { itemId: 'WIP-B27-0052', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'AST-0018', workCenter: 'WC-ASM-01', station: 'ST-04 Testing', arrival: rd('2026-11-18T06:35'), locSource: 'BLE AoA (via carrier)', priority: 'Medium' },
  { itemId: 'WIP-B27-0055', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'AST-0018', workCenter: 'WC-ASM-01', station: 'ST-04 Testing', arrival: rd('2026-11-18T07:20'), locSource: 'BLE AoA (via carrier)', priority: 'High' },
  { itemId: 'WIP-B27-0056', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'AST-0018', workCenter: 'WC-ASM-01', station: 'ST-04 Testing', arrival: rd('2026-11-18T07:41'), locSource: 'BLE AoA (via carrier)', priority: 'Medium' },
  { itemId: 'WIP-B27-0060', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'AST-0018', workCenter: 'WC-ASM-01', station: 'ST-04 Testing', arrival: rd('2026-11-18T08:12'), locSource: 'BLE AoA (via carrier)', priority: 'Low' },
  { itemId: 'WIP-B27-0051', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'TOT-0112', workCenter: 'WC-ASM-01', station: 'ST-05 QC', arrival: rd('2026-11-18T08:28'), locSource: 'RFID', priority: 'Medium' },
  { itemId: 'WIP-B27-0044', productCode: 'PCB-CTRL-220', jobCode: 'JO-000785', carrier: 'PLT-0310', workCenter: 'WC-ASM-01', station: 'ST-06 Packing', arrival: rd('2026-11-18T08:38'), locSource: 'RFID', priority: 'Low' },
  { itemId: 'WIP-B27-L02', productCode: 'CMP-RESIN-40', jobCode: 'JO-000783', carrier: 'PLT-0311', workCenter: 'WC-MIX-01', station: 'ST-M1 Charging', arrival: rd('2026-11-18T06:55'), locSource: 'RFID', priority: 'Medium' },
  { itemId: 'WIP-B27-L00', productCode: 'CMP-RESIN-40', jobCode: 'JO-000783', carrier: 'PLT-0309', workCenter: 'WC-MIX-01', station: 'ST-M3 Discharge', arrival: rd('2026-11-18T08:10'), locSource: 'RFID', priority: 'Medium' },
  { itemId: 'SMP-B27-01', productCode: 'CMP-RESIN-40', jobCode: 'JO-000782', carrier: 'TOT-0120', workCenter: 'WC-QC-01', station: 'ST-Q1 Sampling', arrival: rd('2026-11-18T08:00'), locSource: 'RFID', priority: 'High' },
  { itemId: 'SMP-B27-02', productCode: 'CMP-RESIN-40', jobCode: 'JO-000782', carrier: 'TOT-0120', workCenter: 'WC-QC-01', station: 'ST-Q1 Sampling', arrival: rd('2026-11-18T08:15'), locSource: 'RFID', priority: 'Medium' },
  { itemId: 'SMP-B27-03', productCode: 'CMP-RESIN-40', jobCode: 'JO-000782', carrier: 'TOT-0121', workCenter: 'WC-QC-01', station: 'ST-Q2 Testing', arrival: rd('2026-11-18T08:30'), locSource: 'RFID', priority: 'Medium' },
  { itemId: 'FG-A15-0901', productCode: 'FG-BOX-A15', jobCode: 'JO-000780', carrier: 'PLT-0402', workCenter: 'WC-PKG-01', station: 'ST-P2 Label', arrival: rd('2026-11-18T07:30'), locSource: 'Barcode', priority: 'Low' }
], []);

/** Queue order per station = arrival order to start with (FIFO); the screen can re-sequence it. */
export const QUEUE_ENTRIES: QueueEntry[] = [...fromReference, ...extra.map((e): QueueEntry => ({ ...e, seq: 0, expedited: false, issue: '' }))]
  .sort((a, b) => a.arrival.localeCompare(b.arrival))
  .map((e, i) => ({ ...e, seq: i + 1 }));
