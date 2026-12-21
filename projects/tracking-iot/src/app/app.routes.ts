import { Routes } from '@angular/router';
import { ModulePlaceholder } from 'shared-ui';

// Mounted by the shell at /tracking-iot; paths match the Tracking & IoT menu in the shell's sidebar.
// /tracking-iot/locating-classic (the previous floor-plan Locating remote) is routed by the shell.
export const routes: Routes = [
  { path: '', component: ModulePlaceholder, data: { title: 'Tracking & IoT' } },
  { path: 'analytics-insights', loadComponent: () => import('./analytics-insights/analytics-insights').then((m) => m.AnalyticsInsights) },
  // Tag IDs was merged into Tag Management; the old link opens its Tag IDs tab
  { path: 'tag-ids', loadComponent: () => import('./tag-management/tag-management').then((m) => m.TagManagement), data: { view: 'ids' } },
  { path: 'firmware-connectivity', loadComponent: () => import('./firmware-connectivity/firmware-connectivity').then((m) => m.FirmwareConnectivity) },
  { path: 'geofence-alerts', loadComponent: () => import('./geofence-alerts/geofence-alerts').then((m) => m.GeofenceAlerts) },
  { path: 'device-configuration', loadComponent: () => import('./device-configuration/device-configuration').then((m) => m.DeviceConfiguration) },
  { path: 'device-health', loadComponent: () => import('./device-health/device-health').then((m) => m.DeviceHealth) },
  { path: 'device-maintenance', loadComponent: () => import('./device-maintenance/device-maintenance').then((m) => m.DeviceMaintenance) },
  { path: 'device-type-model', loadComponent: () => import('./device-type-model/device-type-model').then((m) => m.DeviceTypeModel) },
  { path: 'device-replacement', loadComponent: () => import('./device-replacement/device-replacement').then((m) => m.DeviceReplacement) },
  { path: 'real-time-location', loadComponent: () => import('./real-time-location/real-time-location').then((m) => m.RealTimeLocation) },
  { path: 'tag-management', loadComponent: () => import('./tag-management/tag-management').then((m) => m.TagManagement) },
  { path: 'device-management', loadComponent: () => import('./device-management/device-management').then((m) => m.DeviceManagement) },
  { path: 'gateways', component: ModulePlaceholder, data: { title: 'Gateways' } },
  { path: 'sensor-management', loadComponent: () => import('./sensor-management/sensor-management').then((m) => m.SensorManagement) },
  { path: 'tracking-telemetry', loadComponent: () => import('./tracking-telemetry/tracking-telemetry').then((m) => m.TrackingTelemetry) }
];
