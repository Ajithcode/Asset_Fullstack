/** Key performance indicator definitions for WIP / Operations. */
export type KpiStatus = 'Active' | 'Paused' | 'Inactive';
export type KpiCategory = 'Production / Output' | 'Maintenance' | 'Operations (WIP)' | 'Asset Performance' | 'SLA & Service';
/** How the latest reading compares with the target. */
export type KpiHealth = 'on-track' | 'within' | 'below' | 'no-data';

export interface Kpi {
  code: string;
  name: string;
  /** One of KpiCategory or a category the API added. */
  category: string;
  metric: string;
  /** Target as a percentage, shown as "≥ n%" */
  target: number;
  /** Lower bound of the amber band, in percent */
  amberFrom: number;
  assignedTo: string;
  status: KpiStatus;
  health: KpiHealth;
  description: string;
}
