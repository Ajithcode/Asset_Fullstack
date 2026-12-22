import { Route, Routes } from '@angular/router';
import { AUDIT_COMPLIANCE_MENU, ModulePlaceholder } from 'shared-ui';

// Screen for each menu path ('<module>/<sub page>' or '<module>'); a path without one shows the placeholder.
const PAGES: Record<string, Route['loadComponent']> = {
  'asset-audit/audit-campaign': () => import('./pages/asset-audit/audit-campaign/audit-campaign').then((m) => m.AuditCampaignPage),
  'asset-audit/physical-verification': () => import('./pages/asset-audit/physical-verification/physical-verification').then((m) => m.PhysicalVerificationPage),
  'asset-audit/reconciliation': () => import('./pages/asset-audit/reconciliation/reconciliation').then((m) => m.ReconciliationPage),
  'asset-audit/approval-closure': () => import('./pages/asset-audit/approval-closure/approval-closure').then((m) => m.ApprovalClosurePage),
  'compliance-management/regulatory-authority': () => import('./pages/compliance-management/regulatory-authority/regulatory-authority').then((m) => m.RegulatoryAuthorityPage),
  'compliance-management/regulation-standard': () => import('./pages/compliance-management/regulation-standard/regulation-standard').then((m) => m.RegulationStandardPage),
  'compliance-management/certification': () => import('./pages/compliance-management/certification/certification').then((m) => m.CertificationPage),
  'compliance-management/permit-management': () => import('./pages/compliance-management/permit-management/permit-management').then((m) => m.PermitManagementPage),
  'compliance-management/expiry-renewal': () => import('./pages/compliance-management/expiry-renewal/expiry-renewal').then((m) => m.ExpiryRenewalPage),
  'compliance-management/non-conformance': () => import('./pages/compliance-management/non-conformance/non-conformance').then((m) => m.NonConformancePage),
  'capa-management/corrective-action': () => import('./pages/capa-management/corrective-action/corrective-action').then((m) => m.CorrectiveActionPage),
  'capa-management/preventive-action': () => import('./pages/capa-management/preventive-action/preventive-action').then((m) => m.PreventiveActionPage),
  'inspection-compliance': () => import('./pages/inspection-compliance/inspection-compliance').then((m) => m.InspectionCompliancePage),
  'audit-trail': () => import('./pages/audit-trail/audit-trail').then((m) => m.AuditTrailPage),
  'reports': () => import('./pages/reports/reports').then((m) => m.AcReportsPage),
};

function page(path: string, title: string): Route {
  const slug = path.split('/').pop()!;
  const load = PAGES[path];
  return load ? { path: slug, loadComponent: load, title } : { path: slug, component: ModulePlaceholder, data: { title } };
}

// Mounted by the shell at /audit-compliance; paths match AUDIT_COMPLIANCE_MENU in shared-ui, which the shell's sidebar is built from.
// A module with sub pages opens its first sub page on the bare path.
export const routes: Routes = [
  { path: '', redirectTo: AUDIT_COMPLIANCE_MENU[0].slug, pathMatch: 'full' },
  ...AUDIT_COMPLIANCE_MENU.map((m): Route =>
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
