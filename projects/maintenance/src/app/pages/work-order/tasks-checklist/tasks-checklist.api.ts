import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AuthService } from 'shared-ui';
import { ResourceStore } from '../../../shared/maintenance-api';
import { MaintenanceAudit } from '../../../shared/maintenance.models';
import { dateTimeLabel } from '../../../kit';
import { ASSET_TYPES, AssetType, MaintTask, MaintType, Priority, TASK_STATUSES, TaskStatus } from './tasks-checklist.data';

/**
 * Maintenance service task (GET / POST / PUT / DELETE /api/maintenance-tasks): an asset's checklist, instructions, tools,
 * safety procedures and estimated duration. The API has no task name, maintenance type, frequency, priority, assignee,
 * due date or work-order link, and does not store which checklist steps are done. The task name is kept as the first
 * line of Instructions (the rest is the description).
 */
export interface MaintenanceTaskDto extends MaintenanceAudit {
  assetId: string;
  assetName: string;
  taskChecklist?: string[] | null;
  instructions?: string | null;
  toolsRequired?: string[] | null;
  safetyProcedures?: string[] | null;
  estimatedDuration?: string | null;
}

/** "45", "45 min", "1.5 h" → minutes. */
export function minutesOf(d: string | null | undefined): number {
  const m = /(\d+(?:\.\d+)?)\s*(h|hr|hrs|hour|hours)?\b/i.exec(d ?? '');
  if (!m) return 0;
  return Math.round(Number(m[1]) * (m[2] ? 60 : 1));
}

/** Best-effort asset type from the asset's name (icon and filter only); '' when nothing matches. */
export function assetTypeOf(name: string): AssetType {
  const n = name.toLowerCase();
  const hit = ASSET_TYPES.find((t) => n.includes(t.toLowerCase()))
    ?? (/air condition|split|vrf/.test(n) ? 'HVAC' : /fire pump/.test(n) ? 'Pump' : /\bdg\b|genset/.test(n) ? 'Generator' : undefined);
  return (hit ?? '') as AssetType;
}

const statusOf = (s: string | null | undefined): TaskStatus => TASK_STATUSES.find((x) => x.toLowerCase() === (s ?? '').toLowerCase()) ?? 'Open';
const stampOf = (iso: string | null | undefined): string => (iso ? dateTimeLabel(new Date(iso)) : '—');

export function taskFromApi(d: MaintenanceTaskDto): MaintTask {
  const [first = '', ...rest] = (d.instructions ?? '').split(/\r?\n/);
  const name = first.trim() || `${d.assetName || d.assetId} maintenance`;
  const description = rest.join('\n').trim();
  const status = statusOf(d.status);
  const tools = (d.toolsRequired ?? []).filter(Boolean);
  const history = [{ label: d.createdBy ? `Task created by ${d.createdBy}` : 'Task created', time: stampOf(d.createdAt) }];
  if (d.updatedAt) history.push({ label: d.updatedBy ? `Updated by ${d.updatedBy}` : 'Task updated', time: stampOf(d.updatedAt) });
  return {
    id: `TSK-${d.id.slice(-8).toUpperCase()}`,
    apiId: d.id,
    assetId: d.assetId,
    name,
    description,
    details: description || '—',
    type: '' as MaintType,
    assetType: assetTypeOf(d.assetName || ''),
    asset: d.assetName || d.assetId,
    minutes: minutesOf(d.estimatedDuration),
    status,
    frequency: '—',
    nextDue: '—',
    assignee: '—',
    tools: tools.length ? tools.join(', ') : '—',
    spares: '—',
    priority: '' as Priority,
    workOrder: '—',
    checklist: (d.taskChecklist ?? []).filter(Boolean).map((text) => ({ text, done: status === 'Completed' })),
    safety: (d.safetyProcedures ?? []).filter(Boolean),
    history
  };
}

/** Full record for POST / PUT (PUT replaces every field). */
export function taskToApi(t: MaintTask): Partial<MaintenanceTaskDto> {
  return {
    id: t.apiId,
    assetId: t.assetId ?? '',
    assetName: t.asset,
    taskChecklist: t.checklist.map((c) => c.text),
    instructions: t.description.trim() ? `${t.name}\n${t.description.trim()}` : t.name,
    toolsRequired: t.tools === '—' ? [] : t.tools.split(',').map((s) => s.trim()).filter(Boolean),
    safetyProcedures: t.safety ?? [],
    estimatedDuration: t.minutes ? `${t.minutes} min` : '',
    status: t.status
  };
}

@Injectable({ providedIn: 'root' })
export class MaintenanceTaskApi {
  readonly store = new ResourceStore<MaintenanceTaskDto>(inject(HttpClient), inject(AuthService), 'maintenance-tasks');
}
