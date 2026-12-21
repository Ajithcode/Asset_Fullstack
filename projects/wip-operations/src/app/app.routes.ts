import { Routes } from '@angular/router';

// Mounted by the shell at /wip-operations; paths match the WIP / Operations menu in the shell's sidebar
export const routes: Routes = [
  { path: '', redirectTo: 'job-templates', pathMatch: 'full' },
  // Opens one template; ?code=JT-00042 picks which
  { path: 'job-templates', loadComponent: () => import('./job-templates/job-templates').then((m) => m.JobTemplates) },
  // Opens one job order; ?code=JO-2026-00438 picks which
  { path: 'job-orders', loadComponent: () => import('./job-orders/job-orders').then((m) => m.JobOrders) },
  // New operational screens (WIP review §5–7)
  { path: 'job-execution', loadComponent: () => import('./operator-console/operator-console').then((m) => m.OperatorConsole) },
  { path: 'wip-items', loadComponent: () => import('./wip-item-register/wip-item-register').then((m) => m.WipItemRegister) },
  { path: 'live-tracking', loadComponent: () => import('./live-wip-tracking/live-wip-tracking').then((m) => m.LiveWipTracking) },
  { path: 'job-planning', loadComponent: () => import('./job-planning/job-planning').then((m) => m.JobPlanning) },
  { path: 'queue-aging', loadComponent: () => import('./wip-queue-aging/wip-queue-aging').then((m) => m.WipQueueAging) },
  { path: 'material-requirements', loadComponent: () => import('./material-requirements/material-requirements').then((m) => m.MaterialRequirements) },
  { path: 'quality-gate', loadComponent: () => import('./quality-gate/quality-gate').then((m) => m.QualityGate) },
  { path: 'job-costing', loadComponent: () => import('./job-costing/job-costing').then((m) => m.JobCosting) },
  { path: 'process-master', redirectTo: 'process-master/details', pathMatch: 'full' },
  { path: 'process-master/details', loadComponent: () => import('./process-master/process-master').then((m) => m.ProcessMaster) },
  // ?process=PRC-003 picks which process's stages to show
  { path: 'process-master/routing', loadComponent: () => import('./process-stage-routing/process-stage-routing').then((m) => m.ProcessStageRouting) },
  { path: 'process-routing', redirectTo: 'process-master/routing', pathMatch: 'full' },
  { path: 'traceability', loadComponent: () => import('./traceability/traceability').then((m) => m.Traceability) },
  { path: 'alerts-notifications', loadComponent: () => import('./alert-notification/alert-notification').then((m) => m.AlertNotification) },
  { path: 'kpi-configuration', loadComponent: () => import('./kpi-configuration/kpi-configuration').then((m) => m.KpiConfiguration) },
  // Opens one task; ?code=TM-00056 picks which
  { path: 'task-master', loadComponent: () => import('./task-master/task-master').then((m) => m.TaskMaster) },
  { path: 'resources', loadComponent: () => import('./resources/resources').then((m) => m.Resources) },
  // Opens one job order's materials; ?job=JO-2026-00438 picks which
  { path: 'material-consumption', loadComponent: () => import('./material-consumption/material-consumption').then((m) => m.MaterialConsumption) },
  { path: 'location-management', loadComponent: () => import('./location-management/location-management').then((m) => m.LocationManagement) },
  { path: 'asset-linking', loadComponent: () => import('./asset-linking/asset-linking').then((m) => m.AssetLinking) },
  { path: 'sla-management', loadComponent: () => import('./sla-management/sla-management').then((m) => m.SlaManagement) },
  { path: 'progress-log', loadComponent: () => import('./progress-log/progress-log').then((m) => m.ProgressLog) },
  { path: 'product-output', loadComponent: () => import('./product-output/product-output').then((m) => m.ProductOutput) },
  { path: 'progress-output', redirectTo: 'progress-log', pathMatch: 'full' },
  { path: 'issues-delays', loadComponent: () => import('./issues-delays/issues-delays').then((m) => m.IssuesDelays) },
  { path: 'permit-compliance', loadComponent: () => import('./permit-compliance/permit-compliance').then((m) => m.PermitCompliance) }
];
