import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AuthService } from 'shared-ui';
import { ResourceStore } from '../../shared/maintenance-api';
import { MaintenanceAudit } from '../../shared/maintenance.models';
import { AmcContract, Vendor } from './vendor-amc.data';

/**
 * Maintenance service AMC contract (GET / POST / PUT / DELETE /api/vendor-amc). The API keeps the vendor as a name only
 * (no vendor record), the covered asset(s), the period and the SLA terms; it has no contract value.
 */
export interface VendorAmcDto extends MaintenanceAudit {
  vendorName: string;
  contractId: string;
  assetId?: string | null;
  assetName?: string | null;
  assetsCovered?: string[] | null;
  startDate?: string | null;
  endDate?: string | null;
  /** Free text; the page stores its coverage items here, one per line. */
  slaTerms?: string | null;
}

const day = (v: string | null | undefined) => (v ?? '').slice(0, 10);

export function amcFromApi(d: VendorAmcDto): AmcContract {
  const group = d.assetName?.trim() || (d.assetsCovered ?? []).join(', ') || '—';
  return {
    id: d.contractId,
    apiId: d.id,
    vendorId: d.vendorName,
    assetGroup: group,
    system: group,
    start: day(d.startDate),
    end: day(d.endDate),
    value: 0,
    coverage: (d.slaTerms ?? '').split(/\r?\n|;/).map((x) => x.trim()).filter(Boolean),
    assetId: d.assetId ?? undefined,
    assetsCovered: d.assetsCovered ?? []
  };
}

/** Body for POST / PUT: every field, since PUT replaces the record. `vendorId` holds the vendor name in api mode. */
export function amcToApi(c: AmcContract): Partial<VendorAmcDto> {
  return {
    id: c.apiId,
    vendorName: c.vendorId,
    contractId: c.id,
    assetId: c.assetId || null,
    assetName: c.assetGroup === '—' ? null : c.assetGroup,
    assetsCovered: c.assetsCovered ?? [],
    startDate: c.start || null,
    endDate: c.end || null,
    slaTerms: c.coverage.join('\n') || null
  };
}

/** api mode: vendors are the distinct vendor names on the contracts (the Maintenance service has no vendor record). */
export function vendorsFromContracts(contracts: AmcContract[]): Vendor[] {
  const names = [...new Set(contracts.map((c) => c.vendorId).filter(Boolean))].sort((a, b) => a.localeCompare(b));
  return names.map((name) => ({
    id: name, name, category: '', type: '', contact: '—', phone: '—', email: '—', location: '—', status: 'Active', openWorkOrders: 0, sla: 0, avgResponse: 0
  }));
}

@Injectable({ providedIn: 'root' })
export class VendorAmcApi {
  readonly store = new ResourceStore<VendorAmcDto>(inject(HttpClient), inject(AuthService), 'vendor-amc');
}
