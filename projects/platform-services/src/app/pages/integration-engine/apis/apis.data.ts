import { mockOnly, sampleDMY, sampleDay } from 'shared-ui';
/** Seed data for Integration Engine – APIs (design: "Asset360 Integration Engine API Dashboard"). */

export type HttpMethod = 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
export type ApiStatus = 'Active' | 'Deprecated' | 'Draft' | 'Retired';
export type ApiAuth = 'OAuth2' | 'API Key' | 'Basic' | 'Bearer (JWT)' | 'None';
export type CodeLang = 'cURL' | 'JavaScript' | 'Python' | 'C#';

export interface ApiDef {
  id: string;
  name: string;
  description: string;
  module: string;
  method: HttpMethod;
  endpoint: string;
  status: ApiStatus;
  auth: ApiAuth;
  rateLimit: number;
  version: string;
  lastUpdated: string;
  /** Value substituted for a `{id}` path parameter in code samples */
  sampleId?: string;
  /** Example request body (POST / PUT / PATCH) */
  body?: Record<string, unknown>;
  /** Example response body */
  response?: Record<string, unknown>;
  /** Api mode: how the server words the sign-in, and the media type */
  authText?: string;
  dataFormat?: string;
}

/** A catalogue row, and the whole entry (api mode) */
export interface ApiCatalogueRow { id: string; code: string; name: string; module: string; method: HttpMethod; path: string; status: ApiStatus; auth: ApiAuth; version: string; updatedAt: string | null }
export interface ApiCatalogueEntry extends ApiCatalogueRow {
  description: string | null; authDetail: string | null; rateLimitPerMinute: number | null; dataFormat: string; tags: string[]; sampleRequest: string | null; sampleResponse: string | null;
  sampleValues: Record<string, string> | null; documentationUrl: string | null; replacedBy: string | null;
}

export interface TestCall {
  time: string;
  api: string;
  method: HttpMethod;
  status: number | string;
  ms: number;
  failed?: boolean;
}

export const API_BASE_URL = 'https://api.asset360.com';

/** Module code → long name shown in API Details */
export const MODULES: Record<string, string> = {
  People360: 'People360 – People & Identity',
  Asset360: 'Asset360 – Asset Management',
  'IoT Engine': 'IoT Engine – Devices & Telemetry',
  Maintenance: 'Maintenance – Work Management',
  Inventory: 'Inventory – Stores & Stock',
  Financial: 'Financial – Finance & Accounting'
};
export const MODULE_KEYS = Object.keys(MODULES);
export const METHODS: HttpMethod[] = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE'];
export const STATUSES: ApiStatus[] = ['Active', 'Deprecated', 'Draft'];
export const AUTHS: ApiAuth[] = ['OAuth2', 'API Key', 'Basic'];
export const LANGS: CodeLang[] = ['cURL', 'JavaScript', 'Python', 'C#'];

/** Headline figures from the design. The catalogue holds 126 APIs; only the rows below are loaded, the rest are counted via these totals. */
export const CATALOGUE_TOTALS = { total: 126, active: 118, deprecated: 6 };
export const API_CONSUMERS = 24;
export const TOTAL_CALLS_30D = 18_540_230;
export const CALLS_GROWTH = '+24.8%';
export const AVG_RESPONSE_MS = 245;
export const RESPONSE_DELTA = '-32%';
export const SUCCESS_RATE = '99.72%';

const DESC_AUTH = 'OAuth2 (Client Credentials / Authorization Code)';
export const AUTH_LABEL: Record<ApiAuth, string> = { OAuth2: DESC_AUTH, 'API Key': 'API Key (x-api-key header)', Basic: 'HTTP Basic (service accounts only)', 'Bearer (JWT)': 'Bearer (JWT)', None: 'None' };

export const APIS: ApiDef[] = [
  {
    id: 'API-001', name: 'Get People', description: 'Retrieve a paged list of people and their identity details.', module: 'People360', method: 'GET',
    endpoint: '/api/v1/people', status: 'Active', auth: 'OAuth2', rateLimit: 1000, version: 'v1.0', lastUpdated: `${sampleDMY(-19)}, 10:05`,
    response: { data: [{ id: 'P-20481', name: 'Isha Verma', department: 'Facilities', status: 'Active' }], page: 1, total: 4820 }
  },
  {
    id: 'API-002', name: 'Create Attendance', description: 'Record a check-in / check-out event for a person.', module: 'People360', method: 'POST',
    endpoint: '/api/v1/attendance', status: 'Active', auth: 'OAuth2', rateLimit: 600, version: 'v1.0', lastUpdated: `${sampleDMY(-17)}, 09:12`,
    body: { personId: 'P-20481', type: 'CHECK_IN', timestamp: `${sampleDay(24)}T08:02`, siteId: 'SITE-03-01' },
    response: { id: 'ATT-998120', status: 'Recorded' }
  },
  {
    id: 'API-003', name: 'Get Asset Details', description: 'Retrieve detailed information of a specific asset.', module: 'Asset360', method: 'GET',
    endpoint: '/api/v1/assets/{id}', status: 'Active', auth: 'OAuth2', rateLimit: 1000, version: 'v1.0', lastUpdated: `${sampleDMY(-15)}, 14:20`, sampleId: 'AS-10045',
    response: { id: 'AS-10045', name: 'Chiller Unit 02', category: 'HVAC', site: 'Tech Park Office', status: 'In Service', criticality: 'High' }
  },
  {
    id: 'API-004', name: 'Create Work Order', description: 'Create a corrective or preventive work order against an asset.', module: 'Asset360', method: 'POST',
    endpoint: '/api/v1/workorders', status: 'Active', auth: 'OAuth2', rateLimit: 500, version: 'v1.2', lastUpdated: `${sampleDMY(-13)}, 16:45`,
    body: { assetId: 'AS-10045', type: 'Corrective', priority: 'High', description: 'Compressor noise' },
    response: { id: 'WO-24-01045', status: 'Open' }
  },
  {
    id: 'API-005', name: 'Get Sensor Telemetry', description: 'Read time-series telemetry for an IoT sensor.', module: 'IoT Engine', method: 'GET',
    endpoint: '/api/v1/iot/telemetry', status: 'Active', auth: 'OAuth2', rateLimit: 2000, version: 'v2.0', lastUpdated: `${sampleDMY(-9)}, 11:30`,
    response: { sensorId: 'SN-7781', readings: [{ t: `${sampleDay(24)}T14:00`, temp: 6.4, vibration: 2.1 }] }
  },
  {
    id: 'API-006', name: 'Update Asset', description: 'Update the master data of an existing asset.', module: 'Asset360', method: 'PUT',
    endpoint: '/api/v1/assets/{id}', status: 'Active', auth: 'OAuth2', rateLimit: 500, version: 'v1.0', lastUpdated: `${sampleDMY(-15)}, 14:20`, sampleId: 'AS-10045',
    body: { name: 'Chiller Unit 02', criticality: 'Medium' }, response: { id: 'AS-10045', updated: true }
  },
  {
    id: 'API-007', name: 'List Work Orders', description: 'Search work orders by status, site and date range.', module: 'Maintenance', method: 'GET',
    endpoint: '/api/v1/workorders', status: 'Active', auth: 'OAuth2', rateLimit: 1000, version: 'v1.2', lastUpdated: `${sampleDMY(-13)}, 16:45`,
    response: { data: [{ id: 'WO-24-01045', status: 'Open', priority: 'High' }], total: 1284 }
  },
  {
    id: 'API-008', name: 'Get Stock Levels', description: 'Current on-hand and reserved quantities per store.', module: 'Inventory', method: 'GET',
    endpoint: '/api/v1/inventory/stock', status: 'Active', auth: 'API Key', rateLimit: 800, version: 'v1.1', lastUpdated: `${sampleDMY(-22)}, 13:00`,
    response: { item: 'AST-0013', onHand: 140, reserved: 12, store: 'Main Store' }
  },
  {
    id: 'API-009', name: 'Post Journal Entry', description: 'Post a journal entry to the general ledger.', module: 'Financial', method: 'POST',
    endpoint: '/api/v1/finance/journals', status: 'Active', auth: 'OAuth2', rateLimit: 200, version: 'v1.0', lastUpdated: `${sampleDMY(-25)}, 15:40`,
    body: { date: sampleDay(24), lines: [{ account: '510200', debit: 4800 }, { account: '210100', credit: 4800 }] },
    response: { id: 'JE-2026-08812', status: 'Posted' }
  },
  {
    id: 'API-010', name: 'Get Locations (Legacy)', description: 'Legacy location lookup, replaced by /api/v1/sites.', module: 'Asset360', method: 'GET',
    endpoint: '/api/v0/locations', status: 'Deprecated', auth: 'API Key', rateLimit: 100, version: 'v0.9', lastUpdated: `${sampleDMY(-150)}, 09:00`,
    response: { data: [{ code: 'S03-OFFICE', name: 'Tech Park Office' }] }
  },
  {
    id: 'API-011', name: 'Delete Attachment', description: 'Remove a document attachment from a record.', module: 'Asset360', method: 'DELETE',
    endpoint: '/api/v1/attachments/{id}', status: 'Active', auth: 'OAuth2', rateLimit: 300, version: 'v1.0', lastUpdated: `${sampleDMY(-18)}, 08:25`, sampleId: 'DOC-55120',
    response: { deleted: true }
  },
  {
    id: 'API-012', name: 'Register Device', description: 'Register a new IoT device with the platform.', module: 'IoT Engine', method: 'POST',
    endpoint: '/api/v1/iot/devices', status: 'Active', auth: 'OAuth2', rateLimit: 300, version: 'v2.0', lastUpdated: `${sampleDMY(-9)}, 11:30`,
    body: { serial: 'SN-7790', model: 'VibeSense V3', assetId: 'AS-10045' }, response: { id: 'DEV-00921', status: 'Registered' }
  }
];

export const TEST_CALLS: TestCall[] = mockOnly<TestCall[]>(() => [
  { time: `${sampleDMY(-7)}, 14:31`, api: 'Get Asset Details', method: 'GET', status: 200, ms: 182 },
  { time: `${sampleDMY(-7)}, 13:12`, api: 'Create Work Order', method: 'POST', status: 201, ms: 264 }
], []);

/** API Usage (Last 30 Days) chart */
export const USAGE_LABELS = ['22 Oct', '25 Oct', '28 Oct', '31 Oct', '3 Nov', '6 Nov', '9 Nov', '12 Nov', '15 Nov', '18 Nov', '20 Nov'];
export const USAGE_VALUES = [230_000, 330_000, 300_000, 400_000, 380_000, 480_000, 470_000, 540_000, 600_000, 570_000, 780_000];

export interface ApiResource {
  label: string;
  kind: 'docs' | 'postman' | 'sdk' | 'guide';
  /** Api mode: a link, or a file the server makes */
  url?: string;
}
export const RESOURCES: ApiResource[] = [
  { label: 'API Documentation (OpenAPI / Swagger)', kind: 'docs' },
  { label: 'Postman Collection', kind: 'postman' },
  { label: 'SDKs (Java, .NET, Python, Node.js)', kind: 'sdk' },
  { label: 'Integration Guide & Best Practices', kind: 'guide' }
];
