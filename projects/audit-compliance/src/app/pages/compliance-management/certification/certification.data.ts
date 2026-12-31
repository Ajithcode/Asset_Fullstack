import { BadgeCheck, Landmark, Leaf, Radiation, ShieldCheck, Utensils } from 'lucide-angular';
import { Cm1LogoSpec, addMonthsIso } from '../cm1-common';
import { rdIso, rdLabel, mockOnly } from 'shared-ui';
import { LIVE, today } from '../../../api/ac-api';

export type CertStatus = 'Valid' | 'Expiring' | 'Expired' | 'Under Renewal';
export type RenewalStatus = 'Not Started' | 'In Progress' | 'Submitted' | 'Completed';

export interface Certification {
  /** Record id; live data only */
  key?: string;
  id: string;
  certNo: string;
  name: string;
  subtitle: string;
  type: string;
  issuer: string;
  scope: string;
  site: string;
  owner: string;
  issueDate: string;
  validUntil: string;
  status: CertStatus;
  renewal: RenewalStatus;
  openNc: number;
  linkedAssets: number;
  documents: number;
}

export interface HistoryEntry {
  at: string;
  text: string;
  by: string;
}

/** Reference "today" of the sample certificates (days remaining are counted from it); the real one with live data */
export const REF_TODAY = LIVE ? today() : rdIso('2026-11-24');

export const STATUSES: CertStatus[] = ['Valid', 'Expiring', 'Expired', 'Under Renewal'];
export const RENEWAL_STATUSES: RenewalStatus[] = ['Not Started', 'In Progress', 'Submitted', 'Completed'];
export const TYPES = ['Quality', 'Environment', 'Health & Safety', 'Equipment', 'Regulatory', 'Operational', 'Energy'];
export const SITES = ['All Sites', 'Tech Park Office', 'Central Warehouse', 'Riverside Plant'];
export const OWNERS = ['Compliance Team', 'Facility Manager', 'HSE Officer', 'Maintenance Lead', 'Quality Manager', 'Fire Safety Officer'];

export const TYPE_TONE: Record<string, string> = {
  Quality: 'purple', Environment: 'green', 'Health & Safety': 'amber', Equipment: 'blue', Regulatory: 'purple', Operational: 'grey', Energy: 'teal'
};

const ISSUER_LOGOS: Record<string, Cm1LogoSpec> = {
  ISO: { text: 'ISO', tone: 'blue', round: true },
  'TÜV SÜD': { text: 'TÜV', tone: 'navy', round: true },
  'Fire & Emergency Services': { icon: ShieldCheck, tone: 'gold' },
  'HACCP Int.': { text: 'HACCP', tone: 'teal', round: true },
  'Bureau Veritas': { text: 'BV', tone: 'red', round: true },
  Intertek: { text: 'ITK', tone: 'navy', round: true },
  MC: { icon: Landmark, tone: 'red' },
  SQCC: { icon: BadgeCheck, tone: 'purple' },
  SRSB: { icon: Radiation, tone: 'gold' },
  USGBC: { icon: Leaf, tone: 'green' },
  ADAFSA: { icon: Utensils, tone: 'teal' }
};
export const ISSUERS = Object.keys(ISSUER_LOGOS);

export function issuerLogo(issuer: string): Cm1LogoSpec {
  return ISSUER_LOGOS[issuer] ?? { text: issuer.slice(0, 3).toUpperCase(), tone: 'purple', round: true };
}

function cert(
  n: number, certNo: string, name: string, subtitle: string, type: string, issuer: string, scope: string, site: string, owner: string,
  issueDate: string, validUntil: string, status: CertStatus, renewal: RenewalStatus, linkedAssets: number, documents: number
): Certification {
  return { id: `CERT-${String(n).padStart(4, '0')}`, certNo, name, subtitle, type, issuer, scope, site, owner, issueDate, validUntil, status, renewal, openNc: 0, linkedAssets, documents };
}

/** The six certificates shown in the design */
const FEATURED: Certification[] = [
  cert(1, 'QMS-9001-77421', 'ISO 9001:2015', 'Quality Management System Certification', 'Quality', 'ISO', 'Operations (All Sites)', 'All Sites', 'Compliance Team',
    rdIso('2024-03-15'), rdIso('2027-03-14'), 'Valid', 'Not Started', 24, 3),
  cert(2, 'EMS-14001-55210', 'ISO 14001:2015', 'Environmental Management System Certification', 'Environment', 'ISO', 'Facilities & Assets', 'All Sites', 'HSE Officer',
    rdIso('2024-01-21'), rdIso('2027-01-20'), 'Valid', 'Not Started', 38, 4),
  cert(3, 'OHS-45001-31877', 'ISO 45001:2018', 'Occupational Health & Safety Certification', 'Health & Safety', 'ISO', 'Workplace & Operations', 'All Sites', 'HSE Officer',
    rdIso('2023-12-06'), rdIso('2026-12-05'), 'Expiring', 'In Progress', 52, 3),
  cert(4, 'TUV-EQ-20931', 'TÜV Equipment Safety', 'Critical Equipment Safety Certification', 'Equipment', 'TÜV SÜD', 'Critical Equipment', 'Tech Park Office', 'Maintenance Lead',
    rdIso('2025-02-23'), rdIso('2027-02-22'), 'Valid', 'Not Started', 16, 2),
  cert(5, 'FES-NOC-48812', 'FIRE SERVICES NOC', 'Fire Safety No Objection Certificate', 'Regulatory', 'Fire & Emergency Services', 'Fire Safety Systems', 'Tech Park Office', 'Fire Safety Officer',
    rdIso('2025-12-01'), rdIso('2026-11-30'), 'Expiring', 'Submitted', 41, 2),
  cert(6, 'HACCP-FS-11094', 'HACCP Certification', 'Food Safety Hazard Analysis Certification', 'Operational', 'HACCP Int.', 'Canteen & Food Services', 'Riverside Plant', 'Quality Manager',
    rdIso('2025-04-19'), rdIso('2027-04-18'), 'Valid', 'Not Started', 9, 3)
];

/** Templates for the remaining asset / facility certificates */
const TEMPLATES: { name: string; sub: string; prefix: string; type: string; issuer: string; scope: string; years: number }[] = [
  { name: 'Lift Inspection Certificate', sub: 'Thorough examination of passenger lift', prefix: 'LIFT', type: 'Equipment', issuer: 'TÜV SÜD', scope: 'Passenger Lift', years: 1 },
  { name: 'Pressure Vessel Certificate', sub: 'Pressure system written scheme examination', prefix: 'PV', type: 'Equipment', issuer: 'Bureau Veritas', scope: 'Air Receiver', years: 1 },
  { name: 'Fire Alarm System Certificate', sub: 'Fire detection & alarm system approval', prefix: 'FAS', type: 'Regulatory', issuer: 'Fire & Emergency Services', scope: 'Fire Alarm Panel', years: 1 },
  { name: 'Generator Load Bank Test', sub: 'Standby generator performance certificate', prefix: 'GEN', type: 'Equipment', issuer: 'Intertek', scope: 'Diesel Generator', years: 1 },
  { name: 'Weighbridge Calibration', sub: 'Legal metrology verification certificate', prefix: 'CAL', type: 'Equipment', issuer: 'SQCC', scope: 'Weighbridge', years: 1 },
  { name: 'Water Tank Disinfection', sub: 'Potable water tank cleaning certificate', prefix: 'WTD', type: 'Operational', issuer: 'MC', scope: 'Water Tank', years: 1 },
  { name: 'Food Establishment Permit', sub: 'Food safety authority permit', prefix: 'FEP', type: 'Operational', issuer: 'ADAFSA', scope: 'Canteen', years: 1 },
  { name: 'Radiation Source Licence', sub: 'X-ray equipment operating licence', prefix: 'RAD', type: 'Regulatory', issuer: 'SRSB', scope: 'X-Ray Unit', years: 2 },
  { name: 'LEED O+M Certification', sub: 'Green building operations rating', prefix: 'LEED', type: 'Energy', issuer: 'USGBC', scope: 'Building', years: 3 },
  { name: 'ISO 50001:2018', sub: 'Energy Management System Certification', prefix: 'ENMS', type: 'Energy', issuer: 'ISO', scope: 'Energy Systems', years: 3 },
  { name: 'Lifting Gear Certificate', sub: 'Slings, shackles & hoists examination', prefix: 'LG', type: 'Health & Safety', issuer: 'Bureau Veritas', scope: 'Lifting Gear Set', years: 1 },
  { name: 'Electrical Installation Certificate', sub: 'Periodic inspection & test report', prefix: 'EIC', type: 'Health & Safety', issuer: 'Intertek', scope: 'Main LV Panel', years: 2 },
  { name: 'Sprinkler System Certificate', sub: 'Water-based fire protection approval', prefix: 'SPK', type: 'Regulatory', issuer: 'Fire & Emergency Services', scope: 'Sprinkler Riser', years: 1 }
];

/** Status of each generated certificate, in order (42 valid, 4 expiring, 4 expired, 2 under renewal) */
function generatedStatus(i: number): CertStatus {
  if ([5, 17, 29, 41].includes(i)) return 'Expiring';
  if ([9, 22, 35, 48].includes(i)) return 'Expired';
  if ([13, 44].includes(i)) return 'Under Renewal';
  return 'Valid';
}

function shiftDays(iso: string, days: number): string {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

const GENERATED: Certification[] = Array.from({ length: TEMPLATES.length ? 52 : 0 }, (_, i) => {
  const t = TEMPLATES[i % TEMPLATES.length]!;
  const unit = Math.floor(i / TEMPLATES.length) + 1;
  const status = generatedStatus(i);
  const offset = status === 'Expired' ? -(12 + (i * 7) % 90) : status === 'Expiring' ? 15 + (i * 11) % 70 : status === 'Under Renewal' ? -(3 + i % 10) : 100 + (i * 37) % 600;
  const validUntil = shiftDays(REF_TODAY, offset);
  const site = SITES[1 + (i % (SITES.length - 1))]!;
  const c = cert(
    7 + i, `${t.prefix}-${String(20000 + i * 389).slice(-5)}`, `${t.name}${t.years === 3 ? '' : ` – ${t.prefix}-${String(unit).padStart(2, '0')}`}`, t.sub, t.type, t.issuer,
    `${t.scope} ${String(unit).padStart(2, '0')}`, site, OWNERS[i % OWNERS.length]!, addMonthsIso(validUntil, -12 * t.years), validUntil, status,
    status === 'Under Renewal' ? 'In Progress' : status === 'Expiring' ? (i % 2 ? 'Not Started' : 'In Progress') : status === 'Expired' ? 'Not Started' : 'Not Started',
    1 + (i * 3) % 12, 1 + (i % 3)
  );
  c.openNc = status === 'Expired' ? 1 : i % 9 === 0 ? 1 : 0;
  return c;
});

export const CERTIFICATIONS: Certification[] = mockOnly(() => [...FEATURED, ...GENERATED], []);

export const HISTORY_SEED: Record<string, HistoryEntry[]> = {
  'CERT-0001': [
    { at: rdLabel('15 Mar 2024'), text: 'Certificate issued after stage 2 audit', by: 'ISO Registrar' },
    { at: rdLabel('12 Mar 2025'), text: 'Surveillance audit 1 – no major findings', by: 'Compliance Team' },
    { at: rdLabel('10 Mar 2026'), text: 'Surveillance audit 2 – 2 minor findings closed', by: 'Compliance Team' }
  ]
};

export function historyOf(c: Certification): HistoryEntry[] {
  return HISTORY_SEED[c.id] ?? [
    { at: dateLabelOf(c.issueDate), text: 'Certificate issued', by: c.issuer },
    { at: dateLabelOf(addMonthsIso(c.issueDate, 6)), text: 'Certificate uploaded and linked to assets', by: c.owner }
  ];
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
function dateLabelOf(iso: string): string {
  const [y, m, d] = iso.split('-').map(Number);
  return `${String(d).padStart(2, '0')} ${MONTHS[(m ?? 1) - 1]} ${y}`;
}

export interface CertForm {
  certNo: string;
  name: string;
  subtitle: string;
  type: string;
  issuer: string;
  scope: string;
  site: string;
  owner: string;
  issueDate: string;
  validUntil: string;
}

export const EMPTY_CERT: CertForm = {
  certNo: '', name: '', subtitle: '', type: '', issuer: 'ISO', scope: '', site: 'All Sites', owner: 'Compliance Team', issueDate: REF_TODAY, validUntil: addMonthsIso(REF_TODAY, 36)
};
