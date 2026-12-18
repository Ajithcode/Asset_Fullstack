import { Route, Routes } from '@angular/router';
import { ModulePlaceholder, PLATFORM_SERVICES_MENU } from 'shared-ui';

// Screen for each menu path ('<engine>/<sub page>'); a path without one shows the placeholder.
const PAGES: Record<string, Route['loadComponent']> = {
  'workflow-engine/workflow-builder': () => import('./pages/workflow-engine/workflow-builder/workflow-builder').then((m) => m.WorkflowBuilderPage),
  'workflow-engine/approvals': () => import('./pages/workflow-engine/approvals/approvals').then((m) => m.ApprovalsPage),
  'workflow-engine/tasks-instances': () => import('./pages/workflow-engine/tasks-instances/tasks-instances').then((m) => m.TasksInstancesPage),
  'workflow-engine/sla-escalation': () => import('./pages/workflow-engine/sla-escalation/sla-escalation').then((m) => m.SlaEscalationPage),
  'checklist-engine/templates': () => import('./pages/checklist-engine/templates/templates').then((m) => m.ChecklistTemplatesPage),
  'checklist-engine/checklist-items': () => import('./pages/checklist-engine/checklist-items/checklist-items').then((m) => m.ChecklistItemsPage),
  'checklist-engine/reusable-across-modules': () => import('./pages/checklist-engine/reusable-across-modules/reusable-across-modules').then((m) => m.ReusableAcrossModulesPage),
  'notification-engine/channels': () => import('./pages/notification-engine/channels/channels').then((m) => m.ChannelsPage),
  'notification-engine/templates': () => import('./pages/notification-engine/templates/templates').then((m) => m.NotificationTemplatesPage),
  'notification-engine/event-based': () => import('./pages/notification-engine/event-based/event-based').then((m) => m.EventBasedPage),
  'notification-engine/escalation': () => import('./pages/notification-engine/escalation/escalation').then((m) => m.EscalationPage),
  'issue-exception-engine/incidents': () => import('./pages/issue-exception-engine/incidents/incidents').then((m) => m.IncidentsPage),
  'issue-exception-engine/investigation': () => import('./pages/issue-exception-engine/investigation/investigation').then((m) => m.InvestigationPage),
  'issue-exception-engine/root-cause': () => import('./pages/issue-exception-engine/root-cause/root-cause').then((m) => m.RootCausePage),
  'issue-exception-engine/capa': () => import('./pages/issue-exception-engine/capa/capa').then((m) => m.CapaPage),
  'issue-exception-engine/closure': () => import('./pages/issue-exception-engine/closure/closure').then((m) => m.ClosurePage),
  'sla-engine/sla-definition': () => import('./pages/sla-engine/sla-definition/sla-definition').then((m) => m.SlaDefinitionPage),
  'sla-engine/monitoring': () => import('./pages/sla-engine/monitoring/monitoring').then((m) => m.MonitoringPage),
  'sla-engine/breach-alerts': () => import('./pages/sla-engine/breach-alerts/breach-alerts').then((m) => m.BreachAlertsPage),
  'sla-engine/reporting': () => import('./pages/sla-engine/reporting/reporting').then((m) => m.ReportingPage),
  'calendar-engine/working-calendar': () => import('./pages/calendar-engine/working-calendar/working-calendar').then((m) => m.WorkingCalendarPage),
  'calendar-engine/holiday-calendar': () => import('./pages/calendar-engine/holiday-calendar/holiday-calendar').then((m) => m.HolidayCalendarPage),
  'numbering-engine/auto-numbering': () => import('./pages/numbering-engine/auto-numbering/auto-numbering').then((m) => m.AutoNumberingPage),
  'numbering-engine/configurable-format': () => import('./pages/numbering-engine/configurable-format/configurable-format').then((m) => m.ConfigurableFormatPage),
  'numbering-engine/all-modules': () => import('./pages/numbering-engine/all-modules/all-modules').then((m) => m.AllModulesPage),
  'document-engine/document-storage': () => import('./pages/document-engine/document-storage/document-storage').then((m) => m.DocumentStoragePage),
  'document-engine/version-control': () => import('./pages/document-engine/version-control/version-control').then((m) => m.VersionControlPage),
  'document-engine/access-control': () => import('./pages/document-engine/access-control/access-control').then((m) => m.AccessControlPage),
  'document-engine/link-to-records': () => import('./pages/document-engine/link-to-records/link-to-records').then((m) => m.LinkToRecordsPage),
  'signature-engine/digital-signature': () => import('./pages/signature-engine/digital-signature/digital-signature').then((m) => m.DigitalSignaturePage),
  'signature-engine/stamp': () => import('./pages/signature-engine/stamp/stamp').then((m) => m.StampPage),
  'signature-engine/approval': () => import('./pages/signature-engine/approval/approval').then((m) => m.ApprovalPage),
  'reporting-engine/standard-custom': () => import('./pages/reporting-engine/standard-custom/standard-custom').then((m) => m.StandardCustomPage),
  'reporting-engine/dashboards': () => import('./pages/reporting-engine/dashboards/dashboards').then((m) => m.DashboardsPage),
  'reporting-engine/export-api': () => import('./pages/reporting-engine/export-api/export-api').then((m) => m.ExportApiPage),
  'iot-engine/device-integration': () => import('./pages/iot-engine/device-integration/device-integration').then((m) => m.DeviceIntegrationPage),
  'iot-engine/data-processing': () => import('./pages/iot-engine/data-processing/data-processing').then((m) => m.DataProcessingPage),
  'iot-engine/event-management': () => import('./pages/iot-engine/event-management/event-management').then((m) => m.EventManagementPage),
  'rbac-security/users': () => import('./pages/rbac-security/users/users').then((m) => m.UsersPage),
  'rbac-security/roles-permissions': () => import('./pages/rbac-security/roles-permissions/roles-permissions').then((m) => m.RolesPermissionsPage),
  'rbac-security/module-access': () => import('./pages/rbac-security/module-access/module-access').then((m) => m.ModuleAccessPage),
  'rbac-security/audit-log': () => import('./pages/rbac-security/audit-log/audit-log').then((m) => m.AuditLogPage),
  'integration-engine/apis': () => import('./pages/integration-engine/apis/apis').then((m) => m.ApisPage),
  'integration-engine/erp-integration': () => import('./pages/integration-engine/erp-integration/erp-integration').then((m) => m.ErpIntegrationPage),
  'integration-engine/third-party-systems': () => import('./pages/integration-engine/third-party-systems/third-party-systems').then((m) => m.ThirdPartySystemsPage),
  'integration-engine/data-sync': () => import('./pages/integration-engine/data-sync/data-sync').then((m) => m.DataSyncPage),
};

function page(path: string, title: string): Route {
  const slug = path.split('/').pop()!;
  const load = PAGES[path];
  return load ? { path: slug, loadComponent: load, title } : { path: slug, component: ModulePlaceholder, data: { title } };
}

// Mounted by the shell at /platform-services; paths match PLATFORM_SERVICES_MENU in shared-ui, which the shell's sidebar is built from.
// Each engine opens its first sub page on the bare path.
export const routes: Routes = [
  { path: '', redirectTo: PLATFORM_SERVICES_MENU[0].slug, pathMatch: 'full' },
  ...PLATFORM_SERVICES_MENU.map((m): Route =>
    m.children?.length
      ? {
          path: m.slug,
          children: [
            { path: '', redirectTo: m.children[0].slug, pathMatch: 'full' },
            ...m.children.map((c) => page(`${m.slug}/${c.slug}`, `${m.label} – ${c.label}`))
          ]
        }
      : page(m.slug, m.label)
  )
];
