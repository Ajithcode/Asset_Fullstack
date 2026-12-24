import { mockOnly, sampleDMY } from 'shared-ui';
export type ExportFormat = 'pdf' | 'xlsx' | 'csv' | 'docx' | 'pptx';
export type HttpMethod = 'GET' | 'POST' | 'PUT' | 'DELETE';

export interface FormatOption { key: ExportFormat; label: string; ext: string; }
export interface Endpoint { path: string; method: HttpMethod; description: string; key: boolean; }
export interface ApiKey { id: string; name: string; prefix: string; scope: string; created: string; lastUsed: string; expires: string; active: boolean; status?: string; }
export interface ApiLog { time: string; method: HttpMethod; endpoint: string; status: number; latency: number; client: string; }
export interface ExportRecord { id: string; report: string; format: string; range: string; by: string; at: string; size: string; uid?: string; file?: string; }
export interface DataFeed { name: string; format: 'JSON' | 'CSV' | 'Parquet'; destination: string; frequency: string; active: boolean; id?: string; report?: string; last?: string; failed?: boolean; canEdit?: boolean; canDelete?: boolean; }
export interface ScheduledExport { report: string; format: string; frequency: string; nextRun: string; active: boolean; id?: string; }

export const HEADLINE = {
  exportsBase: 842,
  exportsDelta: '+12.4%',
  apiCalls: 126780,
  apiCallsDelta: '+18.7%',
  avgResponse: '220 ms',
  uptime: '99.95%'
};

export const REPORTS = [
  'Asset Utilization Report', 'Asset Register', 'Maintenance Compliance', 'Work Order Summary', 'Inspection Status', 'Inventory Stock Status',
  'People Attendance Summary', 'Access Control Events', 'Visitor Summary'
];

export const DATE_RANGES = [`${sampleDMY(-26)} – ${sampleDMY(-7)}`, `${sampleDMY(-26)} – ${sampleDMY(3)}`, `${sampleDMY(-57)} – ${sampleDMY(-27)}`, `${sampleDMY(-87)} – ${sampleDMY(3)}`, `${sampleDMY(-330)} – ${sampleDMY(3)}`];

export const FORMATS: FormatOption[] = [
  { key: 'pdf', label: 'PDF', ext: '' },
  { key: 'xlsx', label: 'Excel', ext: '(.xlsx)' },
  { key: 'csv', label: 'CSV', ext: '(.csv)' },
  { key: 'docx', label: 'Word', ext: '(.docx)' },
  { key: 'pptx', label: 'PowerPoint', ext: '(.pptx)' }
];

/** Rows written to the exported file (summary level; "Export All Data" adds asset level rows) */
export const EXPORT_ROWS: [string, number, number, number][] = [
  ['Riverside Plant', 12000, 92, 1104],
  ['Central Warehouse', 8650, 78, 1903],
  ['Tech Park Office', 5420, 65, 1897],
  ['Central Warehouse', 4980, 60, 1992]
];

export const ENDPOINTS: Endpoint[] = [
  { path: '/api/v1/reports', method: 'GET', description: 'List available reports', key: true },
  { path: '/api/v1/reports/{id}', method: 'GET', description: 'Get report details', key: true },
  { path: '/api/v1/reports/export', method: 'POST', description: 'Export report (PDF/Excel/CSV)', key: true },
  { path: '/api/v1/dashboards', method: 'GET', description: 'Get dashboard data', key: true },
  { path: '/api/v1/dashboards/{id}', method: 'GET', description: 'Get dashboard by ID', key: true },
  { path: '/api/v1/reports/{id}/run', method: 'POST', description: 'Run a report now', key: false },
  { path: '/api/v1/schedules', method: 'GET', description: 'List report schedules', key: false },
  { path: '/api/v1/schedules/{id}', method: 'PUT', description: 'Update a schedule', key: false },
  { path: '/api/v1/exports/{id}', method: 'GET', description: 'Download an export file', key: false },
  { path: '/api/v1/feeds', method: 'GET', description: 'List data feeds', key: false },
  { path: '/api/v1/keys/{id}', method: 'DELETE', description: 'Revoke an API key', key: false }
];

export const INTEGRATION_DETAILS: [string, string][] = [
  ['API Type', 'REST (JSON)'],
  ['Authentication', 'API Key / OAuth 2.0'],
  ['Protocol', 'HTTPS (TLS 1.2+)'],
  ['Rate Limit', '1,000 calls / hour'],
  ['Data Format', 'JSON'],
  ['Version', 'v1']
];

export const API_BASE = 'https://api.purpleiq.ai';

export const API_KEYS: ApiKey[] = mockOnly<ApiKey[]>(() => [
  { id: 'KEY-001', name: 'Power BI Connector', prefix: 'piq_live_8f3a', scope: 'Reports: Read', created: `${sampleDMY(-260)}`, lastUsed: `${sampleDMY(0)}, 16:21`, expires: `${sampleDMY(105)}`, active: true },
  { id: 'KEY-002', name: 'SAP Data Lake', prefix: 'piq_live_21cd', scope: 'Reports: Read / Export', created: `${sampleDMY(-237)}`, lastUsed: `${sampleDMY(0)}, 02:00`, expires: `${sampleDMY(128)}`, active: true },
  { id: 'KEY-003', name: 'Tableau Server', prefix: 'piq_live_9b10', scope: 'Dashboards: Read', created: `${sampleDMY(-192)}`, lastUsed: `${sampleDMY(-1)}, 22:45`, expires: `${sampleDMY(173)}`, active: true },
  { id: 'KEY-004', name: 'Mobile App', prefix: 'piq_live_44ef', scope: 'Reports: Read', created: `${sampleDMY(-178)}`, lastUsed: `${sampleDMY(0)}, 16:30`, expires: `${sampleDMY(187)}`, active: true },
  { id: 'KEY-005', name: 'Client Portal', prefix: 'piq_live_c7a2', scope: 'Dashboards: Read', created: `${sampleDMY(-135)}`, lastUsed: `${sampleDMY(0)}, 15:58`, expires: `${sampleDMY(230)}`, active: true },
  { id: 'KEY-006', name: 'HSE Analytics', prefix: 'piq_live_5d61', scope: 'Reports: Read / Export', created: `${sampleDMY(-89)}`, lastUsed: `${sampleDMY(0)}, 12:10`, expires: `${sampleDMY(276)}`, active: true },
  { id: 'KEY-007', name: 'Legacy BI (retired)', prefix: 'piq_live_0a9c', scope: 'Reports: Read', created: `${sampleDMY(-686)}`, lastUsed: `${sampleDMY(-86)}, 09:12`, expires: `${sampleDMY(-321)}`, active: false }
], []);

export const SCOPES = ['Reports: Read', 'Reports: Read / Export', 'Dashboards: Read', 'Full Access'];
export const EXPIRIES = ['30 days', '90 days', '1 year', 'Never'];

export const API_LOGS: ApiLog[] = mockOnly<ApiLog[]>(() => [
  { time: `${sampleDMY(0)}, 16:30:12`, method: 'GET', endpoint: '/api/v1/dashboards/DSH-001', status: 200, latency: 184, client: 'Mobile App' },
  { time: `${sampleDMY(0)}, 16:21:47`, method: 'GET', endpoint: '/api/v1/reports', status: 200, latency: 142, client: 'Power BI Connector' },
  { time: `${sampleDMY(0)}, 16:20:03`, method: 'POST', endpoint: '/api/v1/reports/export', status: 202, latency: 412, client: 'Power BI Connector' },
  { time: `${sampleDMY(0)}, 15:58:31`, method: 'GET', endpoint: '/api/v1/dashboards', status: 200, latency: 205, client: 'Client Portal' },
  { time: `${sampleDMY(0)}, 15:12:09`, method: 'GET', endpoint: '/api/v1/reports/RPT-0042', status: 404, latency: 96, client: 'Client Portal' },
  { time: `${sampleDMY(0)}, 12:10:55`, method: 'POST', endpoint: '/api/v1/reports/export', status: 202, latency: 388, client: 'HSE Analytics' },
  { time: `${sampleDMY(0)}, 09:02:18`, method: 'GET', endpoint: '/api/v1/reports', status: 429, latency: 31, client: 'Tableau Server' },
  { time: `${sampleDMY(0)}, 02:00:00`, method: 'POST', endpoint: '/api/v1/reports/export', status: 202, latency: 455, client: 'SAP Data Lake' }
], []);

export const EXPORT_HISTORY: ExportRecord[] = mockOnly<ExportRecord[]>(() => [
  { id: 'EXP-0842', report: 'Work Order Summary', format: 'Excel', range: `${sampleDMY(-26)} – ${sampleDMY(-7)}`, by: 'Meera Iyer', at: `${sampleDMY(0)}, 15:40`, size: '1.2 MB' },
  { id: 'EXP-0841', report: 'Asset Utilization Report', format: 'PDF', range: `${sampleDMY(-26)} – ${sampleDMY(-7)}`, by: 'Demo Admin', at: `${sampleDMY(0)}, 11:05`, size: '840 KB' },
  { id: 'EXP-0840', report: 'Inspection Status', format: 'CSV', range: `${sampleDMY(-57)} – ${sampleDMY(-27)}`, by: 'Isha Verma', at: `${sampleDMY(-1)}, 17:22`, size: '96 KB' }
], []);

export const DATA_FEEDS: DataFeed[] = [
  { name: 'Asset Utilization (hourly)', format: 'JSON', destination: 'Azure Data Lake', frequency: 'Hourly', active: true },
  { name: 'Work Orders – Delta', format: 'CSV', destination: 'SAP S/4HANA (SFTP)', frequency: 'Daily 02:00', active: true },
  { name: 'Attendance Feed', format: 'JSON', destination: 'Webhook – HR System', frequency: 'Real-time', active: true },
  { name: 'Inspection Results', format: 'Parquet', destination: 'Snowflake', frequency: 'Daily 03:00', active: false }
];

export const SCHEDULED_EXPORTS: ScheduledExport[] = mockOnly<ScheduledExport[]>(() => [
  { report: 'Asset Utilization Report', format: 'PDF', frequency: 'Weekly (Mon 07:00)', nextRun: `${sampleDMY(10)}, 07:00`, active: true },
  { report: 'Maintenance Compliance', format: 'Excel', frequency: 'Monthly (1st 06:00)', nextRun: `${sampleDMY(35)}, 06:00`, active: true },
  { report: 'People Attendance Summary', format: 'CSV', frequency: 'Daily 18:00', nextRun: `${sampleDMY(4)}, 18:00`, active: true },
  { report: 'Inventory Stock Status', format: 'Excel', frequency: 'Weekly (Fri 16:00)', nextRun: `${sampleDMY(7)}, 16:00`, active: false }
], []);
