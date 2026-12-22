import { Routes } from '@angular/router';
import { Dashboard } from './dashboard/dashboard';

// Mounted by the shell at /dashboard; paths match the Dashboard menu in the shell's sidebar
export const routes: Routes = [
  // IoT & Tracking Overview is the dashboard's landing page (after login and from any /dashboard link)
  { path: '', redirectTo: 'iot-tracking-overview', pathMatch: 'full' },
  // previous widget dashboard, kept reachable
  { path: 'widgets', component: Dashboard },
  { path: 'executive-dashboard', loadComponent: () => import('./overviews/executive/executive').then((m) => m.ExecutiveDashboard), title: 'Executive Dashboard' },
  { path: 'role-based-dashboard', loadComponent: () => import('./overviews/role-based/role-based').then((m) => m.RoleBasedDashboard), title: 'Role-based Dashboard' },
  { path: 'asset-overview', loadComponent: () => import('./asset-overview/asset-overview').then((m) => m.AssetOverview) },
  { path: 'maintenance-overview', loadComponent: () => import('./overviews/maintenance-overview/maintenance-overview').then((m) => m.MaintenanceOverviewDashboard), title: 'Maintenance Overview' },
  { path: 'inspection-overview', loadComponent: () => import('./overviews/inspection-overview/inspection-overview').then((m) => m.InspectionOverviewDashboard), title: 'Inspection Overview' },
  { path: 'wip-operations-overview', loadComponent: () => import('./overviews/wip-operations-overview/wip-operations-overview').then((m) => m.WipOperationsOverviewDashboard), title: 'WIP / Operations Overview' },
  { path: 'compliance-overview', loadComponent: () => import('./overviews/compliance-overview/compliance-overview').then((m) => m.ComplianceOverviewDashboard), title: 'Compliance Overview' },
  { path: 'financial-overview', loadComponent: () => import('./overviews/financial-overview/financial-overview').then((m) => m.FinancialOverviewDashboard), title: 'Financial Overview' },
  { path: 'iot-tracking-overview', loadComponent: () => import('./iot-tracking-overview/iot-tracking-overview').then((m) => m.IotTrackingOverview) },
  { path: 'alerts-notifications', loadComponent: () => import('./overviews/alerts-notifications/alerts-notifications').then((m) => m.AlertsNotificationsDashboard), title: 'Alerts & Notifications' },
  { path: 'kpis-insights', loadComponent: () => import('./overviews/kpis-insights/kpis-insights').then((m) => m.KpisInsightsDashboard), title: 'KPIs & Insights' },
  { path: 'reports', loadComponent: () => import('./report/report').then((m) => m.Report) },
  { path: 'my-tasks-approvals', loadComponent: () => import('./overviews/my-tasks-approvals/my-tasks-approvals').then((m) => m.MyTasksApprovalsDashboard), title: 'My Tasks / Approvals' },
];
