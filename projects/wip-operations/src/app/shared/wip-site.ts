import { inject } from '@angular/core';
import { SiteScopeService } from 'shared-ui';
import { WIP_JOBS } from './wip-reference.data';

/** Site a WIP location / station belongs to. Until WIP locations come from the API with their site, the location name is used. */
export function wipSiteOf(location: string | null | undefined): string {
  return location ?? '';
}

/** Site of a job, from the location it runs at. */
export function wipJobSite(jobCode: string | null | undefined): string {
  return wipSiteOf(WIP_JOBS.find((j) => j.code === jobCode)?.location);
}

/** Header-site test for WIP rows: `inScope(wipJobSite(row.jobCode))`. */
export function injectWipScope(): (site: string | null | undefined) => boolean {
  const scope = inject(SiteScopeService);
  return (site) => scope.matches(site);
}
