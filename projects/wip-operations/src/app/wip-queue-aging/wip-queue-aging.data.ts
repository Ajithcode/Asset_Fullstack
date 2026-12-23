/**
 * Queue data for WIP Queue & Aging. Items from ../shared/wip-reference.data that are waiting at a station form the queues;
 * empty until the IoT & Tracking / WIP queue API is connected.
 */
import { WIP_ITEMS, jobRef } from '../shared/wip-reference.data';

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

/** Current local time as 'YYYY-MM-DDTHH:MM', the reference point for queue aging. */
export const QUEUE_NOW = ((d: Date, p = (n: number) => String(n).padStart(2, '0')) =>
  `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`)(new Date());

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

/** Queue order per station = arrival order to start with (FIFO); the screen can re-sequence it. */
export const QUEUE_ENTRIES: QueueEntry[] = [...fromReference]
  .sort((a, b) => a.arrival.localeCompare(b.arrival))
  .map((e, i) => ({ ...e, seq: i + 1 }));
