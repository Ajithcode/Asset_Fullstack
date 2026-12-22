import { Route, Routes } from '@angular/router';
import { MAINTENANCE_MENU, ModulePlaceholder } from 'shared-ui';

// Screen for each menu path ('<module>' or '<module>/<sub page>'); a path without one shows the placeholder.
const PAGES: Record<string, Route['loadComponent']> = {
  'work-order/create-schedule': () => import('./pages/work-order/create-schedule/create-schedule').then((m) => m.CreateSchedulePage),
  'work-order/tasks-checklist': () => import('./pages/work-order/tasks-checklist/tasks-checklist').then((m) => m.TasksChecklistPage),
  'work-order/spare-parts-tools': () => import('./pages/work-order/spare-parts-tools/spare-parts-tools').then((m) => m.SparePartsToolsPage),
  'work-order/labor-cost': () => import('./pages/work-order/labor-cost/labor-cost').then((m) => m.LaborCostPage),
  'work-order/closure-approval': () => import('./pages/work-order/closure-approval/closure-approval').then((m) => m.ClosureApprovalPage),
  'maintenance-types/preventive': () => import('./pages/maintenance-types/preventive/preventive').then((m) => m.PreventivePage),
  'maintenance-types/predictive': () => import('./pages/maintenance-types/predictive/predictive').then((m) => m.PredictivePage),
  'maintenance-types/condition-based': () => import('./pages/maintenance-types/condition-based/condition-based').then((m) => m.ConditionBasedPage),
  'maintenance-types/corrective': () => import('./pages/maintenance-types/corrective/corrective').then((m) => m.CorrectivePage),
  'maintenance-types/breakdown': () => import('./pages/maintenance-types/breakdown/breakdown').then((m) => m.BreakdownPage),
  'maintenance-types/emergency': () => import('./pages/maintenance-types/emergency/emergency').then((m) => m.EmergencyPage),
  'meter-management': () => import('./pages/meter-management/meter-management').then((m) => m.MeterManagementPage),
  'technician-team': () => import('./pages/technician-team/technician-team').then((m) => m.TechnicianTeamPage),
  'vendor-amc': () => import('./pages/vendor-amc/vendor-amc').then((m) => m.VendorAmcPage),
  'cost-tracking': () => import('./pages/cost-tracking/cost-tracking').then((m) => m.CostTrackingPage),
  'downtime-tracking': () => import('./pages/downtime-tracking/downtime-tracking').then((m) => m.DowntimeTrackingPage),
  'failure-codes-rca': () => import('./pages/failure-codes-rca/failure-codes-rca').then((m) => m.FailureCodesRcaPage),
  'performance-reliability': () => import('./pages/performance-reliability/performance-reliability').then((m) => m.PerformanceReliabilityPage),
  'compliance-inspection': () => import('./pages/compliance-inspection/compliance-inspection').then((m) => m.ComplianceInspectionPage),
};

function page(path: string, title: string): Route {
  const slug = path.split('/').pop()!;
  const load = PAGES[path];
  return load ? { path: slug, loadComponent: load, title } : { path: slug, component: ModulePlaceholder, data: { title } };
}

// Mounted by the shell at /maintenance; paths match MAINTENANCE_MENU in shared-ui, which the shell's sidebar is built from.
// Modules with sub pages (Work Order, Maintenance Types) open their first sub page on the bare path.
export const routes: Routes = [
  { path: '', redirectTo: MAINTENANCE_MENU[0].slug, pathMatch: 'full' },
  ...MAINTENANCE_MENU.map((m): Route =>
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
