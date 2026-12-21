import { inject } from '@angular/core';
import { SiteScopeService } from 'shared-ui';
import { WIP_JOBS } from './wip-reference.data';

/** Sample site a WIP location / station belongs to: the plant runs production, the warehouse the stores and dispatch. */
export function wipSiteOf(location: string | null | undefined): string {
  const t = (location ?? '').toLowerCase();
  if (t.includes('warehouse')) return 'Central Warehouse';
  if (t.includes('tech park') || t.includes('office')) return 'Tech Park Office';
  return 'Riverside Plant';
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
