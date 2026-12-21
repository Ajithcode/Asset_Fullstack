import { mockOnly, sampleDMY } from 'shared-ui';
/** Seed data for the in-page Integration Engine tabs (Connectors, Data Mapping, Integration Flows, Message Broker, Logs, Settings). */

export type ConnectorType = 'REST' | 'SOAP' | 'OData' | 'BACnet' | 'SNMP' | 'SFTP' | 'MQTT' | 'Webhook';
export type ConnectorHealth = 'Healthy' | 'Degraded' | 'Down';

export interface Connector {
  id: string;
  name: string;
  system: string;
  type: ConnectorType;
  version: string;
  health: ConnectorHealth;
  enabled: boolean;
  lastCheck: string;
}

export type Transformation = 'Direct' | 'Value Map' | 'Code Map' | 'Formula' | 'Lookup';

export interface FieldMapping {
  id: string;
  source: string;
  target: string;
  system: string;
  transformation: Transformation;
}

export type FlowTrigger = 'Scheduled' | 'Event-based' | 'Real-time';

export interface IntegrationFlow {
  id: string;
  name: string;
  system: string;
  trigger: FlowTrigger;
  steps: number;
  status: 'Active' | 'Paused';
  lastRun: string;
}

export interface BrokerTopic {
  name: string;
  kind: 'Topic' | 'Queue';
  ratePerMin: number;
  consumers: number;
  lag: number;
  published: number;
}

export type LogLevel = 'INFO' | 'WARN' | 'ERROR';

export interface LogEntry {
  time: string;
  level: LogLevel;
  source: string;
  message: string;
  ms: number;
}

export interface EngineSettings {
  environment: 'Production' | 'Staging' | 'Development';
  timeoutSec: number;
  retries: number;
  backoff: 'Fixed' | 'Linear' | 'Exponential';
  rateLimit: number;
  alertEmail: string;
  auditLogging: boolean;
  payloadLogging: boolean;
  deadLetter: boolean;
}

export const CONNECTOR_TYPES: ConnectorType[] = ['REST', 'SOAP', 'OData', 'BACnet', 'SNMP', 'SFTP', 'MQTT', 'Webhook'];
export const TRANSFORMATIONS: Transformation[] = ['Direct', 'Value Map', 'Code Map', 'Formula', 'Lookup'];
export const FLOW_TRIGGERS: FlowTrigger[] = ['Scheduled', 'Event-based', 'Real-time'];

export const CONNECTORS: Connector[] = [
  { id: 'CON-001', name: 'SAP S/4HANA OData Adapter', system: 'SAP S/4HANA', type: 'OData', version: '3.2.1', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 14:30` },
  { id: 'CON-002', name: 'Oracle ERP Cloud Adapter', system: 'Oracle ERP Cloud', type: 'REST', version: '2.8.0', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 13:15` },
  { id: 'CON-003', name: 'Dynamics 365 SOAP Adapter', system: 'Microsoft Dynamics 365', type: 'SOAP', version: '1.9.4', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 12:50` },
  { id: 'CON-004', name: 'Milestone VMS Connector', system: 'VMS (Video Management)', type: 'REST', version: '4.1.0', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 14:30` },
  { id: 'CON-005', name: 'Lenel OnGuard ACS Connector', system: 'ACS (Access Control)', type: 'SOAP', version: '2.0.3', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 14:25` },
  { id: 'CON-006', name: 'Honeywell BMS BACnet Gateway', system: 'BMS (Building Mgmt.)', type: 'BACnet', version: '5.0.2', health: 'Degraded', enabled: true, lastCheck: `${sampleDMY(-7)}, 13:50` },
  { id: 'CON-007', name: 'Esri ArcGIS REST Connector', system: 'GIS (Mapping & Location)', type: 'REST', version: '1.4.0', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 13:40` },
  { id: 'CON-008', name: 'SNMP Network Poller', system: 'Network (NMS)', type: 'SNMP', version: '2.2.7', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 13:20` },
  { id: 'CON-009', name: 'SuccessFactors HRIS Connector', system: 'HR / Payroll (HRIS)', type: 'OData', version: '1.1.5', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 10:00` },
  { id: 'CON-010', name: 'Payroll SFTP File Drop', system: 'HR / Payroll (HRIS)', type: 'SFTP', version: '1.0.2', health: 'Down', enabled: false, lastCheck: `${sampleDMY(-8)}, 23:00` },
  { id: 'CON-011', name: 'IoT MQTT Bridge', system: 'IoT Engine', type: 'MQTT', version: '3.0.0', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 14:31` },
  { id: 'CON-012', name: 'ServiceNow Webhook', system: 'ITSM / Service Desk', type: 'Webhook', version: '1.3.1', health: 'Healthy', enabled: true, lastCheck: `${sampleDMY(-7)}, 14:02` }
];

export const MAPPINGS: FieldMapping[] = [
  { id: 'MAP-001', source: 'Asset Code', target: 'EQUIPMENT_ID', system: 'SAP S/4HANA', transformation: 'Direct' },
  { id: 'MAP-002', source: 'Asset Name', target: 'EQUIPMENT_DESC', system: 'SAP S/4HANA', transformation: 'Direct' },
  { id: 'MAP-003', source: 'Category', target: 'EQUIP_CATEGORY', system: 'SAP S/4HANA', transformation: 'Value Map' },
  { id: 'MAP-004', source: 'Location (Site)', target: 'PLANT', system: 'SAP S/4HANA', transformation: 'Code Map' },
  { id: 'MAP-005', source: 'Cost Center', target: 'COST_CENTER', system: 'SAP S/4HANA', transformation: 'Direct' },
  { id: 'MAP-006', source: 'Work Order No.', target: 'WO_NUMBER', system: 'Oracle ERP Cloud', transformation: 'Direct' },
  { id: 'MAP-007', source: 'Work Order Status', target: 'WO_STATUS_CODE', system: 'Oracle ERP Cloud', transformation: 'Value Map' },
  { id: 'MAP-008', source: 'Employee ID', target: 'PERNR', system: 'SAP S/4HANA', transformation: 'Direct' },
  { id: 'MAP-009', source: 'Department', target: 'ORG_UNIT', system: 'SAP S/4HANA', transformation: 'Lookup' },
  { id: 'MAP-010', source: 'Cost Center', target: 'CostCentreId', system: 'Microsoft Dynamics 365', transformation: 'Code Map' },
  { id: 'MAP-011', source: 'Camera ID', target: 'deviceId', system: 'VMS (Video Management)', transformation: 'Direct' },
  { id: 'MAP-012', source: 'Event Time', target: 'timestampUtc', system: 'VMS (Video Management)', transformation: 'Formula' }
];

export const FLOWS: IntegrationFlow[] = [
  { id: 'FLW-001', name: 'Sync Assets (Master)', system: 'SAP S/4HANA', trigger: 'Scheduled', steps: 6, status: 'Active', lastRun: `${sampleDMY(-7)}, 14:00` },
  { id: 'FLW-002', name: 'Sync Work Orders', system: 'Oracle ERP Cloud', trigger: 'Event-based', steps: 5, status: 'Active', lastRun: `${sampleDMY(-7)}, 12:00` },
  { id: 'FLW-003', name: 'Sync Inventory', system: 'SAP S/4HANA', trigger: 'Event-based', steps: 4, status: 'Active', lastRun: `${sampleDMY(-7)}, 09:36` },
  { id: 'FLW-004', name: 'Sync Cost Centers', system: 'Microsoft Dynamics 365', trigger: 'Scheduled', steps: 3, status: 'Active', lastRun: `${sampleDMY(-7)}, 06:00` },
  { id: 'FLW-005', name: 'Sync Employees', system: 'SAP S/4HANA', trigger: 'Scheduled', steps: 5, status: 'Active', lastRun: `${sampleDMY(-7)}, 10:00` },
  { id: 'FLW-006', name: 'VMS Event → Incident', system: 'VMS (Video Management)', trigger: 'Real-time', steps: 4, status: 'Active', lastRun: `${sampleDMY(-7)}, 14:30` },
  { id: 'FLW-007', name: 'BMS Alarm → Work Order', system: 'BMS (Building Mgmt.)', trigger: 'Real-time', steps: 5, status: 'Paused', lastRun: `${sampleDMY(-9)}, 17:12` }
];

export const TOPICS: BrokerTopic[] = [
  { name: 'asset.events', kind: 'Topic', ratePerMin: 1240, consumers: 4, lag: 12, published: 1_820_450 },
  { name: 'workorder.events', kind: 'Topic', ratePerMin: 860, consumers: 3, lag: 0, published: 962_310 },
  { name: 'iot.telemetry', kind: 'Topic', ratePerMin: 9_420, consumers: 6, lag: 340, published: 12_405_880 },
  { name: 'people.sync', kind: 'Queue', ratePerMin: 210, consumers: 2, lag: 0, published: 184_220 },
  { name: 'erp.outbound', kind: 'Queue', ratePerMin: 530, consumers: 2, lag: 1_250, published: 640_115 },
  { name: 'notifications.dispatch', kind: 'Queue', ratePerMin: 1_105, consumers: 3, lag: 4, published: 2_118_902 }
];

export const LOGS: LogEntry[] = mockOnly<LogEntry[]>(() => [
  { time: `${sampleDMY(-7)}, 14:31`, level: 'INFO', source: 'GET /api/v1/assets/{id}', message: '200 OK', ms: 182 },
  { time: `${sampleDMY(-7)}, 14:30`, level: 'INFO', source: 'Employee Master Sync', message: 'Completed: 24,520 records', ms: 192_000 },
  { time: `${sampleDMY(-7)}, 14:28`, level: 'WARN', source: 'Honeywell BMS BACnet Gateway', message: 'Response time above 2 s threshold', ms: 2_340 },
  { time: `${sampleDMY(-7)}, 14:25`, level: 'INFO', source: 'ACS Access Logs', message: 'Completed: 324,670 records', ms: 96_000 },
  { time: `${sampleDMY(-7)}, 14:15`, level: 'INFO', source: 'Work Order Sync', message: 'Completed: 4,892 records', ms: 107_000 },
  { time: `${sampleDMY(-7)}, 13:58`, level: 'ERROR', source: 'erp.outbound', message: 'Consumer lag exceeded 1,000 messages', ms: 0 },
  { time: `${sampleDMY(-7)}, 13:45`, level: 'INFO', source: 'Attendance Sync', message: 'Completed: 12,960 records', ms: 131_000 },
  { time: `${sampleDMY(-7)}, 13:12`, level: 'WARN', source: 'POST /api/v1/workorders', message: '429 Too Many Requests (client WO-Portal)', ms: 12 },
  { time: `${sampleDMY(-8)}, 23:00`, level: 'ERROR', source: 'Payroll SFTP File Drop', message: 'Authentication failed: key rejected', ms: 3_010 },
  { time: `${sampleDMY(-8)}, 22:40`, level: 'INFO', source: 'GET /api/v1/people', message: '200 OK', ms: 145 }
], []);

export const DEFAULT_SETTINGS: EngineSettings = {
  environment: 'Production',
  timeoutSec: 30,
  retries: 3,
  backoff: 'Exponential',
  rateLimit: 1000,
  alertEmail: 'integration-ops@asset360.com',
  auditLogging: true,
  payloadLogging: false,
  deadLetter: true
};
