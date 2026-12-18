export type ExportFormat = 'pdf' | 'xlsx' | 'csv' | 'docx' | 'pptx';
export type HttpMethod = 'GET' | 'POST' | 'PUT' | 'DELETE';

export interface FormatOption { key: ExportFormat; label: string; ext: string; }
export interface Endpoint { path: string; method: HttpMethod; description: string; key: boolean; }
export interface ApiKey { id: string; name: string; prefix: string; scope: string; created: string; lastUsed: string; expires: string; active: boolean; }
export interface ApiLog { time: string; method: HttpMethod; endpoint: string; status: number; latency: number; client: string; }
export interface ExportRecord { id: string; report: string; format: string; range: string; by: string; at: string; size: string; }
export interface DataFeed { name: string; format: 'JSON' | 'CSV' | 'Parquet'; destination: string; frequency: string; active: boolean; }
export interface ScheduledExport { report: string; format: string; frequency: string; nextRun: string; active: boolean; }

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

export const DATE_RANGES = ['01 Nov 2026 – 20 Nov 2026', '01 Nov 2026 – 30 Nov 2026', '01 Oct 2026 – 31 Oct 2026', '01 Sep 2026 – 30 Nov 2026', '01 Jan 2026 – 30 Nov 2026'];

export const FORMATS: FormatOption[] = [
  { key: 'pdf', label: 'PDF', ext: '' },
  { key: 'xlsx', label: 'Excel', ext: '(.xlsx)' },
  { key: 'csv', label: 'CSV', ext: '(.csv)' },
  { key: 'docx', label: 'Word', ext: '(.docx)' },
  { key: 'pptx', label: 'PowerPoint', ext: '(.pptx)' }
];

/** Rows written to the exported file (summary level; "Export All Data" adds asset level rows) */
export const EXPORT_ROWS: [string, number, number, number][] = [
  ['Main Plant', 12000, 92, 1104],
  ['Warehouse', 8650, 78, 1903],
  ['Site A', 5420, 65, 1897],
  ['Site B', 4980, 60, 1992]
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

export const API_KEYS: ApiKey[] = [
  { id: 'KEY-001', name: 'Power BI Connector', prefix: 'piq_live_8f3a', scope: 'Reports: Read', created: '12 Mar 2026', lastUsed: '27 Nov 2026, 16:21', expires: '12 Mar 2027', active: true },
  { id: 'KEY-002', name: 'SAP Data Lake', prefix: 'piq_live_21cd', scope: 'Reports: Read / Export', created: '04 Apr 2026', lastUsed: '27 Nov 2026, 02:00', expires: '04 Apr 2027', active: true },
  { id: 'KEY-003', name: 'Tableau Server', prefix: 'piq_live_9b10', scope: 'Dashboards: Read', created: '19 May 2026', lastUsed: '26 Nov 2026, 22:45', expires: '19 May 2027', active: true },
  { id: 'KEY-004', name: 'Mobile App', prefix: 'piq_live_44ef', scope: 'Reports: Read', created: '02 Jun 2026', lastUsed: '27 Nov 2026, 16:30', expires: '02 Jun 2027', active: true },
  { id: 'KEY-005', name: 'Client Portal', prefix: 'piq_live_c7a2', scope: 'Dashboards: Read', created: '15 Jul 2026', lastUsed: '27 Nov 2026, 15:58', expires: '15 Jul 2027', active: true },
  { id: 'KEY-006', name: 'HSE Analytics', prefix: 'piq_live_5d61', scope: 'Reports: Read / Export', created: '30 Aug 2026', lastUsed: '27 Nov 2026, 12:10', expires: '30 Aug 2027', active: true },
  { id: 'KEY-007', name: 'Legacy BI (retired)', prefix: 'piq_live_0a9c', scope: 'Reports: Read', created: '10 Jan 2025', lastUsed: '02 Sep 2026, 09:12', expires: '10 Jan 2026', active: false }
];

export const SCOPES = ['Reports: Read', 'Reports: Read / Export', 'Dashboards: Read', 'Full Access'];
export const EXPIRIES = ['30 days', '90 days', '1 year', 'Never'];

export const API_LOGS: ApiLog[] = [
  { time: '27 Nov 2026, 16:30:12', method: 'GET', endpoint: '/api/v1/dashboards/DSH-001', status: 200, latency: 184, client: 'Mobile App' },
  { time: '27 Nov 2026, 16:21:47', method: 'GET', endpoint: '/api/v1/reports', status: 200, latency: 142, client: 'Power BI Connector' },
  { time: '27 Nov 2026, 16:20:03', method: 'POST', endpoint: '/api/v1/reports/export', status: 202, latency: 412, client: 'Power BI Connector' },
  { time: '27 Nov 2026, 15:58:31', method: 'GET', endpoint: '/api/v1/dashboards', status: 200, latency: 205, client: 'Client Portal' },
  { time: '27 Nov 2026, 15:12:09', method: 'GET', endpoint: '/api/v1/reports/RPT-0042', status: 404, latency: 96, client: 'Client Portal' },
  { time: '27 Nov 2026, 12:10:55', method: 'POST', endpoint: '/api/v1/reports/export', status: 202, latency: 388, client: 'HSE Analytics' },
  { time: '27 Nov 2026, 09:02:18', method: 'GET', endpoint: '/api/v1/reports', status: 429, latency: 31, client: 'Tableau Server' },
  { time: '27 Nov 2026, 02:00:00', method: 'POST', endpoint: '/api/v1/reports/export', status: 202, latency: 455, client: 'SAP Data Lake' }
];

export const EXPORT_HISTORY: ExportRecord[] = [
  { id: 'EXP-0842', report: 'Work Order Summary', format: 'Excel', range: '01 Nov 2026 – 20 Nov 2026', by: 'Meera Iyer', at: '27 Nov 2026, 15:40', size: '1.2 MB' },
  { id: 'EXP-0841', report: 'Asset Utilization Report', format: 'PDF', range: '01 Nov 2026 – 20 Nov 2026', by: 'Demo Admin', at: '27 Nov 2026, 11:05', size: '840 KB' },
  { id: 'EXP-0840', report: 'Inspection Status', format: 'CSV', range: '01 Oct 2026 – 31 Oct 2026', by: 'Isha Verma', at: '26 Nov 2026, 17:22', size: '96 KB' }
];

export const DATA_FEEDS: DataFeed[] = [
  { name: 'Asset Utilization (hourly)', format: 'JSON', destination: 'Azure Data Lake', frequency: 'Hourly', active: true },
  { name: 'Work Orders – Delta', format: 'CSV', destination: 'SAP S/4HANA (SFTP)', frequency: 'Daily 02:00', active: true },
  { name: 'Attendance Feed', format: 'JSON', destination: 'Webhook – HR System', frequency: 'Real-time', active: true },
  { name: 'Inspection Results', format: 'Parquet', destination: 'Snowflake', frequency: 'Daily 03:00', active: false }
];

export const SCHEDULED_EXPORTS: ScheduledExport[] = [
  { report: 'Asset Utilization Report', format: 'PDF', frequency: 'Weekly (Mon 07:00)', nextRun: '07 Dec 2026, 07:00', active: true },
  { report: 'Maintenance Compliance', format: 'Excel', frequency: 'Monthly (1st 06:00)', nextRun: '01 Jan 2027, 06:00', active: true },
  { report: 'People Attendance Summary', format: 'CSV', frequency: 'Daily 18:00', nextRun: '01 Dec 2026, 18:00', active: true },
  { report: 'Inventory Stock Status', format: 'Excel', frequency: 'Weekly (Fri 16:00)', nextRun: '04 Dec 2026, 16:00', active: false }
];
