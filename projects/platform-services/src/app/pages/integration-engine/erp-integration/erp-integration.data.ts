import { mockOnly, sampleDMY } from 'shared-ui';
/** Seed data for Integration Engine – ERP Integration (design: "Asset360 ERP Integration Dashboard"). */

export type ErpVendor = 'SAP' | 'Oracle' | 'Dynamics';
export type Direction = 'Outbound' | 'Inbound' | 'Bi-directional';
export type JobType = 'Scheduled' | 'Event-based' | 'Manual' | 'Retry';

export interface ErpConnection {
  id: string;
  vendor: ErpVendor;
  name: string;
  connectionType: string;
  endpoint: string;
  connected: boolean;
  lastSync: string;
  /** The server's row (api mode) */
  row?: ApiErpRow;
}

export interface ApiErpRow {
  id: string; code: string; vendor: string; systemName: string; connectionType: string; endpointUrl: string | null; status: string; lastSyncAt: string | null; lastTestedAt: string | null;
  lastTestMessage: string | null; flows: number;
}
export interface ApiFlowRow {
  id: string; code: string; flowName: string; direction: Direction; dataObject: string; erpName: string; erpVendor: string; status: string; ready: boolean; missing: string[]; schedule: string;
}

export interface ErpFlow {
  id: string;
  name: string;
  direction: Direction;
  dataObject: string;
  vendor: ErpVendor;
  active: boolean;
  row?: ApiFlowRow;
}

export interface ErpMapping {
  field: string;
  erpField: string;
  transformation: string;
}

export interface ErpJob {
  name: string;
  type: JobType;
  start: string;
  seconds: number;
  records: number;
  success: boolean;
  /** Success, Partial, Failed or Running (api mode) */
  status?: string;
  message?: string | null;
}

export const VENDORS: { key: ErpVendor; label: string; system: string }[] = [
  { key: 'SAP', label: 'SAP', system: 'SAP S/4HANA' },
  { key: 'Oracle', label: 'Oracle', system: 'Oracle ERP Cloud' },
  { key: 'Dynamics', label: 'Microsoft Dynamics 365', system: 'Microsoft Dynamics 365' }
];
export const CONNECTION_TYPES = ['REST API (OData)', 'REST API', 'Web Service (SOAP)', 'SFTP (Flat File)', 'Database (JDBC)'];
export const DIRECTIONS: Direction[] = ['Outbound', 'Inbound', 'Bi-directional'];
export const DATA_OBJECTS = ['Asset Master', 'Work Order', 'Inventory', 'Cost Center', 'Employee Master', 'Purchase Order', 'Vendor Master', 'GL Account'];
export const TRANSFORMATIONS = ['Direct', 'Value Map', 'Code Map', 'Formula', 'Lookup'];

export const CONNECTIONS: ErpConnection[] = mockOnly<ErpConnection[]>(() => [
  { id: 'ERP-01', vendor: 'SAP', name: 'SAP S/4HANA', connectionType: 'REST API (OData)', endpoint: 'https://s4.corp.example/sap/opu/odata', connected: true, lastSync: `${sampleDMY(-7)}, 14:30` },
  { id: 'ERP-02', vendor: 'Oracle', name: 'Oracle ERP Cloud', connectionType: 'REST API', endpoint: 'https://erp.oraclecloud.example/fscmRestApi', connected: true, lastSync: `${sampleDMY(-7)}, 13:15` },
  { id: 'ERP-03', vendor: 'Dynamics', name: 'Microsoft Dynamics 365', connectionType: 'Web Service (SOAP)', endpoint: 'https://corp.operations.dynamics.example/soap', connected: true, lastSync: `${sampleDMY(-7)}, 12:50` }
], []);

export const ERP_FLOWS: ErpFlow[] = [
  { id: 'EF-01', name: 'Sync Assets (Master)', direction: 'Outbound', dataObject: 'Asset Master', vendor: 'SAP', active: true },
  { id: 'EF-02', name: 'Sync Work Orders', direction: 'Bi-directional', dataObject: 'Work Order', vendor: 'Oracle', active: true },
  { id: 'EF-03', name: 'Sync Inventory', direction: 'Bi-directional', dataObject: 'Inventory', vendor: 'SAP', active: true },
  { id: 'EF-04', name: 'Sync Cost Centers', direction: 'Inbound', dataObject: 'Cost Center', vendor: 'Dynamics', active: true },
  { id: 'EF-05', name: 'Sync Employees', direction: 'Inbound', dataObject: 'Employee Master', vendor: 'SAP', active: true }
];

export const ERP_MAPPINGS: ErpMapping[] = [
  { field: 'Asset Code', erpField: 'EQUIPMENT_ID', transformation: 'Direct' },
  { field: 'Asset Name', erpField: 'EQUIPMENT_DESC', transformation: 'Direct' },
  { field: 'Category', erpField: 'EQUIP_CATEGORY', transformation: 'Value Map' },
  { field: 'Location (Site)', erpField: 'PLANT', transformation: 'Code Map' },
  { field: 'Cost Center', erpField: 'COST_CENTER', transformation: 'Direct' }
];

export const ERP_JOBS: ErpJob[] = mockOnly<ErpJob[]>(() => [
  { name: 'Asset Master Sync', type: 'Scheduled', start: `${sampleDMY(-7)}, 14:00`, seconds: 134, records: 12_560, success: true },
  { name: 'Work Order Sync', type: 'Scheduled', start: `${sampleDMY(-7)}, 12:00`, seconds: 201, records: 4_802, success: true },
  { name: 'Employee Sync', type: 'Scheduled', start: `${sampleDMY(-7)}, 10:00`, seconds: 87, records: 7_968, success: true },
  { name: 'Inventory Sync', type: 'Event-based', start: `${sampleDMY(-7)}, 09:36`, seconds: 72, records: 2_346, success: true }
], []);

/**
 * Headline figures from the design. Active Integrations / Sync Jobs / Records Processed include
 * integrations and jobs beyond the rows listed here, so the listed rows are added on top of a base.
 */
export const HEADLINE = { activeIntegrations: 12, syncJobs24h: 48, recordsProcessed: 256_340, successRate: 99.78, failedRecords: 562 };
export const NEXT_SCHEDULED_SYNC = `${sampleDMY(-7)}, 15:00`;
export const OPEN_ISSUES = 0;
