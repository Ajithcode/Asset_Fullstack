import { sampleDMY } from 'shared-ui';
import { ApiEvent } from '../iot-store';
export type Severity = 'Critical' | 'High' | 'Medium' | 'Low' | 'Info';
export type EventStatus = 'Active' | 'Acknowledged' | 'In Progress' | 'Escalated' | 'Resolved';
export type EventIcon = 'temp' | 'geofence' | 'offline' | 'battery' | 'movement' | 'vibration';

export interface IotEvent {
  id: string;
  time: string;
  type: string;
  icon: EventIcon;
  device: string;
  asset: string;
  location: string;
  site: string;
  severity: Severity;
  status: EventStatus;
  /** The server's record (api mode) */
  row?: ApiEvent;
}

export interface EventType { name: string; icon: EventIcon; severity: Severity; }
export interface EventRule { name: string; type: string; threshold: string; correlation: string; enabled: boolean; id?: string; canChange?: boolean; }
export interface Channel { name: string; enabled: boolean; key?: string; available?: boolean; note?: string | null; }
export interface EscalationLevel { level: string; afterMin: number | null; notify: string; }

export const SEVERITIES: Severity[] = ['Critical', 'High', 'Medium', 'Low'];
export const STATUSES: EventStatus[] = ['Active', 'Acknowledged', 'In Progress', 'Escalated', 'Resolved'];

export const HEADLINE = { total: 24860, active: 128, acknowledged: 3420, inProgress: 87, resolved: 21225, response: '4.2 min', responseDelta: '-36%' };

export const EVENT_TYPES: EventType[] = [
  { name: 'High Temperature', icon: 'temp', severity: 'Critical' },
  { name: 'Geofence Breach', icon: 'geofence', severity: 'High' },
  { name: 'Device Offline', icon: 'offline', severity: 'High' },
  { name: 'Low Battery', icon: 'battery', severity: 'Medium' },
  { name: 'Asset Movement', icon: 'movement', severity: 'Medium' },
  { name: 'Vibration Alarm', icon: 'vibration', severity: 'High' }
];

/** The five live events in the design, newest first */
const DESIGN_EVENTS: IotEvent[] = [
  { id: 'EVT-109872', time: `${sampleDMY(-7)} 14:32`, type: 'High Temperature', icon: 'temp', device: 'SEN-HT-001', asset: 'Compressor – C-01', location: 'Riverside Plant – Zone A', site: 'Riverside Plant', severity: 'Critical', status: 'Active' },
  { id: 'EVT-109871', time: `${sampleDMY(-7)} 14:28`, type: 'Geofence Breach', icon: 'geofence', device: 'TAG-VEH-104', asset: 'Forklift – FL-104', location: 'Yard – North Gate', site: 'Yard', severity: 'High', status: 'In Progress' },
  { id: 'EVT-109870', time: `${sampleDMY(-7)} 14:21`, type: 'Device Offline', icon: 'offline', device: 'GW-01', asset: 'BLE Gateway – GW-01', location: 'Central Warehouse', site: 'Central Warehouse', severity: 'High', status: 'Active' },
  { id: 'EVT-109869', time: `${sampleDMY(-7)} 14:10`, type: 'Low Battery', icon: 'battery', device: 'TAG-AT-778', asset: 'Asset Tag – AT-778', location: 'Site B – Floor 2', site: 'Central Warehouse', severity: 'Medium', status: 'Acknowledged' },
  { id: 'EVT-109868', time: `${sampleDMY(-7)} 14:05`, type: 'Asset Movement', icon: 'movement', device: 'ASSET-CR-021', asset: 'Crane – CR-021', location: 'Workshop', site: 'Workshop', severity: 'Medium', status: 'In Progress' }
];

const OLDER: [string, EventIcon, string, string, string, string, Severity, EventStatus][] = [
  ['Vibration Alarm', 'vibration', 'SEN-VB-014', 'Pump – P-14', 'Riverside Plant – Zone B', 'Riverside Plant', 'High', 'Resolved'],
  ['High Temperature', 'temp', 'SEN-HT-007', 'Chiller – AST-0005', 'Riverside Plant – Zone C', 'Riverside Plant', 'Critical', 'Resolved'],
  ['Low Battery', 'battery', 'TAG-AT-512', 'Asset Tag – AT-512', 'Warehouse – Aisle 4', 'Central Warehouse', 'Low', 'Resolved'],
  ['Device Offline', 'offline', 'GW-07', 'LoRa Gateway – GW-07', 'Site A – Roof', 'Tech Park Office', 'High', 'Escalated'],
  ['Geofence Breach', 'geofence', 'TAG-VEH-118', 'Truck – TR-118', 'Yard – South Gate', 'Yard', 'High', 'Resolved'],
  ['Asset Movement', 'movement', 'ASSET-GN-004', 'Generator – GN-004', 'Site B – Plant Room', 'Central Warehouse', 'Medium', 'Resolved'],
  ['Low Battery', 'battery', 'TAG-AT-233', 'Asset Tag – AT-233', 'Site A – Floor 1', 'Tech Park Office', 'Low', 'Acknowledged'],
  ['High Temperature', 'temp', 'SEN-HT-019', 'Transformer – TX-03', 'Riverside Plant – Substation', 'Riverside Plant', 'Critical', 'Resolved'],
  ['Vibration Alarm', 'vibration', 'SEN-VB-021', 'Motor – M-21', 'Workshop', 'Workshop', 'Medium', 'Resolved'],
  ['Device Offline', 'offline', 'AST-0028', 'Camera – Loading Bay', 'Riverside Plant – Dock', 'Riverside Plant', 'Medium', 'Resolved']
];

export const EVENTS: IotEvent[] = [
  ...DESIGN_EVENTS,
  ...OLDER.map(([type, icon, device, asset, location, site, severity, status], i) => ({
    id: `EVT-${109867 - i}`,
    time: `20 Nov 2026 ${String(13 - Math.floor(i / 2)).padStart(2, '0')}:${String(55 - (i % 2) * 25).padStart(2, '0')}`,
    type, icon, device, asset, location, site, severity, status
  }))
];

export const SITES = ['Riverside Plant', 'Central Warehouse', 'Tech Park Office'];

/** Daily events by severity, oldest first (the design shows the last 7 days, 14–20 Nov) */
export const TREND_LABELS = ['07 Nov', '08 Nov', '09 Nov', '10 Nov', '11 Nov', '12 Nov', '13 Nov', '14 Nov', '15 Nov', '16 Nov', '17 Nov', '18 Nov', '19 Nov', '20 Nov'];
export const TREND: Record<Exclude<Severity, 'Info'>, number[]> = {
  Critical: [14, 19, 12, 16, 22, 15, 18, 18, 20, 17, 17, 20, 35, 35],
  High: [16, 18, 15, 20, 24, 17, 21, 15, 25, 18, 28, 35, 30, 50],
  Medium: [24, 30, 21, 26, 33, 25, 28, 25, 40, 22, 30, 35, 45, 60],
  Low: [28, 31, 26, 33, 37, 30, 34, 30, 35, 30, 35, 45, 55, 70]
};

export const RULES: EventRule[] = [
  { name: 'Overheat', type: 'High Temperature', threshold: 'Temp > 40°C for 2 min', correlation: 'Same asset, 10 min', enabled: true },
  { name: 'Zone Exit', type: 'Geofence Breach', threshold: 'Tag outside zone', correlation: 'Same tag, 5 min', enabled: true },
  { name: 'Heartbeat Loss', type: 'Device Offline', threshold: '3 missed heartbeats', correlation: 'Same gateway, 15 min', enabled: true },
  { name: 'Battery Low', type: 'Low Battery', threshold: 'Battery < 20%', correlation: 'Same device, 24 h', enabled: true },
  { name: 'Excess Vibration', type: 'Vibration Alarm', threshold: 'RMS > 7 mm/s', correlation: 'Same asset, 10 min', enabled: false }
];

export const CHANNELS: Channel[] = [
  { name: 'Email', enabled: true },
  { name: 'SMS', enabled: true },
  { name: 'Push notification', enabled: true },
  { name: 'In-app alert', enabled: true },
  { name: 'Microsoft Teams', enabled: false }
];

export const ESCALATION: EscalationLevel[] = [
  { level: 'Level 1', afterMin: 5, notify: 'Shift Supervisor' },
  { level: 'Level 2', afterMin: 15, notify: 'Maintenance Manager' },
  { level: 'Level 3', afterMin: 30, notify: 'Operations Head' }
];

/** Pool used by the Live feed to simulate incoming events */
export const LIVE_POOL: Omit<IotEvent, 'id' | 'time' | 'status'>[] = [
  { type: 'High Temperature', icon: 'temp', device: 'SEN-HT-004', asset: 'Compressor – C-04', location: 'Riverside Plant – Zone A', site: 'Riverside Plant', severity: 'Critical' },
  { type: 'Geofence Breach', icon: 'geofence', device: 'TAG-VEH-109', asset: 'Forklift – FL-109', location: 'Yard – East Gate', site: 'Yard', severity: 'High' },
  { type: 'Device Offline', icon: 'offline', device: 'GW-12', asset: 'BLE Gateway – GW-12', location: 'Warehouse – Dock 3', site: 'Central Warehouse', severity: 'High' },
  { type: 'Low Battery', icon: 'battery', device: 'TAG-AT-904', asset: 'Asset Tag – AT-904', location: 'Site A – Floor 3', site: 'Tech Park Office', severity: 'Low' },
  { type: 'Asset Movement', icon: 'movement', device: 'ASSET-PL-011', asset: 'Pallet Jack – PL-011', location: 'Workshop', site: 'Workshop', severity: 'Medium' },
  { type: 'Vibration Alarm', icon: 'vibration', device: 'SEN-VB-030', asset: 'Fan – F-30', location: 'Site B – Plant Room', site: 'Central Warehouse', severity: 'Medium' }
];
