export interface AdminModule {
  label: string;
  slug: string;
  description: string;
  // Small pill shown after the label in the sidebar (e.g. 'New')
  badge?: string;
  // Sub pages: the module expands in the Administration flyout; each opens /administration/<slug>/<child slug>
  children?: { label: string; slug: string }[];
}

/** The Maps & Floor Plans page tabs (first = default tab, opened by /administration/maps-floor-plans). */
export const MAPS_FLOOR_PLANS_TABS: { label: string; slug: string }[] = [
  { label: 'Map Library', slug: 'map-library' },
  { label: 'Floor Plans', slug: 'floor-plans' },
  { label: 'Zones & Geofences', slug: 'zones-geofences' },
  { label: 'Device & Asset Plotting', slug: 'device-asset-plotting' },
  { label: 'Layers', slug: 'layers' },
  { label: 'Versions & Publishing', slug: 'versions-publishing' },
  { label: 'Settings', slug: 'settings' }
];

export const ADMINISTRATION_BASE_PATH = '/administration';

// Sub modules of Administration, in sidebar order. Each opens /administration/<slug>.
export const ADMINISTRATION_MENU: AdminModule[] = [
  { label: 'Organization', slug: 'organization', description: 'Company profile, branding and regional settings.' },
  {
    label: 'Maps & Floor Plans',
    slug: 'maps-floor-plans',
    description: 'Site maps, floor plans, zones and device plotting.',
    // DEMO-HIDDEN: the sidebar sub-menus are hidden because the Maps & Floor Plans page shows the same items as tabs
    // (see MAPS_FLOOR_PLANS_TABS above, which the page and its routes use). Restore `children: MAPS_FLOOR_PLANS_TABS` to show them again.
    // children: MAPS_FLOOR_PLANS_TABS
  },
  { label: 'User Management', slug: 'user-management', description: 'Users, sign-in and account settings.' },
  { label: 'Role & Access Control', slug: 'role-access-control', description: 'Roles and the permissions each role grants.' },
  { label: 'Module Access', slug: 'module-access', description: 'Turn modules on or off for roles and sites.' },
  { label: 'Workflow Builder', slug: 'workflow-builder', description: 'Design approval and process workflows.' },
  { label: 'Notification Templates', slug: 'notification-templates', description: 'Email, SMS and in-app message templates.' },
  { label: 'Notification Rules', slug: 'notification-rules', description: 'Who is notified about which events, in-app or by email.' },
  { label: 'Numbering Sequence', slug: 'numbering-sequence', description: 'Prefixes and running numbers for records.' },
  { label: 'Checklist Templates', slug: 'checklist-templates', description: 'Reusable checklists for inspections and tasks.' },
  { label: 'Movement & Custody Policies', slug: 'custody-policies', description: 'Movement, custody, check-out, reservation and location freshness rules.' },
  { label: 'System Configuration', slug: 'system-configuration', description: 'General system settings and defaults.' },
  { label: 'Integration & API', slug: 'integration-api', description: 'Connected systems, API keys and webhooks.' },
  { label: 'Data Import / Export', slug: 'data-import-export', description: 'Bulk import and export of system data.' },
  { label: 'System Audit Log', slug: 'system-audit-log', description: 'Who changed what, and when.' }
];
