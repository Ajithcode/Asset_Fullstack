/** Service level agreements for jobs, maintenance, inspection and operations. */

export type SlaType = 'Maintenance' | 'Inspection' | 'Operations' | 'Service Request';
export type SlaPriority = 'Low' | 'Medium' | 'High' | 'Critical';
export type SlaStatus = 'Active' | 'Inactive' | 'Expired';
export type ApplicableFor = 'Breakdown (Unplanned)' | 'Preventive' | 'Inspection';

export interface SlaRule {
  stage: 'Response Time' | 'Acknowledgement' | 'Resolution Time' | 'Closure Time';
  /** Target in minutes. */
  targetMin: number;
  measureFrom: string;
  businessHours: string;
}

export interface SlaEscalation {
  level: number;
  /** Minutes the SLA may stay unmet before this level fires. */
  afterMin: number;
  escalateTo: string;
  email: boolean;
  push: boolean;
}

export interface SlaRecord {
  code: string;
  name: string;
  type: SlaType;
  category: string;
  /** Short scope shown in the table, e.g. "All Equipment". */
  applicableTo: string;
  priority: SlaPriority;
  /** Response / resolution targets in minutes, shown in the table. */
  responseMin: number;
  resolutionMin: number;
  /** Month-to-date compliance, percent. */
  compliance: number;
  status: SlaStatus;
  owner: string;
  description: string;
  /** Contract end date yyyy-MM-dd; drives "expiring in 30 days". */
  validUntil: string;
  rules: SlaRule[];
  assetTypes: string[];
  locations: string[];
  departments: string[];
  applicableFor: ApplicableFor[];
  escalations: SlaEscalation[];
  totalTickets: number;
  breached: number;
  avgResponseMin: number;
  avgResolutionMin: number;
}
