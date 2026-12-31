import { mockOnly } from 'shared-ui';
import { AMCS } from '../cw.data';

export type CoverageType = 'Maintenance' | 'Parts' | 'Service' | 'Support' | 'Compliance' | 'Consumables';
export type CoverageStatus = 'In Coverage' | 'Partial' | 'Out of Coverage';

export interface CoverageItem {
  /** Site of the covering contract. */
  location: string;
  id: string;
  name: string;
  icon: number; // index into the component's icon list
  assetType: string;
  type: CoverageType;
  sla: string;
  included: boolean;
  status: CoverageStatus;
  contract: string;
  applicable: string;
  frequency: string;
  inclusions: string[];
  exclusions: string[];
  terms: string;
}

const STD_INCL = ['Scheduled maintenance visits', 'Labour and basic service tools', 'Standard consumables (as defined)', 'Maintenance checklist & report', 'System performance check'];
const STD_EXCL = ['Major component replacement', 'Physical damage / misuse', 'Upgrades or capacity expansion', 'Third-party alterations', 'Force majeure events'];

const c = (n: number, name: string, icon: number, assetType: string, type: CoverageType, sla: string, status: CoverageStatus, extra: Partial<CoverageItem> = {}): CoverageItem => ({
  id: 'c' + n, name, icon, assetType, type, sla, included: status !== 'Out of Coverage', status, location: '',
  contract: 'AMC-2026-0143', applicable: 'HVAC (Chiller/AHU) – 12 Units', frequency: 'Quarterly',
  inclusions: STD_INCL, exclusions: STD_EXCL,
  terms: 'Covers preventive maintenance for 12 months with onsite response within 4 hours, as per agreed SLA. Detailed terms are available in the contract.',
  ...extra
});

const BASE: Omit<CoverageItem, 'location'>[] = [
  c(1, 'Preventive Maintenance (PM)', 0, 'HVAC (Chiller/AHU)', 'Maintenance', 'Onsite ≤ 4 Hours', 'In Coverage'),
  c(2, 'Corrective Maintenance (CM)', 1, 'HVAC, Electrical', 'Maintenance', 'Onsite ≤ 4 Hours', 'In Coverage', {
    applicable: 'HVAC, Electrical – 18 Units', frequency: 'On demand',
    terms: 'Covers breakdown repair, fault diagnosis and restoration with onsite response within 4 hours of a logged call.'
  }),
  c(3, 'Spare Parts (Standard)', 2, 'All Covered Assets', 'Parts', 'Supply ≤ 2 Working Days', 'In Coverage', {
    applicable: 'All covered assets – 42 Units', frequency: 'As required',
    inclusions: ['Filters, belts and gaskets', 'Contactors and relays', 'Sensors and thermostats', 'Standard lubricants', 'Fuses and minor electricals'],
    exclusions: ['Compressors and motors', 'Control boards (OEM only)', 'Cosmetic panels', 'Parts damaged by misuse', 'Special-order imports'],
    terms: 'Standard spare parts are supplied free of charge within 2 working days. Major components are quoted separately.'
  }),
  c(4, 'Labour & Service Visits', 3, 'All Covered Assets', 'Service', 'As Per Contract', 'In Coverage', {
    applicable: 'All covered assets – 42 Units', frequency: 'Per visit',
    terms: 'Unlimited labour for scheduled and breakdown visits during normal service hours; after-hours visits charged at rate card.'
  }),
  c(5, '24×7 Helpdesk & Remote Support', 4, 'All Assets', 'Support', 'Response ≤ 15 Minutes', 'In Coverage', {
    applicable: 'All assets – 64 Units', frequency: 'Continuous',
    inclusions: ['24×7 phone and portal helpdesk', 'Remote diagnostics', 'Ticket tracking and updates', 'Escalation management', 'Monthly service report'],
    exclusions: ['Onsite visits (see CM)', 'Training sessions', 'Non-contract assets', 'Third-party software support', 'Force majeure events'],
    terms: 'Helpdesk acknowledges every call within 15 minutes, 24 hours a day, including public holidays.'
  }),
  c(6, 'Onsite Response', 5, 'All Assets', 'Support', 'Onsite ≤ 4 Hours', 'In Coverage', {
    applicable: 'All assets – 64 Units', frequency: 'On demand',
    terms: 'An engineer is onsite within 4 hours of a priority call across all contracted sites.'
  }),
  c(7, 'Calibration', 6, 'Sensors & Meters', 'Compliance', 'As per Schedule', 'Partial', {
    applicable: 'Sensors & Meters – 20 Units', frequency: 'Annual',
    inclusions: ['Annual calibration visit', 'Calibration certificate', 'Minor adjustment'],
    exclusions: ['Replacement of failed sensors', 'Re-calibration after misuse', 'Third-party accredited labs', 'Reference standards cost', 'Force majeure events'],
    terms: 'Calibration covered for critical sensors only. Non-critical meters are chargeable at the agreed rate card.'
  }),
  c(8, 'Consumables', 7, 'Filters, Oils, Belts', 'Consumables', 'As per List', 'Out of Coverage', {
    applicable: 'Filters, Oils, Belts – 30 Units', frequency: 'As required',
    inclusions: [],
    exclusions: ['Filters and belts', 'Oils and lubricants', 'Refrigerant top-up', 'Cleaning materials', 'Any consumable not on the approved list'],
    terms: 'Consumables are excluded from this contract and billed on actuals unless listed in the approved consumables schedule.'
  })
];

const EXTRA: [string, number, string, CoverageType, string, string, CoverageStatus, string][] = [
  ['Electrical Safety Inspection', 6, 'Electrical Panels', 'Compliance', 'As per Schedule', 'Semi-annual', 'In Coverage', 'AMC-2026-0142'],
  ['Fire System Testing', 6, 'Fire Alarm, Sprinklers', 'Compliance', 'As per Schedule', 'Quarterly', 'In Coverage', 'AMC-2026-0150'],
  ['Forklift Servicing', 0, 'Forklifts & Pallet Jacks', 'Maintenance', 'Onsite ≤ 2 Hours', 'Monthly', 'In Coverage', 'AMC-2026-0139'],
  ['Generator Load Test', 0, 'Generators', 'Maintenance', 'As per Schedule', 'Monthly', 'In Coverage', 'AMC-2026-0119'],
  ['UPS Battery Replacement', 2, 'UPS Systems', 'Parts', 'Supply ≤ 5 Working Days', 'As required', 'Partial', 'AMC-2026-0151'],
  ['Fire Pump Overhaul', 1, 'Fire Pumps', 'Maintenance', 'Onsite ≤ 6 Hours', 'Annual', 'In Coverage', 'AMC-2026-0142'],
  ['Remote Monitoring (IoT)', 4, 'IoT Gateways', 'Support', 'Response ≤ 30 Minutes', 'Continuous', 'In Coverage', 'AMC-2026-0143'],
  ['Software Updates', 4, 'IoT Gateways', 'Support', 'As per Release', 'Quarterly', 'Out of Coverage', 'AMC-2026-0143']
];

const GENERATED: Omit<CoverageItem, 'location'>[] = Array.from({ length: 40 }, (_, i) => {
  const [name, icon, asset, type, sla, freq, status, contract] = EXTRA[i % EXTRA.length];
  // 40 rows: 30 In Coverage, 5 Partial, 5 Out of Coverage (with 8 base rows → 36 / 6 / 6)
  const st: CoverageStatus = i % 8 === 4 ? 'Partial' : i % 8 === 7 ? 'Out of Coverage' : 'In Coverage';
  const n = 9 + i;
  return c(n, i < EXTRA.length ? name : `${name} – Zone ${Math.floor(i / EXTRA.length) + 1}`, icon, asset, type, sla, st, {
    contract, frequency: freq, applicable: `${asset} – ${4 + (i % 9)} Units`,
    inclusions: st === 'Out of Coverage' ? [] : STD_INCL
  });
});

/** Contract numbers used in the rows above, pointed at the sample AMC contracts (by position). */
const CONTRACT_OF: Record<string, number> = { 'AMC-2026-0143': 0, 'AMC-2026-0142': 1, 'AMC-2026-0139': 2, 'AMC-2026-0128': 3, 'AMC-2026-0119': 4, 'AMC-2026-0151': 5, 'AMC-2026-0150': 0 };
const contractNo = (ref: string): string => AMCS[CONTRACT_OF[ref] ?? 0]?.no ?? ref;

export const COVERAGE: CoverageItem[] = mockOnly(() => [...BASE, ...GENERATED].map((x) => { const no = contractNo(x.contract); return { ...x, contract: no, location: AMCS.find((a) => a.no === no)?.location ?? '' }; }), []);

export const TERM_TEMPLATES = mockOnly(() => [
  { name: 'Standard AMC Terms', clauses: 14, used: 18 },
  { name: 'Comprehensive AMC Terms', clauses: 18, used: 9 },
  { name: 'Warranty Terms (OEM)', clauses: 11, used: 12 },
  { name: 'Extended Warranty Terms', clauses: 12, used: 4 },
  { name: 'Helpdesk & Remote Support', clauses: 8, used: 6 },
  { name: 'Calibration & Compliance', clauses: 9, used: 3 }
], []);

export const TERM_CLAUSES = mockOnly(() => [
  { ref: '4.1', title: 'Service Hours', body: 'Normal service hours are 08:00–18:00, Monday to Saturday. After-hours support is chargeable per the rate card.' },
  { ref: '5.2', title: 'Response & Resolution', body: 'Vendor shall respond onsite within the SLA time of each priority class from the time the call is logged.' },
  { ref: '6.1', title: 'Parts & Consumables', body: 'Standard spare parts are included. Consumables not on the approved list are billed on actuals.' },
  { ref: '7.3', title: 'Exclusions', body: 'Damage from misuse, third-party alteration, force majeure and unauthorised modification is not covered.' },
  { ref: '9.1', title: 'Renewal & Termination', body: 'Contract renews on written agreement. Either party may terminate with 90 days notice.' }
], []);

export const COVERAGE_TYPES: CoverageType[] = ['Maintenance', 'Parts', 'Service', 'Support', 'Compliance', 'Consumables'];
export const typeClass = (t: string) => 'ty-' + t.toLowerCase();
export const covClass = (s: string) => (s === 'In Coverage' ? 'ok' : s === 'Partial' ? 'warn' : 'bad');
