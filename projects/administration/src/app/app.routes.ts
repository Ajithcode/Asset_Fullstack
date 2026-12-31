import { Routes } from '@angular/router';
import { ADMINISTRATION_MENU, MAPS_FLOOR_PLANS_TABS } from 'shared-ui';

const MAPS_FLOOR_PLANS = ADMINISTRATION_MENU.find((m) => m.slug === 'maps-floor-plans')!;

// Mounted by the shell at /administration; paths match ADMINISTRATION_MENU in shared-ui, which the shell's
// sidebar is built from. There is no landing page: the bare path redirects to the first module.
export const routes: Routes = [
  { path: '', redirectTo: 'organization', pathMatch: 'full' },
  {
    path: 'organization',
    loadComponent: () => import('./organization/organization').then((m) => m.OrganizationPage)
  },
  {
    path: 'user-management',
    loadComponent: () => import('./user-management/user-management').then((m) => m.UserManagementPage)
  },
  {
    path: 'role-access-control',
    loadComponent: () => import('./role-access-control/role-access-control').then((m) => m.RoleAccessControlPage)
  },
  {
    path: 'module-access',
    loadComponent: () => import('./module-access/module-access').then((m) => m.ModuleAccessPage)
  },
  {
    path: 'workflow-builder',
    loadComponent: () => import('./workflow-builder/workflow-builder').then((m) => m.WorkflowBuilderPage)
  },
  {
    path: 'notification-templates',
    loadComponent: () => import('./notification-templates/notification-templates').then((m) => m.NotificationTemplatesPage)
  },
  {
    path: 'notification-rules',
    loadComponent: () => import('./notification-rules/notification-rules').then((m) => m.NotificationRulesPage)
  },
  {
    path: 'numbering-sequence',
    loadComponent: () => import('./numbering-sequence/numbering-sequence').then((m) => m.NumberingSequencePage)
  },
  {
    path: 'checklist-templates',
    loadComponent: () => import('./checklist-templates/checklist-templates').then((m) => m.ChecklistTemplatesPage)
  },
  {
    path: 'custody-policies',
    loadComponent: () => import('./custody-policies/custody-policies').then((m) => m.CustodyPoliciesPage)
  },
  {
    path: 'system-configuration',
    loadComponent: () => import('./system-configuration/system-configuration').then((m) => m.SystemConfigurationPage)
  },
  {
    path: 'integration-api',
    loadComponent: () => import('./integration-api/integration-api').then((m) => m.IntegrationApiPage)
  },
  {
    path: 'data-import-export',
    loadComponent: () => import('./data-import-export/data-import-export').then((m) => m.DataImportExportPage)
  },
  {
    path: 'system-audit-log',
    loadComponent: () => import('./system-audit-log/system-audit-log').then((m) => m.SystemAuditLogPage)
  },
  {
    // Maps & Floor Plans: one page, the sub page slug (sidebar child) picks its tab
    path: MAPS_FLOOR_PLANS.slug,
    children: [
      { path: '', redirectTo: MAPS_FLOOR_PLANS_TABS[0].slug, pathMatch: 'full' },
      { path: ':tab', loadComponent: () => import('./mapsandfloorplan/mapsandfloorplan').then((m) => m.Mapsandfloorplan) }
    ]
  }
];
