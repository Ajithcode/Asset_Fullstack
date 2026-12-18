export interface PlatformServicesModule {
  label: string;
  slug: string;
  // Sub pages: the engine expands in the sidebar; each opens /platform-services/<slug>/<child slug>
  children?: { label: string; slug: string }[];
}

export const PLATFORM_SERVICES_BASE_PATH = '/platform-services';

// Engines of Shared Platform Services, in sidebar order. Each opens /platform-services/<slug>/<child slug>.
// The platform-services remote builds its routes from this list, so the sidebar and the pages stay in step.
export const PLATFORM_SERVICES_MENU: PlatformServicesModule[] = [
  {
    label: 'Workflow Engine',
    slug: 'workflow-engine',
    children: [
      { label: 'Workflow Builder', slug: 'workflow-builder' },
      { label: 'Approvals', slug: 'approvals' },
      { label: 'Tasks / Instances', slug: 'tasks-instances' },
      { label: 'SLA & Escalation', slug: 'sla-escalation' }
    ]
  },
  {
    label: 'Checklist Engine',
    slug: 'checklist-engine',
    children: [
      { label: 'Templates', slug: 'templates' },
      { label: 'Checklist Items', slug: 'checklist-items' },
      { label: 'Reusable Across Modules', slug: 'reusable-across-modules' }
    ]
  },
  {
    label: 'Notification Engine',
    slug: 'notification-engine',
    children: [
      { label: 'Email / SMS / In-App', slug: 'channels' },
      { label: 'Templates', slug: 'templates' },
      { label: 'Event-Based', slug: 'event-based' },
      { label: 'Escalation', slug: 'escalation' }
    ]
  },
  {
    label: 'Issue & Exception Engine',
    slug: 'issue-exception-engine',
    children: [
      { label: 'Incident / Defect / Issue', slug: 'incidents' },
      { label: 'Investigation', slug: 'investigation' },
      { label: 'Root Cause', slug: 'root-cause' },
      { label: 'Corrective & Preventive Action', slug: 'capa' },
      { label: 'Closure', slug: 'closure' }
    ]
  },
  {
    label: 'SLA Engine',
    slug: 'sla-engine',
    children: [
      { label: 'SLA Definition', slug: 'sla-definition' },
      { label: 'Monitoring', slug: 'monitoring' },
      { label: 'Breach Alerts', slug: 'breach-alerts' },
      { label: 'Reporting', slug: 'reporting' }
    ]
  },
  {
    label: 'Calendar Engine',
    slug: 'calendar-engine',
    children: [
      { label: 'Working Calendar', slug: 'working-calendar' },
      { label: 'Holiday Calendar', slug: 'holiday-calendar' }
    ]
  },
  {
    label: 'Numbering Engine',
    slug: 'numbering-engine',
    children: [
      { label: 'Auto Numbering', slug: 'auto-numbering' },
      { label: 'Configurable Format', slug: 'configurable-format' },
      { label: 'All Modules', slug: 'all-modules' }
    ]
  },
  {
    label: 'Document Engine',
    slug: 'document-engine',
    children: [
      { label: 'Document Storage', slug: 'document-storage' },
      { label: 'Version Control', slug: 'version-control' },
      { label: 'Access Control', slug: 'access-control' },
      { label: 'Link to Records', slug: 'link-to-records' }
    ]
  },
  {
    label: 'Signature Engine',
    slug: 'signature-engine',
    children: [
      { label: 'Digital Signature', slug: 'digital-signature' },
      { label: 'Stamp', slug: 'stamp' },
      { label: 'Approval', slug: 'approval' }
    ]
  },
  {
    label: 'Reporting Engine',
    slug: 'reporting-engine',
    children: [
      { label: 'Standard & Custom', slug: 'standard-custom' },
      { label: 'Dashboards', slug: 'dashboards' },
      { label: 'Export / API', slug: 'export-api' }
    ]
  },
  {
    label: 'IoT Engine',
    slug: 'iot-engine',
    children: [
      { label: 'Device Integration', slug: 'device-integration' },
      { label: 'Data Processing', slug: 'data-processing' },
      { label: 'Event Management', slug: 'event-management' }
    ]
  },
  {
    label: 'RBAC & Security',
    slug: 'rbac-security',
    children: [
      { label: 'Users', slug: 'users' },
      { label: 'Roles & Permissions', slug: 'roles-permissions' },
      { label: 'Module Access', slug: 'module-access' },
      { label: 'Audit Log', slug: 'audit-log' }
    ]
  },
  {
    label: 'Integration Engine',
    slug: 'integration-engine',
    children: [
      { label: 'APIs', slug: 'apis' },
      { label: 'ERP Integration', slug: 'erp-integration' },
      { label: 'Third Party Systems', slug: 'third-party-systems' },
      { label: 'Data Sync', slug: 'data-sync' }
    ]
  }
];
