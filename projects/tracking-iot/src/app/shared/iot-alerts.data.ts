/**
 * Static demo IoT alerts (what /api/iot-alerts returned). Device alerts point at demo devices; geofence alerts point at
 * alert rule ids (AR-...). Read by Device Configuration (open alerts of a device).
 */
import { mockOnly } from 'shared-ui';
import { assetByRef, siteById } from './master-data.data';
import { isoMinutesAgo } from './tracking-api';
import { deviceById } from '../device-management/iot-devices.data';

/** An IoT alert record. */
export interface IoTAlertDto {
  id: string;
  alertId: string;
  raisedAt: string;
  assetRegistrationId: string | null;
  assetName: string;
  deviceId: string | null;
  siteId: string | null;
  siteName: string | null;
  eventType: string;
  severity: string;
  status: string | null;
  message: string | null;
  alertRuleId: string | null;
  acknowledgedBy: string | null;
  acknowledgedAt: string | null;
  resolvedBy: string | null;
  resolvedAt: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  clientId: string | null;
  tenantId: string | null;
}

type Row = [minutesAgo: number, deviceId: string | null, asset: string, eventType: string, severity: string, status: string, message: string, ruleId: string | null, owner: string | null];

const H = 60;
const D = 1440;

/** {A} = asset name (tag), {Z} = zone, {S} = site: filled from the device's asset in the shared sample register. */
const ROWS: Row[] = [
  [12, 'VIB-4001', '', 'Excessive Vibration', 'Critical', 'Open', 'Velocity RMS 8.4 mm/s on {A} (limit 7.1 mm/s). Check bearing and coupling alignment.', null, null],
  [26, 'TAG-0016', '', 'Low Battery', 'Warning', 'Open', '{A} tracker battery at 24%. Recharge within 24 h.', null, null],
  [41, 'TAG-0013', '', 'Restricted Zone Entry', 'Critical', 'In Progress', '{A} entered a restricted area in {Z} without a permit.', 'AR-0003', 'rohan.desai'],
  [55, 'TMP-3005', '', 'Late Heartbeat', 'Warning', 'Open', 'Enclosure sensor on {A} has not reported for 38 minutes (expected every 10).', null, null],
  [2 * H + 5, 'TAG-0012', '', 'Dwell Time Exceeded', 'Warning', 'Acknowledged', '{A} idle in {Z} for 42 min (limit 30 min).', 'AR-0002', 'isha.verma'],
  [3 * H + 20, 'TAG-0039', '', 'Dwell Time Exceeded', 'Warning', 'Acknowledged', '{A} waited 27 min at the dispatch apron in {Z}.', 'AR-0006', 'kabir.shah'],
  [5 * H, 'VIB-4005', '', 'Device Offline', 'Critical', 'Open', 'Vibration sensor on {A} offline for 9 h. Battery last reported 9%.', null, null],
  [6 * H + 30, 'TAG-0014', '', 'Low Battery', 'Warning', 'Open', '{A} tag battery at 22%.', null, null],
  [9 * H, 'VIB-4002', '', 'Vibration Above Baseline', 'Warning', 'Acknowledged', '{A} vibration 5.2 mm/s, 38% above its 30-day baseline.', null, 'isha.verma'],
  [14 * H, 'TAG-0032', '', 'Geofence Exit', 'Info', 'Resolved', '{A} left {S} by the main gate.', 'AR-0004', 'system'],
  [20 * H, 'EMT-5001', '', 'Energy Spike', 'Warning', 'Resolved', '{A} drew 52 kWh in 1 h (normal 31 kWh). Fault cleared.', null, 'isha.verma'],
  [D + 3 * H, 'TAG-0099', 'TAG-0099', 'Device Offline', 'Warning', 'Open', 'Spare asset tag at Central Warehouse has not been seen for 4 days.', null, null],
  [D + 7 * H, 'TMP-3001', '', 'High Temperature', 'Critical', 'Resolved', '{A} winding temperature reached 96 °C during peak load (limit 90 °C).', null, 'kabir.shah'],
  [D + 11 * H, 'TAG-0018', '', 'Geofence Breach', 'Warning', 'Resolved', '{A} entered a restricted zone in {S}.', 'AR-0005', 'rohan.desai'],
  [2 * D + 2 * H, 'TAG-0033', '', 'Geofence Entry', 'Info', 'Resolved', '{A} returned to {S}.', 'AR-0004', 'system'],
  [2 * D + 9 * H, 'VIB-4001', '', 'Vibration Above Baseline', 'Warning', 'Resolved', '{A} vibration 5.6 mm/s, trending up over 7 days.', null, 'isha.verma'],
  [3 * D + 4 * H, 'TMP-3004', '', 'High Temperature', 'Warning', 'Resolved', '{A} winding temperature 88 °C after a load changeover (limit 85 °C).', null, 'rohan.desai'],
  [3 * D + 15 * H, 'TAG-0012', '', 'Dwell Time Exceeded', 'Warning', 'Resolved', '{A} idle in {Z} for 35 min.', 'AR-0002', 'isha.verma'],
  [4 * D + 6 * H, 'GW-03', 'GW-03', 'Gateway Restart', 'Info', 'Resolved', 'Gateway GW-03 restarted after a power dip; back online in 3 min.', null, 'system'],
  [5 * D + 2 * H, 'TAG-0039', '', 'Geofence Dwell', 'Warning', 'Resolved', '{A} waited 27 min at the dispatch apron.', 'AR-0006', 'kabir.shah'],
  [6 * D + 8 * H, 'TMP-3002', '', 'High Temperature', 'Warning', 'Resolved', '{A} winding temperature 87 °C for 20 min. Cooling checked.', null, 'kabir.shah'],
  [8 * D + 1 * H, 'TAG-0013', '', 'Restricted Zone Entry', 'Critical', 'Resolved', '{A} entered the restricted area (authorised delivery).', 'AR-0003', 'rohan.desai'],
  [9 * D + 5 * H, 'EMT-5003', '', 'Generator Run Detected', 'Info', 'Resolved', '{A} ran 46 min during a grid outage.', null, 'system'],
  [11 * D + 3 * H, 'VIB-4003', '', 'Excessive Vibration', 'Critical', 'Resolved', '{A} 9.1 mm/s during heavy load. Mounting re-torqued.', null, 'isha.verma'],
  [13 * D + 9 * H, 'TAG-0032', '', 'Harsh Braking', 'Info', 'Resolved', '{A} harsh braking event in {Z}.', null, 'system'],
  [16 * D + 4 * H, 'TMP-3003', '', 'High Temperature', 'Warning', 'Resolved', '{A} supply temperature 13.4 °C (limit 12 °C).', null, 'isha.verma'],
  [19 * D + 6 * H, 'TAG-0017', '', 'Low Battery', 'Warning', 'Resolved', '{A} tag battery replaced at 15%.', null, 'rohan.desai'],
  [23 * D + 2 * H, 'TAG-0033', '', 'Geofence Exit', 'Info', 'Resolved', '{A} left {S}.', 'AR-0004', 'system'],
  [26 * D + 7 * H, 'VIB-4005', '', 'Vibration Above Baseline', 'Warning', 'Resolved', '{A} vibration 4.9 mm/s.', null, 'rohan.desai'],
  [29 * D + 10 * H, 'TMP-3001', '', 'High Temperature', 'Critical', 'Resolved', '{A} winding temperature 93 °C for 25 min.', null, 'kabir.shah'],
  [34 * D, 'TAG-0039', '', 'Dwell Time Exceeded', 'Warning', 'Resolved', '{A} idle at loading for 41 min.', null, 'kabir.shah'],
  [41 * D, 'TAG-0031', '', 'Dwell Time Exceeded', 'Info', 'Resolved', '{A} parked outside the charging bay for 2 h.', null, 'system'],
];

function build(r: Row, i: number): IoTAlertDto {
  const [min, deviceId, assetRef, eventType, severity, status, message, ruleId, owner] = r;
  const dev = deviceById(deviceId);
  const asset = assetByRef(dev?.assetRegistrationId ?? assetRef);
  const site = siteById(dev?.siteId ?? asset?.siteId);
  const raised = isoMinutesAgo(min);
  const acked = status !== 'Open';
  const resolved = status === 'Resolved';
  return {
    id: `6620e5f4c3d6a7${String(i + 1).padStart(10, '0')}`,
    alertId: `ALT-${String(1240 - i).padStart(6, '0')}`,
    raisedAt: raised,
    assetRegistrationId: asset?.regId ?? null,
    assetName: asset?.name ?? dev?.deviceName ?? assetRef,
    deviceId,
    siteId: site?.id ?? null,
    siteName: site?.name ?? null,
    eventType,
    severity,
    status,
    message: message.replace('{A}', asset ? `${asset.name} (${asset.tag})` : (dev?.deviceName ?? assetRef)).replace('{Z}', asset?.zone ?? '').replace('{S}', site?.name ?? ''),
    alertRuleId: ruleId,
    acknowledgedBy: acked ? owner : null,
    acknowledgedAt: acked ? isoMinutesAgo(min - Math.min(8, min / 3)) : null,
    resolvedBy: resolved ? owner : null,
    resolvedAt: resolved ? isoMinutesAgo(min - Math.min(95, min / 2)) : null,
    createdBy: 'system',
    createdAt: raised,
    updatedBy: acked ? owner : null,
    updatedAt: acked ? isoMinutesAgo(min - Math.min(8, min / 3)) : null,
    clientId: 'demo-client',
    tenantId: 'demo-tenant',
  };
}

/** The in-memory alerts, most recently raised first. */
export const IOT_ALERTS: IoTAlertDto[] = mockOnly(() => ROWS.map(build), []);
