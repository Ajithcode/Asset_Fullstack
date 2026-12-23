/** Organizational locations (site > building > floor > zone) used by WIP operations. */

export type LocationLevel = 'Site' | 'Building' | 'Floor' | 'Zone';
export type LocationStatus = 'Active' | 'Inactive';
export type Criticality = 'Low' | 'Medium' | 'High';

export interface LocationRecord {
  /** API record id (absent until saved) */
  id?: string;
  code: string;
  name: string;
  level: LocationLevel;
  /** Code of the parent location ('' for a site). */
  parent: string;
  site: string;
  /** Facility type, e.g. Plant / Facility, Work Zone. */
  type: string;
  department: string;
  totalAssets: number;
  openJobs: number;
  status: LocationStatus;
  description: string;
  /** Floor area in square metres. */
  area: number;
  /** Headcount capacity. */
  capacity: number;
  layout: string;
  environment: string;
  criticality: Criticality;
  operationHours: string;
  allowJobExecution: boolean;
  trackMaterial: boolean;
  applicableInspection: boolean;
  restricted: boolean;
  activeJobs: number;
  resources: number;
  utilization: number;
}
