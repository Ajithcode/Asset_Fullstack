import { CircleCheck, ClipboardList, LucideIconData, Network, Target, Timer } from 'lucide-angular';
import { DurUnit, PolicyStatus, RecordType, SlaPriority } from '../common/sla-common.data';

/** Headline figures that come from the wider SLA history, not the policy list */
export const COMPLIANCE_RATE = '96.4%';
export const AVG_RESOLUTION = '3.6 hrs';

/** SLA Compliance (Last 30 Days) card */
export const COMPLIANCE_30D = { within: 1243, breached: 46, excluded: 21, total: 1310, rate: '96.4%' };

export interface FlowStep {
  label: string;
  sub?: string;
  icon: LucideIconData;
  detail: string;
}

/** SLA Flow (Incident Example) */
export const SLA_FLOW: FlowStep[] = [
  { label: 'Create', sub: 'Incident', icon: ClipboardList, detail: 'An incident is logged from the service desk, mobile app or an IoT alarm; the SLA clock starts at creation.' },
  { label: 'Apply', sub: 'SLA Policy', icon: Target, detail: 'The engine matches the business service, priority and record type to an active SLA policy and sets the response and resolution due times.' },
  { label: 'Track', sub: 'Response & Resolution', icon: Timer, detail: 'Response and resolution clocks run against the SLA calendar, pausing outside business hours and while on hold.' },
  { label: 'Escalate', sub: '(if target at risk)', icon: Network, detail: 'When the at-risk threshold is reached the escalation matrix notifies the team lead, then the service manager on breach.' },
  { label: 'Close', sub: '(within SLA)', icon: CircleCheck, detail: 'Closing the incident stops the clock and records whether it was met within SLA for compliance reporting.' }
];

export type DetailTab = 'details' | 'targets' | 'applicability' | 'escalation';
export const DETAIL_TABS: { key: DetailTab; label: string }[] = [
  { key: 'details', label: 'Details' },
  { key: 'targets', label: 'Targets' },
  { key: 'applicability', label: 'Applicability' },
  { key: 'escalation', label: 'Escalation' }
];

/** Create / edit SLA form */
export interface PolicyForm {
  name: string;
  service: string;
  priority: SlaPriority | '';
  respVal: number;
  respUnit: DurUnit;
  resVal: number;
  resUnit: DurUnit;
  applicableTo: RecordType[];
  status: PolicyStatus;
  description: string;
}

export const EMPTY_FORM: PolicyForm = {
  name: '',
  service: '',
  priority: '',
  respVal: 30,
  respUnit: 'min',
  resVal: 8,
  resUnit: 'hrs',
  applicableTo: [],
  status: 'Draft',
  description: ''
};

export const PAGE_SIZES = [5, 10, 25];
