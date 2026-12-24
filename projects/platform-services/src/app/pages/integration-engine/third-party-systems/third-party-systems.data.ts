import { mockOnly, sampleDMY } from 'shared-ui';
/** Seed data for Integration Engine – Third-Party Systems (design: "Asset360 Third-Party Integration Dashboard"). */

export type SystemKind = 'VMS' | 'ACS' | 'BMS' | 'NMS' | 'GIS' | 'HRIS' | 'ITSM' | 'CMMS' | 'Other';
export type TpStatus = 'Active' | 'In Progress' | 'Failed' | 'Inactive';
export type JobKind = 'Incremental' | 'Scheduled' | 'Full' | 'Manual' | 'Event-based' | 'Retry';

export interface ThirdPartyIntegration {
  id: string;
  name: string;
  /** Short code used in sync jobs (VMS, ACS, ...) */
  code: string;
  kind: SystemKind;
  category: string;
  type: string;
  status: TpStatus;
  lastSync: string;
  direction: string;
  data: string;
  /** The server's row (api mode) */
  row?: ApiThirdPartyRow;
}

export interface ApiThirdPartyRow {
  id: string; code: string; name: string; category: string; systemType: string | null; integrationType: string | null; direction: string | null; dataExchanged: string | null; status: string;
  statusReason: string | null; lastSyncAt: string | null; records30Days: number; baseUrl: string | null; reachable: boolean | null;
}

/** What the server calls the kinds of system; any other type counts as Other */
export const KIND_TYPES: Record<Exclude<SystemKind, 'Other'>, string> = {
  VMS: 'Video Management (VMS)', ACS: 'Access Control (ACS)', BMS: 'Building Management (BMS)', NMS: 'Network Management (NMS)', GIS: 'GIS / Mapping', HRIS: 'HR / Payroll (HRIS)',
  ITSM: 'ITSM / Service Desk', CMMS: 'CMMS / Maintenance'
};

export interface TpJob {
  name: string;
  system: string;
  type: JobKind;
  records: number;
  success: boolean;
  time: string;
  status?: string;
  message?: string | null;
}

export interface SystemTile {
  kind: SystemKind;
  label: string;
}

export const CATEGORIES = ['Security', 'Facilities', 'Location', 'IT / Network', 'HR', 'ITSM', 'CMMS / EAM', 'Enterprise'];
export const STATUSES: TpStatus[] = ['Active', 'In Progress', 'Failed', 'Inactive'];
export const DIRECTIONS = ['Inbound', 'Outbound', 'Bi-directional (Events, Metadata)', 'Bi-directional'];

/** "Common Third-Party Systems" tiles; clicking one filters the table */
export const TILES: SystemTile[] = [
  { kind: 'VMS', label: 'Video Management (VMS)' },
  { kind: 'ACS', label: 'Access Control (ACS)' },
  { kind: 'BMS', label: 'Building Management (BMS)' },
  { kind: 'NMS', label: 'Network Management (NMS)' },
  { kind: 'GIS', label: 'GIS / Mapping' },
  { kind: 'HRIS', label: 'HR / Payroll (HRIS)' },
  { kind: 'ITSM', label: 'ITSM / Service Desk' },
  { kind: 'CMMS', label: 'CMMS / EAM' },
  { kind: 'Other', label: 'Other Enterprise Systems' }
];

/** Left column of the architecture diagram */
export const ARCH_SYSTEMS: SystemTile[] = [
  { kind: 'VMS', label: 'VMS / Video' },
  { kind: 'ACS', label: 'Access Control (ACS)' },
  { kind: 'BMS', label: 'BMS / GRMS' },
  { kind: 'GIS', label: 'GIS / Map' },
  { kind: 'NMS', label: 'Network / NMS' },
  { kind: 'Other', label: 'Other Systems' }
];

export const ENGINE_FEATURES = ['Connectors & Adapters', 'Data Mapping & Conversion', 'Workflow Orchestration', 'Event & Data Processing', 'Error Handling & Retry', 'Monitoring & Health Checks'];
export const PLATFORM_MODULES = ['People360', 'Asset360', 'Environment360'];

export const USE_CASES: Record<SystemKind, string[]> = {
  VMS: [
    'Receive video events (motion, intrusion, etc.)',
    'Link video with alerts / incidents',
    'View live & recorded video from Asset360',
    'Attach video evidence to work orders / inspections',
    'Role-based access to video within the platform'
  ],
  ACS: ['Import door access events and alarms', 'Sync card holders with People360', 'Lock / unlock doors from incident workflows', 'Audit access to critical asset rooms'],
  BMS: ['Read equipment points (temperature, status, alarms)', 'Raise work orders from BMS alarms', 'Feed energy data into Environment360', 'Track runtime hours for preventive maintenance'],
  NMS: ['Monitor network device health (SNMP)', 'Create incidents for device outages', 'Map network assets to locations'],
  GIS: ['Show assets and work orders on maps', 'Geocode sites and locations', 'Route technicians to job sites'],
  HRIS: ['Sync employees, departments and positions', 'Feed attendance and leave into scheduling', 'Export labour hours for payroll'],
  ITSM: ['Exchange tickets with the IT service desk', 'Sync configuration items with Asset360', 'Escalate facility issues to IT'],
  CMMS: ['Migrate legacy maintenance history', 'Sync asset hierarchy and spare parts', 'Two-way work order status updates'],
  Other: ['Exchange data through REST, files or messages', 'Publish platform events to enterprise systems', 'Feed dashboards and analytics tools']
};

export const INTEGRATIONS: ThirdPartyIntegration[] = mockOnly<ThirdPartyIntegration[]>(() => [
  { id: 'TP-01', name: 'VMS (Video Management)', code: 'VMS', kind: 'VMS', category: 'Security', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 14:30`, direction: 'Bi-directional (Events, Metadata)', data: 'Camera, Events, Alarms, Snapshots' },
  { id: 'TP-02', name: 'ACS (Access Control)', code: 'ACS', kind: 'ACS', category: 'Security', type: 'Web Service', status: 'Active', lastSync: `${sampleDMY(-7)}, 14:25`, direction: 'Inbound', data: 'Doors, Card Holders, Access Events' },
  { id: 'TP-03', name: 'BMS (Building Mgmt.)', code: 'BMS', kind: 'BMS', category: 'Facilities', type: 'BACnet / API', status: 'Active', lastSync: `${sampleDMY(-7)}, 13:50`, direction: 'Bi-directional', data: 'Equipment Points, Alarms, Trends' },
  { id: 'TP-04', name: 'GIS (Mapping & Location)', code: 'GIS', kind: 'GIS', category: 'Location', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 13:40`, direction: 'Inbound', data: 'Sites, Floors, Coordinates' },
  { id: 'TP-05', name: 'Network (NMS)', code: 'NMS', kind: 'NMS', category: 'IT / Network', type: 'SNMP / API', status: 'Active', lastSync: `${sampleDMY(-7)}, 13:20`, direction: 'Inbound', data: 'Devices, Interfaces, Traps' },
  { id: 'TP-06', name: 'Visitor Management', code: 'VIS', kind: 'ACS', category: 'Security', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 13:05`, direction: 'Inbound', data: 'Visitors, Passes, Check-ins' },
  { id: 'TP-07', name: 'Fire Alarm Panel (FACP)', code: 'FACP', kind: 'BMS', category: 'Facilities', type: 'Modbus / API', status: 'Active', lastSync: `${sampleDMY(-7)}, 12:55`, direction: 'Inbound', data: 'Zones, Alarms, Faults' },
  { id: 'TP-08', name: 'Energy Metering', code: 'EMS', kind: 'BMS', category: 'Facilities', type: 'MQTT', status: 'Active', lastSync: `${sampleDMY(-7)}, 12:40`, direction: 'Inbound', data: 'Meters, kWh Readings' },
  { id: 'TP-09', name: 'Parking Management', code: 'PRK', kind: 'Other', category: 'Facilities', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 12:10`, direction: 'Inbound', data: 'Bays, Occupancy, Permits' },
  { id: 'TP-10', name: 'HRIS (SuccessFactors)', code: 'HRIS', kind: 'HRIS', category: 'HR', type: 'OData', status: 'Active', lastSync: `${sampleDMY(-7)}, 10:00`, direction: 'Inbound', data: 'Employees, Positions, Org Units' },
  { id: 'TP-11', name: 'Payroll (ADP)', code: 'PAY', kind: 'HRIS', category: 'HR', type: 'SFTP (File)', status: 'Failed', lastSync: `${sampleDMY(-8)}, 23:00`, direction: 'Outbound', data: 'Timesheets, Overtime' },
  { id: 'TP-12', name: 'ITSM (ServiceNow)', code: 'ITSM', kind: 'ITSM', category: 'ITSM', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 14:02`, direction: 'Bi-directional', data: 'Incidents, CIs, Requests' },
  { id: 'TP-13', name: 'Jira Service Management', code: 'JSM', kind: 'ITSM', category: 'ITSM', type: 'REST API', status: 'In Progress', lastSync: '—', direction: 'Bi-directional', data: 'Tickets, Comments' },
  { id: 'TP-14', name: 'IBM Maximo', code: 'MAX', kind: 'CMMS', category: 'CMMS / EAM', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 11:45`, direction: 'Bi-directional', data: 'Assets, Work Orders, Parts' },
  { id: 'TP-15', name: 'Esri ArcGIS Indoors', code: 'ARC', kind: 'GIS', category: 'Location', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 11:30`, direction: 'Inbound', data: 'Floor Plans, Spaces' },
  { id: 'TP-16', name: 'Email Gateway (SMTP)', code: 'SMTP', kind: 'Other', category: 'IT / Network', type: 'SMTP', status: 'Active', lastSync: `${sampleDMY(-7)}, 14:29`, direction: 'Outbound', data: 'Notifications' },
  { id: 'TP-17', name: 'SMS Gateway', code: 'SMS', kind: 'Other', category: 'IT / Network', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 14:27`, direction: 'Outbound', data: 'Notifications' },
  { id: 'TP-18', name: 'Power BI', code: 'PBI', kind: 'Other', category: 'Enterprise', type: 'REST API', status: 'Active', lastSync: `${sampleDMY(-7)}, 09:00`, direction: 'Outbound', data: 'Datasets, KPIs' }
], []);

export const TP_JOBS: TpJob[] = mockOnly<TpJob[]>(() => [
  { name: 'VMS Event Sync', system: 'VMS', type: 'Incremental', records: 125_430, success: true, time: '20 Nov 14:30' },
  { name: 'ACS Access Logs', system: 'ACS', type: 'Incremental', records: 324_670, success: true, time: '20 Nov 14:25' },
  { name: 'BMS Equipment Data', system: 'BMS', type: 'Scheduled', records: 4_892, success: true, time: '20 Nov 13:50' }
], []);

/** Headline figures from the design that are not derivable from the rows */
export const DATA_EXCHANGED = '48.7M';
export const AVG_LATENCY_MS = 320;
export const SUCCESS_RATE = '99.65%';
