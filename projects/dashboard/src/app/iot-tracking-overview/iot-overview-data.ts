/**
 * Types, display config (colours, series) and helpers for the IoT & Tracking Overview.
 * Figures come from GET {dashboardApiUrl}api/dashboards/iot-tracking-overview (services/dashboard/iot-tracking-api.ts); nothing here is data.
 */

export type DeviceStatus = 'Online' | 'Idle' | 'Offline' | 'Unknown';
export type HealthBand = 'Healthy' | 'Warning' | 'Critical' | 'Unknown';
export type Severity = 'Critical' | 'Warning' | 'Info';
export type AlertStatus = 'Open' | 'Acknowledged' | 'In Progress' | 'Resolved';
export type EventSeries = 'telemetry' | 'location' | 'geofence' | 'alerts';

/** A connected asset on the map, from the overview's locations.assets. */
export interface MapAsset {
  /** Asset registration id (the record id when the asset has none). */
  id: string;
  tag: string;
  name: string;
  type: string;
  site: string;
  /** Network state of the asset's device or tag. */
  status: DeviceStatus;
  lat: number | null;
  lng: number | null;
  lastSeen: string | null;
  /** An unresolved alert was raised in the period. */
  hasAlert: boolean;
}

export interface EventDay {
  date: string;
  telemetry: number;
  location: number;
  geofence: number;
  alerts: number;
}

export const STATUSES: DeviceStatus[] = ['Online', 'Idle', 'Offline', 'Unknown'];
export const STATUS_COLORS: Record<DeviceStatus, string> = { Online: '#16a34a', Idle: '#2563eb', Offline: '#dc2626', Unknown: '#cbd5e1' };
export const HEALTH_COLORS: Record<HealthBand, string> = { Healthy: '#16a34a', Warning: '#f5b324', Critical: '#dc2626', Unknown: '#cbd5e1' };
export const SERIES: { key: EventSeries; label: string; color: string }[] = [
  { key: 'telemetry', label: 'Telemetry Data', color: '#2563eb' },
  { key: 'location', label: 'Location Updates', color: '#16a34a' },
  { key: 'geofence', label: 'Geofence Events', color: '#f5b324' },
  { key: 'alerts', label: 'Alerts', color: '#dc2626' },
];
export function healthBand(h: number | null): HealthBand {
  return h === null ? 'Unknown' : h >= 70 ? 'Healthy' : h >= 40 ? 'Warning' : 'Critical';
}

/** The DeviceStatus of an API state name ("online" → Online); anything else is Unknown. */
export function deviceStatus(state: string | null | undefined): DeviceStatus {
  return STATUSES.find((s) => s.toLowerCase() === (state ?? '').toLowerCase()) ?? 'Unknown';
}
