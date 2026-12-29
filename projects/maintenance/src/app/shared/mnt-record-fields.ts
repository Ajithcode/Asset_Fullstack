import { RecordField } from './mnt-record-table';

/** Fields of a /api/cost-tracking record (one cost line per asset) */
export const COST_RECORD_FIELDS: RecordField[] = [
  { key: 'laborCost', label: 'Labor Cost', kind: 'number', money: true },
  { key: 'sparePartsCost', label: 'Spare Parts Cost', kind: 'number', money: true },
  {
    key: 'totalMaintenanceCost', label: 'Total Maintenance Cost', kind: 'number', money: true, hint: 'Filled from labor + spare parts; can be overridden.',
    derive: (r) => (Number(r['laborCost']) || 0) + (Number(r['sparePartsCost']) || 0)
  },
  { key: 'budgetAllocation', label: 'Budget Allocation', kind: 'number', money: true },
  { key: 'costPerAsset', label: 'Cost per Asset', kind: 'number', money: true }
];

const pad = (n: number) => String(n).padStart(2, '0');

/** "12h 30m" between two datetime-local values, or '' while either is empty / the end is not after the start */
function downtimeText(r: Record<string, unknown>): string {
  const start = r['downtimeStart'] ? new Date(String(r['downtimeStart'])).getTime() : NaN;
  const end = r['downtimeEnd'] ? new Date(String(r['downtimeEnd'])).getTime() : NaN;
  if (!(end > start)) return String(r['totalDowntime'] ?? '');
  const mins = Math.round((end - start) / 60_000);
  return `${Math.floor(mins / 60)}h ${pad(mins % 60)}m`;
}

/** Fields of a /api/downtime-tracking record. TotalDowntime is free text on the server. */
export const DOWNTIME_RECORD_FIELDS: RecordField[] = [
  { key: 'downtimeStart', label: 'Downtime Start', kind: 'datetime' },
  { key: 'downtimeEnd', label: 'Downtime End', kind: 'datetime', hint: 'Leave empty while the asset is still down.' },
  { key: 'totalDowntime', label: 'Total Downtime', kind: 'text', hint: 'Filled from start and end; can be overridden.', derive: downtimeText },
  { key: 'reasonForDowntime', label: 'Reason', kind: 'text' },
  { key: 'impactLevel', label: 'Impact Level', kind: 'select', options: ['Critical', 'High', 'Medium', 'Low'] }
];

/** Fields of a /api/performance-metrics record (reliability figures per asset) */
export const PERFORMANCE_RECORD_FIELDS: RecordField[] = [
  { key: 'mtbfHrs', label: 'MTBF (hrs)', kind: 'number' },
  { key: 'mttrHrs', label: 'MTTR (hrs)', kind: 'number' },
  { key: 'assetUptimePercent', label: 'Uptime (%)', kind: 'number' },
  { key: 'maintenanceFrequency', label: 'Maintenance Frequency', kind: 'select', options: ['Daily', 'Weekly', 'Monthly', 'Quarterly', 'Half-Yearly', 'Yearly'] }
];
