/**
 * Licence: which modules this site has switched on. The switches come from the site's runtime config
 * (public/config.json, see ../runtime-config/runtime-config.ts), not from the build, so locking a module on one
 * site never affects another site that runs the same build. A licence panel can replace config.json as the source
 * through the ModuleMapProvider there; this file and its callers do not change.
 *
 * Names are the sidebar labels (same names as the role permission matrix). A module that is switched off is hidden
 * from the sidebar and its routes (menu click or direct URL) show the shared "Module not activated" page without loading
 * the module's remote bundle (see licence.guard.ts and app.routes.ts).
 */
import { isModuleEnabled, isSubModuleEnabled } from '../runtime-config/runtime-config';

export function isModuleLicensed(module: string): boolean {
  return isModuleEnabled(module);
}

/** `subPath` is the path below the module, e.g. 'custom-fields' for /assets/custom-fields. */
export function isPageLicensed(module: string, subPath: string): boolean {
  return isSubModuleEnabled(module, subPath);
}
