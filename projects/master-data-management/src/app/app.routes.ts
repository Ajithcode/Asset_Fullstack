import { Routes } from '@angular/router';

// Paths match MASTER_DATA_MENU in shared-ui, which the shell's sidebar is built from.
// There are no module or group landing pages: bare paths redirect to the group's first master.
export const routes: Routes = [
  { path: '', redirectTo: 'organization/organization', pathMatch: 'full' },
  {
    path: 'organization',
    children: [
      { path: '', redirectTo: 'organization', pathMatch: 'full' },
      { path: 'organization', loadComponent: () => import('./organization/organization/organization').then((m) => m.OrganizationPage) },
      { path: 'business-unit', loadComponent: () => import('./organization/business-unit/business-unit').then((m) => m.BusinessUnitPage) },
      { path: 'department', loadComponent: () => import('./organization/department/department').then((m) => m.DepartmentPage) },
      { path: 'site', loadComponent: () => import('./organization/site/site').then((m) => m.SitePage) },
      { path: 'building-floor-zone', loadComponent: () => import('./organization/building-floor-zone/building-floor-zone').then((m) => m.BuildingFloorZonePage) },
      { path: 'room', loadComponent: () => import('./organization/room/room').then((m) => m.RoomPage) },
      { path: 'location', loadComponent: () => import('./organization/location/location').then((m) => m.LocationPage) }
    ]
  },
  {
    path: 'asset',
    children: [
      { path: '', redirectTo: 'category-subcategory', pathMatch: 'full' },
      { path: 'category-subcategory', loadComponent: () => import('./asset/category-subcategory/category-subcategory').then((m) => m.CategorySubcategoryPage) },
      { path: 'asset-type', loadComponent: () => import('./asset/asset-type/asset-type').then((m) => m.AssetTypePage) },
      { path: 'asset-sub-type', loadComponent: () => import('./asset/asset-sub-type/asset-sub-type').then((m) => m.AssetSubTypePage) },
      { path: 'asset-model', loadComponent: () => import('./asset/asset-model/asset-model').then((m) => m.AssetModelPage) },
      { path: 'manufacturer', loadComponent: () => import('./asset/manufacturer/manufacturer').then((m) => m.ManufacturerPage) },
      { path: 'condition', loadComponent: () => import('./asset/condition/condition').then((m) => m.ConditionPage) },
      { path: 'criticality', loadComponent: () => import('./asset/criticality/criticality').then((m) => m.CriticalityPage) },
      { path: 'criticality-config', loadComponent: () => import('./asset/criticality-config/criticality-config').then((m) => m.CriticalityConfigPage) },
      { path: 'lifecycle-configuration', loadComponent: () => import('./asset/lifecycle-config/lifecycle-config').then((m) => m.LifecycleConfigPage) }
    ]
  },
  {
    path: 'people',
    children: [
      { path: '', redirectTo: 'employee', pathMatch: 'full' },
      { path: 'employee', loadComponent: () => import('./people/employee/employee').then((m) => m.EmployeePage) },
      { path: 'technician', loadComponent: () => import('./people/technician/technician').then((m) => m.TechnicianPage) },
      { path: 'skill', loadComponent: () => import('./people/skill/skill').then((m) => m.SkillPage) },
      { path: 'team', loadComponent: () => import('./people/team/team').then((m) => m.TeamPage) },
      { path: 'shift', loadComponent: () => import('./people/shift/shift').then((m) => m.ShiftPage) }
    ]
  },
  {
    path: 'vendor',
    children: [
      { path: '', redirectTo: 'supplier', pathMatch: 'full' },
      { path: 'supplier', loadComponent: () => import('./vendor/supplier/supplier').then((m) => m.SupplierPage) },
      { path: 'service-provider', loadComponent: () => import('./vendor/service-provider/service-provider').then((m) => m.ServiceProviderPage) },
      { path: 'amc-vendor', loadComponent: () => import('./vendor/amc-vendor/amc-vendor').then((m) => m.AmcVendorPage) }
    ]
  },
  {
    path: 'maintenance',
    children: [
      { path: '', redirectTo: 'maintenance-type', pathMatch: 'full' },
      { path: 'maintenance-type', loadComponent: () => import('./maintenance/maintenance-type/maintenance-type').then((m) => m.MaintenanceTypePage) },
      { path: 'work-type', loadComponent: () => import('./maintenance/work-type/work-type').then((m) => m.WorkTypePage) },
      { path: 'failure-code', loadComponent: () => import('./maintenance/failure-code/failure-code').then((m) => m.FailureCodePage) },
      { path: 'task-template', loadComponent: () => import('./maintenance/task-template/task-template').then((m) => m.TaskTemplatePage) },
      { path: 'checklist', loadComponent: () => import('./maintenance/checklist/checklist').then((m) => m.ChecklistPage) },
      { path: 'priority-severity', loadComponent: () => import('./maintenance/priority-severity/priority-severity').then((m) => m.PrioritySeverityPage) }
    ]
  },
  {
    path: 'inventory',
    children: [
      { path: '', redirectTo: 'item', pathMatch: 'full' },
      { path: 'item', loadComponent: () => import('./inventory/item/item').then((m) => m.ItemPage) },
      { path: 'item-category', loadComponent: () => import('./inventory/item-category/item-category').then((m) => m.ItemCategoryPage) },
      { path: 'uom', loadComponent: () => import('./inventory/uom/uom').then((m) => m.UomPage) },
      { path: 'warehouse-store-bin', loadComponent: () => import('./inventory/warehouse-store-bin/warehouse-store-bin').then((m) => m.WarehouseStoreBinPage) },
      { path: 'stock-status', loadComponent: () => import('./inventory/stock-status/stock-status').then((m) => m.StockStatusPage) }
    ]
  },
  {
    path: 'compliance',
    children: [
      { path: '', redirectTo: 'certification-type', pathMatch: 'full' },
      { path: 'certification-type', loadComponent: () => import('./compliance/certification-type/certification-type').then((m) => m.CertificationTypePage) },
      { path: 'regulation', loadComponent: () => import('./compliance/regulation/regulation').then((m) => m.RegulationPage) },
      { path: 'standard', loadComponent: () => import('./compliance/standard/standard').then((m) => m.StandardPage) },
      { path: 'permit-type', loadComponent: () => import('./compliance/permit-type/permit-type').then((m) => m.PermitTypePage) }
    ]
  },
  {
    path: 'movement-custody',
    children: [
      { path: '', redirectTo: 'movement-type', pathMatch: 'full' },
      { path: 'movement-type', loadComponent: () => import('./movement-custody/lookup-page').then((m) => m.LookupPage), data: { kind: 'movement-types' } },
      { path: 'custody-type', loadComponent: () => import('./movement-custody/lookup-page').then((m) => m.LookupPage), data: { kind: 'custody-types' } },
      { path: 'reason-code', loadComponent: () => import('./movement-custody/lookup-page').then((m) => m.LookupPage), data: { kind: 'reason-codes' } }
    ]
  },
  {
    path: 'system-configuration',
    children: [
      { path: '', redirectTo: 'api-sync-status', pathMatch: 'full' },
      { path: 'api-sync-status', loadComponent: () => import('./system-configuration/api-sync-status/api-sync-status').then((m) => m.ApiSyncStatusPage) },
      { path: 'update-source', loadComponent: () => import('./system-configuration/update-source/update-source').then((m) => m.UpdateSourcePage) },
      { path: 'chart-type', loadComponent: () => import('./system-configuration/chart-type/chart-type').then((m) => m.ChartTypePage) },
      { path: 'system-settings', loadComponent: () => import('./system-configuration/system-settings/system-settings').then((m) => m.SystemSettingsPage) }
    ]
  },
  {
    path: 'security',
    children: [
      { path: '', redirectTo: 'permission-master', pathMatch: 'full' },
      { path: 'permission-master', loadComponent: () => import('./security/permission-master/permission-master').then((m) => m.PermissionMasterPage) },
      { path: 'module-access-master', loadComponent: () => import('./security/module-access-master/module-access-master').then((m) => m.ModuleAccessMasterPage) },
      { path: 'role-master', loadComponent: () => import('./security/role-master/role-master').then((m) => m.RoleMasterPage) },
      { path: 'user-management', loadComponent: () => import('./security/user-management/user-management').then((m) => m.UserManagementPage) }
    ]
  }
];
