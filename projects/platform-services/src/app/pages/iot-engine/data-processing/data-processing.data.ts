export type StageKey = 'ingest' | 'normalize' | 'enrich' | 'process' | 'distribute';
export type RuleAction = 'Create Alert' | 'Notify Team' | 'Raise Incident' | 'Create Work Order';
export type OutputIcon = 'storage' | 'modules' | 'api' | 'external';

export interface Stage { key: StageKey; title: string; detail: string; throughput: string; latency: string; description: string; }
export interface ProcessingRule { name: string; condition: string; action: RuleAction; enabled: boolean; hits24h: number; id?: string; canChange?: boolean; to?: string; }
export interface Transformation { name: string; detail: string; enabled: boolean; key?: string; required?: boolean; }
export interface Output { icon: OutputIcon; name: string; detail: string; active: boolean; subscribers: number; key?: string; available?: boolean; }
export interface StorageTier { tier: string; store: string; retention: string; size: string; records: string; key?: string; choices?: string[]; }

export const HEADLINE = {
  ingestion: 32450,
  ingestionDelta: '+18%',
  processing: 32180,
  processingDelta: '+17%',
  latency: '280 ms',
  latencyDelta: '-32%',
  processed: '2.84 B',
  processedUnit: 'records'
};

export const STAGES: Stage[] = [
  { key: 'ingest', title: 'Ingest', detail: '(MQTT / HTTP / LoRaWAN / BLE)', throughput: '32,450 msgs/sec', latency: '18 ms', description: 'Receives raw device messages from every connector and buffers them in the ingestion queue.' },
  { key: 'normalize', title: 'Normalize', detail: '(Parse, Validate, Transform)', throughput: '32,410 msgs/sec', latency: '42 ms', description: 'Parses payloads, validates schemas and converts units and formats to the platform standard.' },
  { key: 'enrich', title: 'Enrich', detail: '(Location, Asset, People, Context)', throughput: '32,380 msgs/sec', latency: '64 ms', description: 'Adds asset, location, people and organisational context from master data.' },
  { key: 'process', title: 'Process', detail: '(Rules, Calculate, Correlate)', throughput: '32,180 msgs/sec', latency: '118 ms', description: 'Evaluates processing rules, calculates KPIs and correlates related events.' },
  { key: 'distribute', title: 'Distribute', detail: '(Store, Visualize, Alert, API)', throughput: '32,180 msgs/sec', latency: '38 ms', description: 'Writes to storage and pushes results to modules, dashboards, alerts and APIs.' }
];

export const RULES: ProcessingRule[] = [
  { name: 'High Temperature Alert', condition: 'Temp > 40°C', action: 'Create Alert', enabled: true, hits24h: 37 },
  { name: 'Asset Inactivity', condition: 'No movement > 24h', action: 'Notify Team', enabled: true, hits24h: 12 },
  { name: 'Geofence Breach', condition: 'Outside Defined Zone', action: 'Raise Incident', enabled: true, hits24h: 5 },
  { name: 'Low Battery', condition: 'Battery < 20%', action: 'Create Work Order', enabled: true, hits24h: 21 }
];

export const RULE_ACTIONS: RuleAction[] = ['Create Alert', 'Notify Team', 'Raise Incident', 'Create Work Order'];

export const TRANSFORMATIONS: Transformation[] = [
  { name: 'Parsing & Validation', detail: '', enabled: true },
  { name: 'Data Normalization', detail: '(Units, Format)', enabled: true },
  { name: 'Enrichment', detail: '(Asset, Location, Organization)', enabled: true },
  { name: 'Aggregation', detail: '(Time-based, Summary)', enabled: true },
  { name: 'Data Quality Checks', detail: '(Duplicate, Missing, Bounds)', enabled: true }
];

export const OUTPUTS: Output[] = [
  { icon: 'storage', name: 'Time-series Storage', detail: '(Real-time + Historical)', active: true, subscribers: 3 },
  { icon: 'modules', name: 'Platform Modules', detail: '(Asset360 / People360 / Environment360)', active: true, subscribers: 3 },
  { icon: 'api', name: 'API / Data Feeds', detail: '(REST, Webhook, Streaming)', active: true, subscribers: 9 },
  { icon: 'external', name: 'External Systems', detail: '(BMS, ERP, VMS, Analytics)', active: true, subscribers: 4 }
];

/** Live throughput (msgs/sec) between 10:00 and 15:00 */
export const LIVE_LABELS = ['10:00', '10:30', '11:00', '11:30', '12:00', '12:30', '13:00', '13:30', '14:00', '14:30', '15:00'];
export const LIVE_VALUES = [19800, 21400, 22600, 25000, 26400, 24500, 25600, 27600, 28400, 29600, 32450];
export const PROCESSED_VALUES = [19650, 21300, 22450, 24800, 26200, 24400, 25450, 27400, 28250, 29400, 32180];

export const STORAGE: StorageTier[] = [
  { tier: 'Hot', store: 'Time-series DB (in-memory)', retention: '7 days', size: '1.8 TB', records: '196 M' },
  { tier: 'Warm', store: 'Time-series DB (SSD)', retention: '90 days', size: '14.2 TB', records: '2.4 B' },
  { tier: 'Cold', store: 'Object Storage (Parquet)', retention: '7 years', size: '86.5 TB', records: '38.7 B' }
];
export const RETENTIONS = ['24 hours', '7 days', '30 days', '90 days', '1 year', '7 years'];

export const WINDOWS = [
  { metric: 'Avg. Temperature (°C)', window: '5 min tumbling', value: '23.4', devices: 6240 },
  { metric: 'Max Vibration (mm/s)', window: '1 min sliding', value: '7.8', devices: 140 },
  { metric: 'Occupancy (people)', window: '15 min tumbling', value: '1,284', devices: 18 },
  { metric: 'Energy (kWh)', window: '1 hour tumbling', value: '4,920', devices: 180 }
];
