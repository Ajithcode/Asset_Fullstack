export interface AuditComplianceModule {
  label: string;
  slug: string;
  // Sub pages: the module expands in the sidebar; each opens /audit-compliance/<slug>/<child slug>
  children?: { label: string; slug: string }[];
}

export const AUDIT_COMPLIANCE_BASE_PATH = '/audit-compliance';

// Sub modules of Audit & Compliance, in sidebar order. A module with children opens
// /audit-compliance/<slug>/<child slug>; one without opens /audit-compliance/<slug>.
// The audit-compliance remote builds its routes from this list, so the sidebar and the pages stay in step.
export const AUDIT_COMPLIANCE_MENU: AuditComplianceModule[] = [
  {
    label: 'Asset Audit',
    slug: 'asset-audit',
    children: [
      { label: 'Audit Campaign', slug: 'audit-campaign' },
      { label: 'Physical Verification', slug: 'physical-verification' },
      { label: 'Reconciliation', slug: 'reconciliation' },
      { label: 'Approval / Closure', slug: 'approval-closure' }
    ]
  },
  {
    label: 'Compliance Management',
    slug: 'compliance-management',
    children: [
      { label: 'Regulatory Authority', slug: 'regulatory-authority' },
      { label: 'Regulation / Standard', slug: 'regulation-standard' },
      { label: 'Certification', slug: 'certification' },
      { label: 'Permit Management', slug: 'permit-management' },
      { label: 'Expiry & Renewal', slug: 'expiry-renewal' },
      { label: 'Non-Conformance', slug: 'non-conformance' }
    ]
  },
  {
    label: 'CAPA Management',
    slug: 'capa-management',
    children: [
      { label: 'Corrective Action', slug: 'corrective-action' },
      { label: 'Preventive Action', slug: 'preventive-action' }
    ]
  },
  { label: 'Inspection Compliance', slug: 'inspection-compliance' },
  { label: 'Audit Trail', slug: 'audit-trail' },
  { label: 'Reports', slug: 'reports' }
];
