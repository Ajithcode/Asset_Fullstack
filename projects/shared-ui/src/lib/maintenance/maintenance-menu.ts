export interface MaintenanceModule {
  label: string;
  slug: string;
  // Sub pages: the module expands in the sidebar; each opens /maintenance/<slug>/<child slug>
  children?: { label: string; slug: string }[];
}

export const MAINTENANCE_BASE_PATH = '/maintenance';

// Sub modules of Maintenance, in sidebar order. Each opens /maintenance/<slug>.
// The maintenance remote builds its routes from this list, so the sidebar and the pages stay in step.
export const MAINTENANCE_MENU: MaintenanceModule[] = [
  {
    label: 'Work Order',
    slug: 'work-order',
    children: [
      { label: 'Create / Schedule', slug: 'create-schedule' },
      { label: 'Tasks / Checklist', slug: 'tasks-checklist' },
      { label: 'Spare Parts / Tools', slug: 'spare-parts-tools' },
      { label: 'Labor / Cost', slug: 'labor-cost' },
      { label: 'Closure / Approval', slug: 'closure-approval' }
    ]
  },
  {
    label: 'Maintenance Types',
    slug: 'maintenance-types',
    children: [
      { label: 'Preventive (Time / Meter)', slug: 'preventive' },
      { label: 'Predictive', slug: 'predictive' },
      { label: 'Condition-Based', slug: 'condition-based' },
      { label: 'Corrective', slug: 'corrective' },
      { label: 'Breakdown', slug: 'breakdown' },
      { label: 'Emergency', slug: 'emergency' }
    ]
  },
  { label: 'Meter Management', slug: 'meter-management' },
  { label: 'Technician & Team', slug: 'technician-team' },
  { label: 'Vendor / AMC', slug: 'vendor-amc' },
  { label: 'Cost Tracking', slug: 'cost-tracking' },
  { label: 'Downtime Tracking', slug: 'downtime-tracking' },
  { label: 'Failure Codes / RCA', slug: 'failure-codes-rca' },
  { label: 'Performance & Reliability', slug: 'performance-reliability' },
  { label: 'Compliance & Inspection', slug: 'compliance-inspection' }
];
