/** Alerts raised across assets, jobs, operations and IoT, plus the rules that raise them. */
export type AlertSeverity = 'Critical' | 'High' | 'Medium' | 'Low';
export type AlertStatus = 'Open' | 'In Progress' | 'Acknowledged' | 'Resolved';
export type AlertCategory = 'IoT / Tracking' | 'Maintenance' | 'SLA / Delay' | 'Compliance' | 'Operations' | 'Others';

export interface Alert {
  id: string;
  title: string;
  detail: string;
  category: AlertCategory;
  severity: AlertSeverity;
  relatedTo: string;
  location: string;
  /** Local date-time yyyy-MM-ddTHH:mm */
  at: string;
  status: AlertStatus;
}

export interface AlertRule {
  name: string;
  condition: string;
  enabled: boolean;
  severity: AlertSeverity;
  category: AlertCategory;
}

export interface Channel {
  key: string;
  label: string;
  enabled: boolean;
}
