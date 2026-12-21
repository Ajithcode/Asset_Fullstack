import { inject } from '@angular/core';
import { CanActivateChildFn, CanMatchFn, Route, Router } from '@angular/router';
import { isModuleLicensed, isPageLicensed } from './licence.config';
import { ModuleLocked } from './module-locked';

/** True when the module's pages may open: the site has the module switched on (runtime config). */
function canOpen(module: string): boolean {
  return isModuleLicensed(module);
}

/**
 * canActivateChild guard: a single page (sub-module) the site has switched off opens the "Module not activated" page.
 * `root` is the module's first URL segment ('assets'); what follows it is matched against the config's `sub` keys.
 */
export function pageLicenceGuard(module: string, root: string): CanActivateChildFn {
  return (_route, state) => {
    const segments = state.url.split(/[?#]/)[0].split('/').filter(Boolean);
    const sub = segments[0] === root ? segments.slice(1).join('/') : '';
    return isPageLicensed(module, sub) || inject(Router).createUrlTree(['/module-locked'], { queryParams: { module } });
  };
}

/** canMatch guard: the module's real route only matches when the module may open (so its bundle is never loaded otherwise). */
export function licenceGuard(module: string): CanMatchFn {
  return () => canOpen(module);
}

/** Marks a shell route as belonging to `module`: it gets the licence guard, and a locked fallback is added for it. */
export function licensed(module: string, route: Route): Route {
  const root = route.path?.split('/')[0] ?? '';
  return {
    ...route,
    canMatch: [...(route.canMatch ?? []), licenceGuard(module)],
    // only routes with children (remote modules, shell sections) can switch single pages off
    ...(route.loadChildren || route.children ? { canActivateChild: [pageLicenceGuard(module, root), ...(route.canActivateChild ?? [])] } : {}),
    data: { ...route.data, licenceModule: module }
  };
}

/**
 * Fallback routes for the unlicensed modules among `routes`: the module path and every page under it (deep links)
 * show the shared ModuleLocked page. Append after the real routes.
 */
export function lockedModuleRoutes(routes: Route[]): Route[] {
  const seen = new Set<string>();
  const result: Route[] = [];
  for (const r of routes) {
    const module = r.data?.['licenceModule'] as string | undefined;
    const path = r.path?.split('/')[0];
    if (!module || !path || canOpen(module) || seen.has(path)) continue;
    seen.add(path);
    result.push({ path, children: [{ path: '**', component: ModuleLocked, data: { licenceModule: module } }] });
  }
  return result;
}
