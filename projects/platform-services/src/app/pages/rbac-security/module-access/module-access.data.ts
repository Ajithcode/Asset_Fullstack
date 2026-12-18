/** Design figures for the Module Access screen; the module catalogue and role matrices live in ../rbac-common.data.ts */

export const MODULE_KPIS = {
  totalModules: 24,
  subModules: 142,
  configuredAccess: '96.5%',
  rolesWithAccess: 22,
  restrictedModules: 2,
  policyRules: 18
};

/** Effective permission figures for Security Operator in the design; other roles move from the same baseline */
export const EFFECTIVE_DESIGN = { modules: 12, subModules: 58, permissions: 326 };
export const DEFAULT_ROLE_ID = 'R05';
