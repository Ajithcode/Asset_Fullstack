/**
 * Backend service URLs. Each microservice runs on its own port and each frontend API call uses the URL of the
 * service it talks to. Every service checks the sign-in token and the caller's role permissions itself.
 */
const HOST = 'http://localhost';

/**
 * Per-site runtime config (public/config.json, loaded before the app starts, see src/app/runtime-config): dataMode,
 * apiBaseUrl and authMode come from it. Without apiBaseUrl every service keeps its default localhost port below.
 */
const rc = (globalThis as { __A360_CONFIG__?: { dataMode?: string; apiBaseUrl?: string; authMode?: string } }).__A360_CONFIG__ ?? {};
const gateway = typeof rc.apiBaseUrl === 'string' && rc.apiBaseUrl.trim() ? rc.apiBaseUrl.trim().replace(/\/+$/, '') + '/' : '';
/** Service URL: the configured gateway for every service, or the service's own local port. */
const svc = (port: number) => gateway || `${HOST}:${port}/`;

export const environment = {
  production: false,
  /** 'mock' = the shared sample dataset (sales demo); 'api' = backend data only, empty states, no mock fallback. */
  dataMode: (rc.dataMode === 'api' ? 'api' : 'mock') as 'mock' | 'api',
  /** 'backend' = the app's own sign-in; 'overlay' = a site-specific sign-in on top (config.json). */
  authMode: (rc.authMode === 'overlay' ? 'overlay' : 'backend') as 'overlay' | 'backend',
  apiUrl: svc(5039),
  reportsApiUrl: svc(5480),

  // UserAccount service: sign-in through the gateway (5296); its own port 5018 is not published by docker-compose.local.yml
  authApiUrl: svc(5296),
  userAccountApiUrl: svc(5296),
  usersApiUrl: svc(5296),
  // Media service (5300): file uploads
  mediaApiUrl: svc(5300),
  // Asset service (5401)
  assetApiUrl: svc(5401),
  assetRegistrationApiUrl: svc(5401),
  // Master-data dropdowns (api/master-data/...) are served by Master Data (5500), not the Asset service
  assetMasterDataApiUrl: svc(5500),
  assetDashboardApiUrl: svc(5401),
  // Inspection service (5410)
  inspectionApiUrl: svc(5410),
  // EventLog service: only reached through the gateway (5296)
  eventLogApiUrl: svc(5296),
  // Maintenance service (5430)
  maintenanceApiUrl: svc(5430),
  // WIP / Operations service (5440)
  wipApiUrl: svc(5440),
  // Workflows service (5450)
  workflowsApiUrl: svc(5450),
  // Administration (5460) / Master Data (5500)
  administrationApiUrl: svc(5460),
  masterDataApiUrl: svc(5500),
  // Dashboard service (5470)
  dashboardApiUrl: svc(5470),
  // Report Analytics service (5480)
  reportAnalyticsApiUrl: svc(5480),
  // Tracking & IoT service (5490)
  trackingApiUrl: svc(5490),
  // Shared Platform service (5540): workflow, checklist, calendar … engines
  sharedPlatformApiUrl: svc(5540),
  // Notifications service (5530): the signed-in user's inbox (header bell) and notification rules. The gateway has no
  // /api/notifications route; it reaches this service only through /notifications-api/{**} (prefix removed), so use that.
  notificationsApiUrl: gateway ? `${gateway}notifications-api/` : `${HOST}:5530/`,
  // Movement & Custody service (5510)
  movementCustodyApiUrl: svc(5510),
  // Inventory service (5550)
  inventoryApiUrl: svc(5550),
  // Contracts & ERP service (5520): asset contracts, cost centers, asset financials, ERP outbox
  contractsApiUrl: svc(5520),
  // Financial service (5560): the Financial registers, key figures, reports and schedules
  financialApiUrl: svc(5560),
  // Audit & Compliance service (5570)
  auditComplianceApiUrl: svc(5570),
  // Project / site-hierarchy endpoints: gateway
  projectApiUrl: svc(5296),

  supportEmail: 'support@assets360.com',
  clientId: 'CLT-1001',
  tenantId: 'TENANT-DEFAULT'
};
