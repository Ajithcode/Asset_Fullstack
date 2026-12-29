import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AuthService } from 'shared-ui';
import { ResourceStore } from '../../shared/maintenance-api';
import { MaintenanceAudit } from '../../shared/maintenance.models';
import { AVAILABILITIES, Availability, Technician, defaultNextAvailable } from './technician-team.data';

/**
 * Maintenance service technician (GET / POST / PUT / DELETE /api/technicians). This page uses the Maintenance
 * record, not the Master Data people list, because it shows the maintenance profile: skills, certification,
 * availability and assigned work. The API has no team, site or schedule date: those stay as the page keeps them.
 */
export interface TechnicianDto extends MaintenanceAudit {
  technicianId: string;
  assetId?: string | null;
  assetName?: string | null;
  name: string;
  skillSet?: string[] | null;
  /** One free-text field; the page shows it as a comma-separated list. */
  certification?: string | null;
  availability?: string | null;
  assignedTasks?: string[] | null;
}

const asAvailability = (v: string | null | undefined): Availability =>
  AVAILABILITIES.find((a) => a.toLowerCase() === (v ?? '').trim().toLowerCase()) ?? 'Available';

const split = (s: string | null | undefined) => (s ?? '').split(/[,;|]/).map((x) => x.trim()).filter(Boolean);

export function technicianFromApi(d: TechnicianDto): Technician {
  const skills = d.skillSet ?? [];
  const availability = asAvailability(d.availability);
  return {
    id: d.technicianId,
    apiId: d.id,
    name: d.name,
    team: '',
    skillCodes: skills.slice(0, 2).join(', '),
    skills,
    certifications: split(d.certification),
    availability,
    nextAvailable: defaultNextAvailable(availability),
    assignedTasks: d.assignedTasks ?? []
  };
}

/** Body for POST / PUT: every field, since PUT replaces the record (`prev` keeps the asset link the page doesn't edit). */
export function technicianToApi(t: Technician, prev?: TechnicianDto): Partial<TechnicianDto> {
  return {
    id: t.apiId,
    assetId: prev?.assetId ?? null,
    assetName: prev?.assetName ?? null,
    technicianId: t.id,
    name: t.name,
    skillSet: t.skills,
    certification: t.certifications.join(', ') || null,
    availability: t.availability,
    assignedTasks: t.assignedTasks ?? [],
    status: t.availability === 'On Leave' ? 'On Leave' : 'Active'
  };
}

@Injectable({ providedIn: 'root' })
export class TechnicianApi {
  readonly store = new ResourceStore<TechnicianDto>(inject(HttpClient), inject(AuthService), 'technicians');
}
