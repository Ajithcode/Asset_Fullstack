import { Routes } from '@angular/router';
import { AssetRegistration } from './asset-registration/asset-registration';
import { legacyCriticalityRedirect } from './asset-criticality/legacy-redirect';

// Mounted by the shell at /assets; paths match the Assets menu in the shell's sidebar
export const routes: Routes = [
  // The Assets menu only expands its submenu; a direct visit to /assets lands on the Asset List
  { path: '', redirectTo: 'list', pathMatch: 'full' },
  // Asset detail tabs take the asset as ?tag=, e.g. /assets/relationships?tag=AST-0001, and show only that asset
  { path: 'overview', loadComponent: () => import('./asset-detail-tab/asset-detail-tab').then((m) => m.AssetDetailTab), data: { view: 'overview' } },
  { path: 'component-details', loadComponent: () => import('./asset-detail-tab/asset-detail-tab').then((m) => m.AssetDetailTab), data: { view: 'components' } },
  { path: 'field-values', loadComponent: () => import('./asset-detail-tab/asset-detail-tab').then((m) => m.AssetDetailTab), data: { view: 'fields' } },
  { path: 'history', loadComponent: () => import('./asset-detail-tab/asset-detail-tab').then((m) => m.AssetDetailTab), data: { view: 'history' } },
  { path: 'relationships', loadComponent: () => import('./asset-relationship/asset-relationship').then((m) => m.AssetRelationship) },
  // Menu page: every relationship between registered assets (list, diagram, impact analysis, history); ?asset= filters on one asset
  { path: 'asset-relationships', loadComponent: () => import('./asset-relationships/relationships-page').then((m) => m.RelationshipsPage) },
  // Warns before leaving with entered data that was neither saved as draft nor registered
  { path: 'registration', component: AssetRegistration, canDeactivate: [(page: AssetRegistration) => page.canLeave()] },
  { path: 'list', loadComponent: () => import('./asset-list/asset-list').then((m) => m.AssetList) },
  { path: 'categories', loadComponent: () => import('./asset-categories/asset-categories').then((m) => m.AssetCategories) },
  { path: 'types-models', loadComponent: () => import('./asset-types-models/asset-types-models').then((m) => m.AssetTypesModels) },
  { path: 'hierarchy', loadComponent: () => import('./asset-hierarchy/asset-hierarchy').then((m) => m.AssetHierarchy) },
  { path: 'components', loadComponent: () => import('./asset-components/asset-components').then((m) => m.AssetComponents) },
  // Location History and Assignment moved to Movement & Custody (pages: movementCustodyRoutes below); old links redirect there
  { path: 'location-history', redirectTo: '/movement-custody/location-history', pathMatch: 'full' },
  { path: 'assignment', redirectTo: '/movement-custody/assignment-ownership', pathMatch: 'full' },
  { path: 'assignment/assign-asset', redirectTo: '/movement-custody/assignment-ownership/assign-asset', pathMatch: 'full' },
  { path: 'assignment/bulk-assignment', redirectTo: '/movement-custody/assignment-ownership/bulk-assignment', pathMatch: 'full' },
  { path: 'maintenance', loadComponent: () => import('./asset-maintenance/asset-maintenance').then((m) => m.AssetMaintenance) },
  // Asset detail tabs (?tag=): the asset's and its components' maintenance and service history, inside the detail page
  { path: 'maintenance-details', loadComponent: () => import('./asset-maintenance-tab/asset-maintenance-tab').then((m) => m.AssetMaintenanceTab), data: { view: 'maintenance' } },
  { path: 'service-history', loadComponent: () => import('./asset-maintenance-tab/asset-maintenance-tab').then((m) => m.AssetMaintenanceTab), data: { view: 'service' } },
  // ?tag= the asset, ?tab= details | updates | attachments | related; without an id the asset's latest request opens
  { path: 'service-requests', loadComponent: () => import('./service-request/service-request/service-request').then((m) => m.ServiceRequest) },
  { path: 'service-requests/new', loadComponent: () => import('./service-request/new-service-request/new-service-request').then((m) => m.NewServiceRequest) },
  { path: 'service-requests/:id', loadComponent: () => import('./service-request/service-request/service-request').then((m) => m.ServiceRequest) },
  { path: 'audit', loadComponent: () => import('./asset-audit/asset-audit/asset-audit').then((m) => m.AssetAudit) },
  { path: 'audit/new-audit', loadComponent: () => import('./asset-audit/newasset-audit/newasset-audit').then((m) => m.NewassetAudit) },
  { path: 'disposal/new-disposal', loadComponent: () => import('./asset-disposal/new-disposal/new-disposal').then((m) => m.NewDisposal) },
  // Disposal sub-views: one list, preset to the view's statuses
  { path: 'disposal', loadComponent: () => import('./asset-disposal/asset-disposal/asset-disposal').then((m) => m.AssetDisposal), data: { view: 'requests' } },
  { path: 'disposal/requests', loadComponent: () => import('./asset-disposal/asset-disposal/asset-disposal').then((m) => m.AssetDisposal), data: { view: 'requests' } },
  { path: 'disposal/approvals', loadComponent: () => import('./asset-disposal/asset-disposal/asset-disposal').then((m) => m.AssetDisposal), data: { view: 'approvals' } },
  { path: 'disposal/execution', loadComponent: () => import('./asset-disposal/asset-disposal/asset-disposal').then((m) => m.AssetDisposal), data: { view: 'execution' } },
  { path: 'disposal/history', loadComponent: () => import('./asset-disposal/asset-disposal/asset-disposal').then((m) => m.AssetDisposal), data: { view: 'history' } },
  { path: 'custom-fields', loadComponent: () => import('./asset-custom-fields/asset-custom-fields').then((m) => m.AssetCustomFields) },
  // Asset Lifecycle: overview (and one asset's lifecycle with ?tag=), events, analytics, replacement planning
  { path: 'lifecycle', loadComponent: () => import('./asset-lifecycle/lifecycle-overview').then((m) => m.LifecycleOverview), data: { view: 'summary' } },
  { path: 'lifecycle/overview', loadComponent: () => import('./asset-lifecycle/lifecycle-overview').then((m) => m.LifecycleOverview), data: { view: 'summary' } },
  { path: 'lifecycle/events', loadComponent: () => import('./asset-lifecycle/lifecycle-overview').then((m) => m.LifecycleOverview), data: { view: 'events' } },
  { path: 'lifecycle/analytics', loadComponent: () => import('./asset-lifecycle/lifecycle-overview').then((m) => m.LifecycleOverview), data: { view: 'analytics' } },
  { path: 'lifecycle/replacement-planning', loadComponent: () => import('./asset-lifecycle/lifecycle-overview').then((m) => m.LifecycleOverview), data: { view: 'replacement' } },
  { path: 'documents', loadComponent: () => import('./asset-documents/asset-documents').then((m) => m.AssetDocuments) },
  // Menu page: documents of every asset, uploaded to one or more assets at a time
  { path: 'all-documents', loadComponent: () => import('./asset-documents/asset-documents').then((m) => m.AssetDocuments), data: { allAssets: true } },
  { path: 'images', loadComponent: () => import('./asset-images/asset-images').then((m) => m.AssetImages) },
  // Menu page: images of every asset, uploaded to one or more assets at a time
  { path: 'all-images', loadComponent: () => import('./asset-images/asset-images').then((m) => m.AssetImages), data: { allAssets: true } },
  // Asset detail tab (?tag=): one asset's operational status, condition assessments, readings and alarms
  { path: 'status-condition', loadComponent: () => import('./asset-status-condition/asset-status-condition').then((m) => m.AssetStatusCondition) },
  // Menu page: status & condition of every asset and the history of changes
  { path: 'asset-status-condition', loadComponent: () => import('./asset-status-condition-overview/asset-status-condition-overview').then((m) => m.AssetStatusConditionOverview) },
  // ?tag= preselects the asset, ?change= reopens a draft or rejected change
  { path: 'asset-status-condition/update', loadComponent: () => import('./asset-status-condition-overview/update-status-condition/update-status-condition').then((m) => m.UpdateStatusCondition) },
  // Menu page: every asset's criticality; old ?tag= links redirect to the asset's page below
  { path: 'criticality', pathMatch: 'full', canMatch: [legacyCriticalityRedirect], loadComponent: () => import('./asset-criticality/landing/criticality-landing').then((m) => m.CriticalityLanding) },
  // New assessment / reassessment (?asset=TAG) / edit draft or revise rejected (?id=CA-…)
  { path: 'criticality/new', loadComponent: () => import('./asset-criticality/assessment-form/assessment-form').then((m) => m.CriticalityAssessmentForm) },
  // One assessment with its approval workflow
  { path: 'criticality/assessment/:id', loadComponent: () => import('./asset-criticality/assessment-view/assessment-view').then((m) => m.CriticalityAssessmentView) },
  // Asset detail tab: one asset's criticality
  { path: 'criticality/asset/:tag', loadComponent: () => import('./asset-criticality/asset-criticality').then((m) => m.AssetCriticality) },
  // Old static menu pages, replaced by the overview pages above
  { path: 'all-status-condition', redirectTo: 'asset-status-condition', pathMatch: 'full' },
  { path: 'all-criticality', redirectTo: 'criticality', pathMatch: 'full' },
  // Asset detail tab (?tag=): one asset's health score
  { path: 'health-score', loadComponent: () => import('./asset-health-score/asset-health-score').then((m) => m.AssetHealthScore) },
  // Menu page: health score of every asset
  { path: 'all-health-score', loadComponent: () => import('./asset-health-score/asset-health-overview').then((m) => m.AssetHealthOverview) },
  { path: 'bulk-import-export', loadComponent: () => import('./asset-bulk/asset-bulk').then((m) => m.AssetBulk) },
  { path: 'merge-dedup', loadComponent: () => import('./asset-merge/asset-merge').then((m) => m.AssetMerge) }
];

/** Pages moved from Assets to Movement & Custody; the shell mounts them at /movement-custody/location-history and /movement-custody/assignment-ownership. */
export const movementCustodyRoutes: Record<'locationHistory' | 'assignmentOwnership', Routes> = {
  // Every asset's latest location and location changes; ?tag= opens one asset's location history
  locationHistory: [
    { path: '', loadComponent: () => import('./asset-location-history/location-history-overview').then((m) => m.LocationHistoryOverview) }
  ],
  assignmentOwnership: [
    { path: '', loadComponent: () => import('./asset-assignment/asset-assignment').then((m) => m.AssetAssignment) },
    // ?type= preselects the assignee kind, ?assets= the asset tags
    { path: 'assign-asset', loadComponent: () => import('./asset-assignment/assign-asset/assign-asset').then((m) => m.AssignAsset) },
    { path: 'bulk-assignment', loadComponent: () => import('./asset-bulk/bulk-assignment/bulk-assignment').then((m) => m.BulkAssignment) }
  ]
};
