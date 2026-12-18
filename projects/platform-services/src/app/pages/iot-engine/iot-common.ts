// Shared bits of the IoT Engine pages. The tab bar component is the one used by the Reporting Engine pages.
export { SpsEngineTabs } from '../reporting-engine/reporting-common';
export type { EngineTab } from '../reporting-engine/reporting-common';

export const IOT_CRUMBS = [
  { label: 'Shared Platform Services', link: '/platform-services' },
  { label: 'IoT Engine', link: '/platform-services/iot-engine' }
];

export const IOT_ROUTES = {
  deviceIntegration: '/platform-services/iot-engine/device-integration',
  dataProcessing: '/platform-services/iot-engine/data-processing',
  eventManagement: '/platform-services/iot-engine/event-management'
};

export const SITES = ['Main Plant', 'Warehouse', 'Site A', 'Site B', 'Yard', 'Workshop'];
