/**
 * Static demo IoT device registry (what /api/iot-devices returned). This array is the in-memory store every page
 * reads: IoT Device Management edits it, the other pages (health, configuration, firmware, telemetry, analytics,
 * replacement, maintenance, sensors) look devices up in it. Changes last until the page is reloaded.
 */
import { SAMPLE_ASSETS, mockOnly, sampleAssetByTag } from 'shared-ui';
import { assetByRef, siteById } from '../shared/master-data.data';
import { hashOf, isoDaysAgo, isoMinutesAgo } from '../shared/tracking-api';
import { modelByNumber } from '../device-type-model/device-models.data';
import type { IoTDeviceDto } from './iot-device-api.service';

/** Connection state the demo keeps per device (drives last seen, health records and status). */
export type DemoConn = 'Online' | 'Warning' | 'Offline';

interface DeviceSpec {
  id: string;
  name: string;
  model: string;
  asset: string | null;
  site: string;
  gateway: string | null;
  battery: number | null;
  /** Minutes since the last message. */
  seenMin: number;
  conn: DemoConn;
  health: 'Good' | 'Warning' | 'Critical';
  firmware: string;
  installedDays: number;
  rssi: number;
}

/** Site id of each gateway / repeater (see SAMPLE_SITES). */
const infra = (id: string, name: string, model: string, site: string, seenMin: number, fw: string, days: number, rssi: number): DeviceSpec => ({
  id, name, model, asset: null, site, gateway: null, battery: null, seenMin, conn: 'Online', health: 'Good', firmware: fw, installedDays: days, rssi,
});

/** Sensors on equipment (not tracked assets): [id, model, asset tag, what it measures, battery, minutes since last message, conn, health, firmware, installed days, rssi, gateway]. */
const SENSORS: [string, string, string, string, number | null, number, DemoConn, DeviceSpec['health'], string, number, number, string][] = [
  ['TMP-3001', 'EM300-TH', 'AST-0009', 'Winding Temperature', 88, 4, 'Online', 'Good', '1.3.2', 270, -88, 'GW-01'],
  ['TMP-3002', 'EM300-TH', 'AST-0010', 'Winding Temperature', 86, 6, 'Online', 'Good', '1.3.2', 270, -86, 'GW-01'],
  ['TMP-3003', 'EM300-TH', 'AST-0005', 'Supply Temperature', 72, 3, 'Online', 'Good', '1.2.0', 452, -91, 'GW-01'],
  ['TMP-3004', 'EM300-TH', 'AST-0008', 'Winding Temperature', 54, 7, 'Online', 'Good', '1.3.2', 150, -99, 'GW-02'],
  ['TMP-3005', 'EM300-TH', 'AST-0001', 'Enclosure Temperature', 41, 38, 'Warning', 'Warning', '1.1.0', 505, -104, 'GW-01'],
  ['VIB-4001', 'WISE-2410', 'AST-0025', 'Vibration', 67, 5, 'Online', 'Critical', '2.2.1', 410, -89, 'GW-01'],
  ['VIB-4002', 'WISE-2410', 'AST-0004', 'Compressor Vibration', 59, 9, 'Online', 'Warning', '2.1.0', 410, -92, 'GW-01'],
  ['VIB-4003', 'WISE-2410', 'AST-0006', 'Fan Vibration', 81, 4, 'Online', 'Good', '2.2.1', 220, -84, 'GW-03'],
  ['VIB-4004', 'WISE-2410', 'AST-0002', 'Engine Vibration', 76, 8, 'Online', 'Good', '2.2.1', 198, -87, 'GW-03'],
  ['VIB-4005', 'WISE-2410', 'AST-0003', 'Engine Vibration', 9, 545, 'Offline', 'Critical', '2.0.0', 690, -112, 'GW-03'],
  ['VIB-4006', 'WISE-2410', 'AST-0046', 'Pump Vibration', 70, 6, 'Online', 'Good', '2.2.1', 160, -85, 'GW-04'],
  ['EMT-5001', 'SDM630-LoRa', 'AST-0007', 'Energy Meter', null, 2, 'Online', 'Good', '1.2.0', 240, -80, 'GW-01'],
  ['EMT-5002', 'SDM630-LoRa', 'AST-0005', 'Energy Meter', null, 3, 'Online', 'Good', '1.1.0', 240, -82, 'GW-01'],
  ['EMT-5003', 'SDM630-LoRa', 'AST-0048', 'Energy Meter', null, 12, 'Online', 'Warning', '1.2.0', 120, -90, 'GW-05'],
];

function buildSpecs(): DeviceSpec[] {
  const out: DeviceSpec[] = [
    // gateways and repeaters (ids match the sample sites)
    infra('GW-01', 'LoRaWAN Gateway 1 (Plant roof)', 'UG65', 'site-01', 0.4, '2.4.3', 540, -58),
    infra('GW-02', 'BLE Gateway 2 (Production Block 1)', 'Portal Beam', 'site-01', 0.6, '1.6.2', 342, -52),
    infra('GW-03', 'LoRaWAN Gateway 3 (Utility area)', 'UG65', 'site-01', 0.5, '2.3.0', 455, -63),
    infra('GW-04', 'LoRaWAN Gateway 4 (Warehouse)', 'UG65', 'site-02', 0.3, '2.4.3', 498, -61),
    infra('GW-05', 'BLE Gateway 5 (Warehouse)', 'Portal Beam', 'site-02', 0.8, '1.5.1', 330, -55),
    infra('RP-01', 'Signal Repeater 1', 'Portal Beam', 'site-01', 1.1, '1.6.2', 300, -57),
    infra('RP-02', 'Signal Repeater 2', 'Portal Beam', 'site-01', 0.9, '1.6.2', 290, -60),
    infra('RP-03', 'Signal Repeater 3', 'Portal Beam', 'site-02', 1.0, '1.5.1', 280, -62),
  ];
  // one BLE asset tag per tracked asset (TAG-nnnn matches AST-nnnn): 16 online, 5 idle, 4 offline
  for (const a of SAMPLE_ASSETS) {
    const d = a.device;
    if (!d) continue;
    const conn: DemoConn = d.network === 'Online' ? 'Online' : d.network === 'Idle' ? 'Warning' : 'Offline';
    out.push({
      id: d.tagId, name: `${a.name} Tag`, model: 'Asset Tag 2', asset: a.registrationId, site: a.siteId, gateway: d.gateway, battery: d.battery,
      seenMin: d.network === 'Online' ? 1 + (a.id % 5) : d.network === 'Idle' ? 45 + a.id * 7 : 2 * 1440 + a.id * 61, conn,
      health: d.network === 'Offline' ? 'Critical' : d.network === 'Idle' || d.battery < 20 ? 'Warning' : 'Good', firmware: d.firmware, installedDays: 120 + a.id * 9, rssi: d.signal || -100,
    });
  }
  // a spare tag in stock (not on any asset)
  out.push({ id: 'TAG-0099', name: 'Spare Asset Tag', model: 'Asset Tag 2', asset: null, site: 'site-02', gateway: null, battery: 31, seenMin: 5760, conn: 'Offline', health: 'Warning', firmware: '2.3.0', installedDays: 402, rssi: -96 });
  for (const [id, model, tag, what, battery, seenMin, conn, health, firmware, days, rssi, gw] of SENSORS) {
    const a = sampleAssetByTag(tag)!;
    out.push({ id, name: `${a.name} ${what}`, model, asset: a.registrationId, site: a.siteId, gateway: gw, battery, seenMin, conn, health, firmware, installedDays: days, rssi });
  }
  return out;
}

const S: DeviceSpec[] = mockOnly(buildSpecs, []);

/** Minutes since the last message, per device id (kept current on every read, so online devices stay online). */
export const LAST_SEEN_MIN: Record<string, number> = Object.fromEntries(S.map((s) => [s.id, s.seenMin]));
/** Connection state per device id. */
export const DEVICE_CONN: Record<string, DemoConn> = Object.fromEntries(S.map((s) => [s.id, s.conn]));
/** Signal strength per device id, dBm. */
export const DEVICE_RSSI: Record<string, number> = Object.fromEntries(S.map((s) => [s.id, s.rssi]));

function serialOf(model: string, id: string): string {
  const h = String(hashOf(id)).padStart(10, '0');
  if (model === 'Asset Tag 2') return `KTAG2-${h.slice(0, 6)}`;
  if (model === 'FX9600') return `FX96${h.slice(0, 8)}`;
  if (model === 'SDM630-LoRa') return `SDM${h.slice(0, 9)}`;
  if (model === 'WISE-2410') return `AKW${h.slice(0, 8)}`;
  if (model === 'Portal Beam') return `PB-${h.slice(0, 8)}`;
  return `6136${h.slice(0, 6)}`;
}

function build(s: DeviceSpec): IoTDeviceDto {
  const m = modelByNumber(s.model);
  const a = assetByRef(s.asset);
  const site = siteById(s.site);
  const created = isoDaysAgo(s.installedDays);
  return {
    id: `6600c3d2a1b4e5${String(hashOf(s.id) % 10_000_000_000).padStart(10, '0')}`,
    deviceId: s.id,
    deviceName: s.name,
    deviceType: m?.deviceType ?? 'Sensor',
    model: s.model,
    serialNumber: serialOf(s.model, s.id),
    connectivity: m?.protocol ?? m?.connectivity ?? '',
    siteId: site?.id ?? null,
    siteName: site?.name ?? null,
    assetRegistrationId: a?.regId ?? null,
    assetCode: a?.tag ?? null,
    assetName: a?.name ?? null,
    gateway: s.gateway,
    powerSource: m?.powerSource ?? 'Battery (replaceable)',
    batteryLevel: s.battery,
    lastSeenAt: isoMinutesAgo(s.seenMin),
    health: s.health,
    firmwareVersion: s.firmware,
    pendingFirmwareVersion: null,
    firmwareUpdateScheduledAt: null,
    createdBy: s.installedDays > 300 ? 'isha.verma' : 'demo.admin',
    createdAt: created,
    updatedBy: s.installedDays > 200 ? 'rohan.desai' : null,
    updatedAt: s.installedDays > 200 ? isoDaysAgo(Math.round(s.installedDays / 3)) : null,
    clientId: 'demo-client',
    tenantId: 'demo-tenant',
    status: s.conn === 'Offline' ? 'Offline' : 'Online',
    batteryPercent: s.battery,
    lowBattery: s.battery !== null && s.battery < 20,
    signalDbm: s.rssi,
    modelDisplayName: m ? `${m.manufacturer} ${m.modelNumber}` : s.model,
    protocol: m?.protocol ?? null,
    latitude: site?.lat ?? null,
    longitude: site?.lng ?? null,
  };
}

/** Firmware updates already scheduled (device id → target version, hours from now; negative = rolling out now). */
const PENDING_FIRMWARE: Record<string, [string, number]> = {
  'GW-03': ['2.4.3', 20],
  'VIB-4002': ['2.2.1', -2],
  'TMP-3003': ['1.3.2', -2],
  'TMP-3005': ['1.3.2', -2],
  'TAG-0033': ['2.6.1', 44],
};

/** The in-memory device registry. */
export const IOT_DEVICES: IoTDeviceDto[] = S.map((s) => {
  const d = build(s);
  const p = PENDING_FIRMWARE[s.id];
  if (p) {
    d.pendingFirmwareVersion = p[0];
    d.firmwareUpdateScheduledAt = new Date(Math.round((Date.now() + p[1] * 3_600_000) / 900_000) * 900_000).toISOString();
  }
  return d;
});

/** The registry with last-seen times moved up to now (devices keep the same "minutes ago"). */
export function liveDevices(): IoTDeviceDto[] {
  const now = Date.now();
  for (const d of IOT_DEVICES) {
    const min = LAST_SEEN_MIN[d.deviceId];
    if (min !== undefined) d.lastSeenAt = isoMinutesAgo(min, now);
  }
  return IOT_DEVICES;
}

export function deviceById(deviceId: string | null | undefined): IoTDeviceDto | undefined {
  const id = (deviceId ?? '').trim().toLowerCase();
  return IOT_DEVICES.find((d) => d.deviceId.toLowerCase() === id);
}

/** Device types in use, sorted. */
export function deviceTypesInUse(): string[] {
  return [...new Set(IOT_DEVICES.map((d) => d.deviceType))].sort();
}
