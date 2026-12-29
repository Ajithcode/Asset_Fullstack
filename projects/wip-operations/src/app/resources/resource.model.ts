/** People, equipment, tools and facilities that WIP jobs book. */

export type ResourceType = 'Person' | 'Equipment' | 'Tool' | 'Facility';
export type Availability = 'Available' | 'On Job' | 'In Use' | 'On Leave' | 'In Maintenance';
export type DayState = 'Available' | 'Assigned' | 'On Leave';

export interface Certification {
  name: string;
  number: string;
  validUntil: string;
  status: 'Valid' | 'Expiring' | 'Expired';
}

export interface Allocation {
  job: string;
  task: string;
  start: string;
  end: string;
  /** Share of the resource's time, percent. */
  allocation: number;
}

export interface ResourceRecord {
  /** Server id (GUID) of the resource master row. */
  id?: string;
  code: string;
  name: string;
  type: ResourceType;
  category: string;
  role: string;
  department: string;
  location: string;
  reportingTo: string;
  contact: string;
  email: string;
  status: 'Active' | 'Inactive';
  availability: Availability;
  /** Percent of available hours booked this month. */
  utilization: number;
  skills: string[];
  certifications: Certification[];
  /** Seven days starting at the schedule start date. */
  schedule: DayState[];
  allocations: Allocation[];
  assignedHours: number;
  availableHours: number;
  productiveHours: number;
  efficiency: number;
  costType: string;
  hourlyRate: number;
  overtimeRate: number;
  costCenter: string;
  /** Asset the resource stands for (equipment / tool), from the resource master. */
  assetId?: string;
  assetName?: string;
}
