/**
 * Asset assignment types and helpers. Assignments, assets, employees, departments and sites come from the API
 * (see asset-assignment.service.ts); only lists the API has no source for are kept here.
 */

export type AssignmentType = 'Employee' | 'Department' | 'Location' | 'Other';
export type AssignmentStatus = 'Assigned' | 'Overdue' | 'Returned';
export type AssetKind = 'laptop' | 'phone' | 'scanner' | 'projector' | 'forklift' | 'tool' | 'card' | 'monitor' | 'tablet' | 'camera' | 'other';

/**
 * Assignment Type (the API's assignmentType, e.g. Primary User, Department Use, Primary Location, Temporary Transfer): the role the
 * assignee plays for the asset. One asset can hold several at once. The `type` field (Employee / Department / Location / Other) is the
 * Assignee Type. Keywords of the type pick the chip colour and the description shown with it.
 */
export const ASSIGNMENT_ROLES: { key: string; css: string; desc: string }[] = [
  { key: 'temporary', css: 'temporary', desc: 'Time-bound use with a To Date; raises overdue alerts' },
  { key: 'loan', css: 'temporary', desc: 'Time-bound loan with a To Date; raises overdue alerts' },
  { key: 'custod', css: 'custodianship', desc: 'Named person responsible for day-to-day care and safekeeping' },
  { key: 'project', css: 'project', desc: 'Allocated to a project or cost object for a period' },
  { key: 'customer', css: 'customer', desc: 'Placed with a customer (rental / lease / on-site service)' },
  { key: 'department', css: 'ownership', desc: 'Accountable department: budget, lifecycle and disposal decisions' },
  { key: 'permanent', css: 'ownership', desc: 'Permanent transfer of accountability for the asset' },
  { key: 'location', css: 'location', desc: 'Where the asset should normally be (compared with the observed location in Location History)' },
  { key: 'storage', css: 'location', desc: 'Kept in storage at a location' },
  { key: 'space', css: 'location', desc: 'Shared space where the asset should normally be' },
  { key: 'user', css: 'user', desc: 'Person who operates or uses the asset' },
  { key: 'shared', css: 'user', desc: 'Shared by several users or teams' },
];

/** Assignment Type of a record ('—' when the API record has none). */
export function roleOf(a: Pick<Assignment, 'role'>): string {
  return a.role || '—';
}

/** Employee HRMS reports as leaving; their open assignments must be reassigned. */
export interface HrmsExit {
  name: string;
  id: string;
  department: string;
  /** "YYYY-MM-DD" */
  lastDay: string;
  reason: string;
}

export interface AssignmentEvent {
  /** "YYYY-MM-DDTHH:mm" */
  at: string;
  action: string;
  by: string;
  note: string;
}

/** One row of the assignment list: one asset of an API assignment. */
export interface Assignment {
  /** Row key: "{assignmentId}|{assetRegistrationId}". */
  id: string;
  /** The API assignment (one assignment can hold several assets). */
  assignmentId: string;
  assignmentNumber: string;
  assetRegistrationId: string;
  assetName: string;
  assetType: string;
  kind: AssetKind;
  tag: string;
  serial: string;
  type: AssignmentType;
  /** Assignment Type (role) from the API; see roleOf(). */
  role: string;
  /** Employee name, department name or location name. */
  assignee: string;
  /** Job title, "Department" or the site the location belongs to. */
  assigneeSub: string;
  department: string;
  location: string;
  /** "YYYY-MM-DD" */
  from: string;
  /** "YYYY-MM-DD"; empty for an open-ended assignment. */
  to: string;
  status: AssignmentStatus;
  assignedBy: string;
  assignedByRole: string;
  /** "YYYY-MM-DDTHH:mm" */
  assignedOn: string;
  remarks: string;
  /** Extra facts captured by the Assign Asset wizard (vendor contact, work order, ...), shown in the details panel. */
  extra?: { label: string; value: string }[];
  /** Loaded from the event log when the History tab is opened. */
  history: AssignmentEvent[];
}

/** An asset that can be picked in the Assign Asset wizard. */
export interface PoolAsset {
  assetName: string;
  assetType: string;
  kind: AssetKind;
  tag: string;
  serial: string;
}

export type EntityKind = 'Vendor / Supplier' | 'Contractor' | 'Customer / Client' | 'Partner' | 'Project' | 'Cost Center' | 'Other';

/** External parties assets can be assigned to ("Assign to Other Entity"). */
export interface Entity {
  kind: EntityKind;
  name: string;
  contact: string;
  phone: string;
  email: string;
  location: string;
  /** People at the entity who can be made responsible for the assets. */
  people: string[];
}

export interface Employee {
  name: string;
  id: string;
  title: string;
  department: string;
  location: string;
}

/**
 * Directory of other entities for "Assign to Other Entity". The Asset API stores the entity's details on the
 * assignment and has no entity list yet, so this stays empty until one is served.
 */
export const ENTITIES: Entity[] = [];

/** Extra cost center choices; master data has no cost center list, so the pages list the employees' cost centers. */
export const COST_CENTERS: string[] = [];

export const TARGET_LABELS: Record<AssignmentType, string> = { Employee: 'Employee', Department: 'Department', Location: 'Location/Site', Other: 'Other Entity' };

const pad = (n: number, w = 2) => String(n).padStart(w, '0');

export const isoDate = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
export const stamp = (d: Date) => `${isoDate(d)}T${pad(d.getHours())}:${pad(d.getMinutes())}`;

const KIND_WORDS: [AssetKind, RegExp][] = [
  ['laptop', /laptop|notebook|macbook|thinkpad|latitude|elitebook/i],
  ['tablet', /tablet|ipad/i],
  ['phone', /phone|mobile|iphone|galaxy s/i],
  ['scanner', /scanner|barcode|rfid/i],
  ['projector', /projector/i],
  ['forklift', /forklift|pallet|material handling/i],
  ['card', /card|badge|access/i],
  ['monitor', /monitor|display|screen/i],
  ['camera', /camera|cctv/i],
  ['tool', /tool|drill|wrench|equipment/i],
];

/** Icon kind from the asset type / category / name text. */
export function kindOf(text: string): AssetKind {
  return KIND_WORDS.find(([, re]) => re.test(text))?.[0] ?? 'other';
}

export interface DepartmentManager {
  name: string;
  id: string;
  title: string;
  /** Where the manager sits. */
  location: string;
}

export interface LocationDetails {
  site: string;
  building: string;
  floor: string;
  room: string;
  costCenter: string;
}

/** A place in the Location / Site tree; sites carry the facts shown when one is picked. */
export interface SiteNode {
  name: string;
  kind: 'Country' | 'City' | 'Site' | 'Building';
  children?: SiteNode[];
  code?: string;
  type?: string;
  address?: string;
  building?: string;
  floors?: number;
}
