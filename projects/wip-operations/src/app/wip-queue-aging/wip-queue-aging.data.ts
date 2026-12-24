/**
 * Types for WIP Queue & Aging. The queues come from GET /api/live-wip/queue-board (see wip-queue-aging-api.service.ts).
 */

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

/** Default queue SLAs (the same defaults the WIP service uses); replaced by the SLAs returned with the queue board */
export const QUEUE_SLAS: QueueSla[] = [
  { code: 'SLA-Q-START', name: 'Queue start', rule: 'Start within 15 minutes of arrival', limitMin: 15 },
  { code: 'SLA-Q-BUFFER', name: 'Buffer max', rule: 'Buffer max 2 h at any station', limitMin: 120 }
];
