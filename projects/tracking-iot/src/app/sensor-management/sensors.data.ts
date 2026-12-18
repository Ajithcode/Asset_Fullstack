/**
 * Static demo sensors (what /api/sensors returned). Each sensor is a channel of a demo IoT device and is mapped to the
 * device's asset; telemetry readings for these sensor ids are generated in shared/telemetry-readings.data.ts.
 */
import { mockOnly } from 'shared-ui';
import { assetByRef, siteById } from '../shared/master-data.data';
import { isoDaysAgo, isoUtcDay } from '../shared/tracking-api';
import { deviceById } from '../device-management/iot-devices.data';
import type { SensorDto, SensorFormOptionsDto, SensorTypeOptionDto } from './sensor-api.service';

export const SENSOR_TYPES: SensorTypeOptionDto[] = [
  { sensorType: 'Temperature Probe', idPrefix: 'SEN-T', measuredParameter: 'Temperature', unit: '°C', makeModel: 'Milesight EM300-TH', measuringRange: '-40 to 85 °C', accuracy: '±0.3 °C', description: 'Air and product temperature in rooms, enclosures and cold chain.', custom: false, id: null },
  { sensorType: 'Humidity Sensor', idPrefix: 'SEN-H', measuredParameter: 'Humidity', unit: '%RH', makeModel: 'Milesight EM300-TH', measuringRange: '0 to 100 %RH', accuracy: '±3 %RH', description: 'Relative humidity of rooms and storage areas.', custom: false, id: null },
  { sensorType: 'Vibration Sensor', idPrefix: 'SEN-V', measuredParameter: 'Vibration', unit: 'mm/s', makeModel: 'Advantech WISE-2410', measuringRange: '0 to 50 mm/s RMS', accuracy: '±5 %', description: 'Velocity RMS on motors, pumps, compressors and spindles.', custom: false, id: null },
  { sensorType: 'Energy Meter', idPrefix: 'SEN-E', measuredParameter: 'Energy', unit: 'kWh', makeModel: 'Eastron SDM630-LoRa', measuringRange: '0 to 999,999 kWh', accuracy: 'Class 1', description: 'Active energy of feeders, machines and generators.', custom: false, id: null },
  { sensorType: 'Current Transformer', idPrefix: 'SEN-C', measuredParameter: 'Current', unit: 'A', makeModel: 'Eastron ESCT-T24', measuringRange: '0 to 250 A', accuracy: '±1 %', description: 'Phase current of motors and feeders.', custom: false, id: null },
];

export const MEASUREMENT_POINTS: Record<string, string[]> = {
  'Temperature Probe': ['Winding', 'Return air', 'Supply air', 'Product core', 'Supply water', 'Enclosure', 'Bearing housing', 'Load compartment'],
  'Humidity Sensor': ['Room ambient', 'Door zone', 'Enclosure'],
  'Vibration Sensor': ['Motor drive end', 'Motor non-drive end', 'Pump bearing', 'Spindle housing', 'Gearbox'],
  'Energy Meter': ['Main incomer', 'Machine feeder', 'Generator output'],
  'Current Transformer': ['Phase L1', 'Phase L2', 'Phase L3'],
};

export const SENSOR_FORM_OPTIONS: SensorFormOptionsDto = {
  sensorTypes: SENSOR_TYPES,
  samplingIntervals: [
    { seconds: 10, label: '10 seconds' }, { seconds: 30, label: '30 seconds' }, { seconds: 60, label: '1 minute' }, { seconds: 300, label: '5 minutes' },
    { seconds: 600, label: '10 minutes' }, { seconds: 900, label: '15 minutes' }, { seconds: 3600, label: '1 hour' },
  ],
  measurementPointsBySensorType: MEASUREMENT_POINTS,
  statuses: ['Active', 'Attention', 'Offline', 'Inactive'],
};

type Row = [num: number, type: string, name: string, deviceId: string, channel: number, interval: number, low: number | null, high: number | null, point: string, reading: number | null, calDays: number, status: string];

const ROWS: Row[] = [
  [80211, 'Temperature Probe', '', 'TMP-3001', 1, 300, null, 90, 'Winding', 71.4, 64, 'Active'],
  [80212, 'Humidity Sensor', '', 'TMP-3001', 2, 300, null, 90, 'Enclosure', 58.5, 64, 'Active'],
  [80214, 'Temperature Probe', '', 'TMP-3002', 1, 300, null, 90, 'Winding', 66.9, 12, 'Active'],
  [80215, 'Humidity Sensor', '', 'TMP-3002', 2, 300, null, 90, 'Enclosure', 61.2, 12, 'Active'],
  [80221, 'Temperature Probe', '', 'TMP-3003', 1, 300, 4, 12, 'Supply water', 7.3, -6, 'Active'],
  [80222, 'Humidity Sensor', '', 'TMP-3003', 2, 600, null, 85, 'Room ambient', 64.8, -6, 'Active'],
  [80231, 'Temperature Probe', '', 'TMP-3004', 1, 300, null, 85, 'Winding', 62.7, 140, 'Active'],
  [80241, 'Temperature Probe', '', 'TMP-3005', 1, 600, null, 55, 'Enclosure', 41.6, 22, 'Attention'],
  [40311, 'Vibration Sensor', '', 'VIB-4001', 1, 600, null, 7.1, 'Pump bearing', 8.4, 48, 'Attention'],
  [40312, 'Temperature Probe', '', 'VIB-4001', 2, 600, null, 80, 'Bearing housing', 61.2, 48, 'Active'],
  [40321, 'Vibration Sensor', '', 'VIB-4002', 1, 600, null, 7.1, 'Motor drive end', 5.2, 110, 'Active'],
  [40331, 'Vibration Sensor', '', 'VIB-4003', 1, 300, null, 7.1, 'Motor drive end', 2.4, 200, 'Active'],
  [40341, 'Vibration Sensor', '', 'VIB-4004', 1, 600, null, 7.1, 'Motor non-drive end', 3.1, 75, 'Active'],
  [40351, 'Vibration Sensor', '', 'VIB-4005', 1, 600, null, 7.1, 'Motor drive end', null, -15, 'Offline'],
  [40361, 'Vibration Sensor', '', 'VIB-4006', 1, 600, null, 7.1, 'Pump bearing', 2.8, 160, 'Active'],
  [60411, 'Energy Meter', '', 'EMT-5001', 1, 900, null, 45, 'Machine feeder', 31.6, 300, 'Active'],
  [60412, 'Current Transformer', '', 'EMT-5001', 2, 60, null, 120, 'Phase L1', 86, 300, 'Active'],
  [60421, 'Energy Meter', '', 'EMT-5002', 1, 900, null, 60, 'Machine feeder', 38.2, 280, 'Active'],
  [60431, 'Energy Meter', '', 'EMT-5003', 1, 900, null, null, 'Main incomer', 0, 240, 'Inactive'],
];

export const SENSORS: SensorDto[] = mockOnly(() => ROWS.map(([num, type, _name, deviceId, channel, interval, low, high, point, reading, calDays, status], i) => {
  const t = SENSOR_TYPES.find((x) => x.sensorType === type)!;
  const d = deviceById(deviceId);
  const a = assetByRef(d?.assetRegistrationId);
  const site = siteById(d?.siteId);
  return {
    id: `6640a7b6e5f8c9${String(i + 1).padStart(10, '0')}`,
    sensorId: `${t.idPrefix}-${num}`,
    sensorNumber: String(num),
    serialNumber: `${t.idPrefix.replace('SEN-', 'S')}${(num * 7919).toString(16).toUpperCase()}`,
    name: `${a?.name ?? d?.deviceName ?? ''} ${point.toLowerCase()} ${t.measuredParameter.toLowerCase()}`,
    sensorType: type,
    measuredParameter: t.measuredParameter,
    unit: t.unit,
    deviceId,
    deviceModel: d?.model ?? null,
    channel,
    samplingIntervalSeconds: interval,
    lowAlarm: low,
    highAlarm: high,
    siteId: site?.id ?? null,
    siteName: site?.name ?? null,
    assetRegistrationId: a?.regId ?? null,
    assetCode: a?.tag ?? null,
    assetName: a?.name ?? null,
    measurementPoint: point,
    liveReading: reading,
    calibrationDueDate: isoUtcDay(calDays),
    status,
    createdBy: 'priya.raman',
    createdAt: d?.createdAt ?? isoDaysAgo(200),
    updatedBy: i % 3 === 0 ? 'kavya.nair' : null,
    updatedAt: i % 3 === 0 ? isoDaysAgo(20 + i) : null,
  };
}), []);
