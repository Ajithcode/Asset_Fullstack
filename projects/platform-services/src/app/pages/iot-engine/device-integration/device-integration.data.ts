import { mockOnly, sampleDMY } from 'shared-ui';
import { ApiIntegration } from '../iot-store';
export type IntegrationStatus = 'Connected' | 'Degraded' | 'Disconnected' | 'No Data';
export type Health = 'Healthy' | 'Warning' | 'Critical' | 'No Data';
export type DeviceIcon =
  | 'face' | 'ble' | 'lora' | 'cctv' | 'door' | 'thermo' | 'meter' | 'fire' | 'truck' | 'vibration' | 'lift' | 'hvac' | 'water' | 'lock' | 'parking' | 'rfid' | 'ups' | 'people';

export interface Integration {
  id: string;
  name: string;
  icon: DeviceIcon;
  deviceType: string;
  protocol: string;
  status: IntegrationStatus;
  devices: number;
  offline: number;
  issues: number;
  manufacturer: string;
  syncMode: string;
  lastData: string;
  health: Health;
  site: string;
  /** Devices sending data (api mode; mock: devices less offline) */
  online?: number;
  /** The server's record (api mode) */
  row?: ApiIntegration;
}

export interface RegistryDevice { id: string; name: string; integration: string; site: string; firmware: string; lastSeen: string; online: boolean; key?: string; state?: string; }
export interface Mapping { source: string; target: string; transform: string; id?: string; options?: unknown; }
export interface IntegrationLog { time: string; integration: string; level: 'Info' | 'Warning' | 'Error'; message: string; detail?: string; }

export const HEADLINE = { ingestion: '28.4', ingestionUnit: 'M records', health: '98.7%' };

/** Pill colour per device type */
export const TYPE_PILL: Record<string, string | undefined> = {
  'Access / Biometric': 'pill--purple',
  'Tracking (BLE)': 'pill--sky',
  'IoT Gateway': 'pill--green',
  Video: 'pill--amber',
  'Physical Access': 'pill--purple',
  Environment: 'pill--green',
  Energy: 'pill--amber',
  Safety: 'pill--red',
  'Tracking (GPS)': 'pill--sky',
  'Condition Monitoring': 'pill--blue',
  'Building Systems': 'pill--blue',
  'Tracking (RFID)': 'pill--sky'
};

export const DEVICE_TYPES = Object.keys(TYPE_PILL);
export const PROTOCOLS = ['MQTT', 'HTTP (REST)', 'Modbus TCP', 'Modbus RTU', 'ONVIF / RTSP', 'OSDP / Wiegand', 'LNS (LoRaWAN)', 'LoRaWAN', 'BLE', 'BACnet/IP', 'SNMP', 'SNMP / HTTP'];
export const SUPPORTED = ['MQTT', 'HTTP/REST', 'Modbus (TCP/RTU)', 'ONVIF', 'OSDP', 'LoRaWAN', 'BLE', 'SNMP'];
export const SYNC_MODES = ['Real-time (Push)', 'Polling (1 min)', 'Polling (5 min)', 'Batch (Hourly)'];

type Seed = [string, DeviceIcon, string, string, number, number, number, string, string];
// name, icon, device type, protocol, devices, offline, issues, manufacturer, site
const SEED: Seed[] = [
  ['People Terminals', 'face', 'Access / Biometric', 'HTTP (REST)', 1500, 8, 3, 'Megvii', 'Riverside Plant'],
  ['BLE Gateways', 'ble', 'Tracking (BLE)', 'MQTT', 3200, 42, 9, 'Kontakt.io', 'Central Warehouse'],
  ['LoRaWAN Gateways', 'lora', 'IoT Gateway', 'LNS (LoRaWAN)', 200, 3, 1, 'Milesight', 'Tech Park Office'],
  ['CCTV / VMS', 'cctv', 'Video', 'ONVIF / RTSP', 320, 6, 4, 'Hikvision', 'Riverside Plant'],
  ['Access Controllers', 'door', 'Physical Access', 'OSDP / Wiegand', 480, 5, 2, 'HID Global', 'Central Warehouse'],
  ['Environmental Sensors', 'thermo', 'Environment', 'Modbus TCP', 6240, 96, 14, 'Siemens', 'Riverside Plant'],
  ['Smart Meters', 'meter', 'Energy', 'Modbus RTU', 180, 12, 3, 'Schneider Electric', 'Riverside Plant'],
  ['Fire Alarm Panels', 'fire', 'Safety', 'BACnet/IP', 24, 1, 0, 'Honeywell', 'Central Warehouse'],
  ['Fleet Telematics', 'truck', 'Tracking (GPS)', 'MQTT', 96, 14, 2, 'Teltonika', 'Yard'],
  ['Vibration Sensors', 'vibration', 'Condition Monitoring', 'MQTT', 140, 9, 3, 'SKF', 'Workshop'],
  ['Lift Controllers', 'lift', 'Building Systems', 'BACnet/IP', 18, 0, 0, 'KONE', 'Tech Park Office'],
  ['HVAC BMS', 'hvac', 'Building Systems', 'BACnet/IP', 64, 4, 1, 'Johnson Controls', 'Riverside Plant'],
  ['Water Leak Sensors', 'water', 'Environment', 'LoRaWAN', 110, 11, 2, 'Milesight', 'Central Warehouse'],
  ['Smart Locks', 'lock', 'Physical Access', 'BLE', 72, 6, 1, 'Salto', 'Tech Park Office'],
  ['Parking Sensors', 'parking', 'IoT Gateway', 'LoRaWAN', 48, 7, 1, 'Nwave', 'Yard'],
  ['RFID Readers', 'rfid', 'Tracking (RFID)', 'SNMP / HTTP', 36, 5, 1, 'Zebra', 'Central Warehouse'],
  ['Power UPS', 'ups', 'Energy', 'SNMP', 30, 3, 1, 'APC', 'Riverside Plant'],
  ['Occupancy Counters', 'people', 'Environment', 'HTTP (REST)', 18, 4, 0, 'Xovis', 'Central Warehouse']
];

/** 18 integrations; their device / offline / issue totals give the design's 12,540 / 236 / 48 */
export const INTEGRATIONS: Integration[] = SEED.map(([name, icon, deviceType, protocol, devices, offline, issues, manufacturer, site], i) => ({
  id: `INT-${String(i + 1).padStart(3, '0')}`,
  name, icon, deviceType, protocol, devices, offline, issues, manufacturer, site,
  status: offline / devices > 0.1 ? 'Degraded' : 'Connected',
  syncMode: protocol.includes('Modbus') || protocol.includes('SNMP') ? 'Polling (1 min)' : 'Real-time (Push)',
  lastData: `20 Nov 2026 ${String(14 - (i % 3)).padStart(2, '0')}:${String(32 - i).padStart(2, '0')}`,
  health: offline / devices > 0.1 ? 'Warning' : 'Healthy'
}));

export const REGISTRY: RegistryDevice[] = mockOnly<RegistryDevice[]>(() => [
  { id: 'DEV-PT-0001', name: 'Face Terminal – Main Gate', integration: 'People Terminals', site: 'Riverside Plant', firmware: 'v4.2.1', lastSeen: `${sampleDMY(-7)} 14:32`, online: true },
  { id: 'DEV-PT-0002', name: 'Face Terminal – Admin Lobby', integration: 'People Terminals', site: 'Riverside Plant', firmware: 'v4.2.1', lastSeen: `${sampleDMY(-7)} 14:31`, online: true },
  { id: 'DEV-BLE-0114', name: 'BLE Gateway – Aisle 14', integration: 'BLE Gateways', site: 'Central Warehouse', firmware: 'v2.8.0', lastSeen: `${sampleDMY(-7)} 14:30`, online: true },
  { id: 'DEV-BLE-0201', name: 'BLE Gateway – Dock 2', integration: 'BLE Gateways', site: 'Central Warehouse', firmware: 'v2.7.4', lastSeen: `${sampleDMY(-7)} 09:12`, online: false },
  { id: 'DEV-LW-0003', name: 'LoRa Gateway – Roof North', integration: 'LoRaWAN Gateways', site: 'Tech Park Office', firmware: 'v1.9.2', lastSeen: `${sampleDMY(-7)} 14:29`, online: true },
  { id: 'DEV-AST-0028', name: 'Camera – Loading Bay', integration: 'CCTV / VMS', site: 'Riverside Plant', firmware: 'v5.7.3', lastSeen: `${sampleDMY(-7)} 14:32`, online: true },
  { id: 'DEV-ACC-0012', name: 'Door Controller – Server Room', integration: 'Access Controllers', site: 'Central Warehouse', firmware: 'v3.1.0', lastSeen: `${sampleDMY(-7)} 14:28`, online: true },
  { id: 'DEV-ENV-1180', name: 'Temp/Humidity – Compressor Room', integration: 'Environmental Sensors', site: 'Riverside Plant', firmware: 'v2.0.5', lastSeen: `${sampleDMY(-7)} 14:32`, online: true },
  { id: 'DEV-ENV-2241', name: 'CO₂ Sensor – Office L2', integration: 'Environmental Sensors', site: 'Riverside Plant', firmware: 'v2.0.5', lastSeen: `${sampleDMY(-8)} 22:04`, online: false },
  { id: 'DEV-AST-0012', name: 'Telematics – Forklift FL-21', integration: 'Fleet Telematics', site: 'Yard', firmware: 'v7.1.2', lastSeen: `${sampleDMY(-7)} 14:25`, online: true }
], []);

export const MAPPINGS: Mapping[] = [
  { source: 'payload.temp_c', target: 'Telemetry.Temperature (°C)', transform: 'None' },
  { source: 'payload.rh', target: 'Telemetry.Humidity (%)', transform: 'None' },
  { source: 'payload.batt_mv', target: 'Device.Battery (%)', transform: 'mV → %' },
  { source: 'device.serial', target: 'Asset.Serial Number', transform: 'Uppercase' },
  { source: 'device.ts', target: 'Telemetry.Timestamp', transform: 'Epoch → ISO 8601' },
  { source: 'person.id', target: 'People360.Employee ID', transform: 'Lookup' }
];
export const TRANSFORMS = ['None', 'Uppercase', 'mV → %', 'Epoch → ISO 8601', '°F → °C', 'Lookup', 'Round (2 dp)'];

export const LOGS: IntegrationLog[] = mockOnly<IntegrationLog[]>(() => [
  { time: `${sampleDMY(-7)} 14:32`, integration: 'People Terminals', level: 'Info', message: 'Batch of 248 attendance events received' },
  { time: `${sampleDMY(-7)} 14:30`, integration: 'BLE Gateways', level: 'Warning', message: 'Gateway DEV-BLE-0201 missed 3 heartbeats' },
  { time: `${sampleDMY(-7)} 14:21`, integration: 'Environmental Sensors', level: 'Error', message: 'Modbus timeout on register 40021 (DEV-ENV-2241)' },
  { time: `${sampleDMY(-7)} 14:10`, integration: 'CCTV / VMS', level: 'Info', message: 'ONVIF event subscription renewed' },
  { time: `${sampleDMY(-7)} 13:58`, integration: 'Fleet Telematics', level: 'Warning', message: '14 devices reporting stale GPS fixes' },
  { time: `${sampleDMY(-7)} 13:40`, integration: 'Access Controllers', level: 'Info', message: 'OSDP secure channel re-keyed' },
  { time: `${sampleDMY(-7)} 13:12`, integration: 'LoRaWAN Gateways', level: 'Info', message: 'Firmware v1.9.2 rolled out to 200 gateways' }
], []);
