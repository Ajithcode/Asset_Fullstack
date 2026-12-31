import { HardHat, Landmark, Leaf, Radiation, ShieldCheck, Zap, Building2 } from 'lucide-angular';
import { Cm1LogoSpec, addMonthsIso } from '../cm1-common';
import { mockOnly, rdIso } from 'shared-ui';
import { LIVE, today } from '../../../api/ac-api';

export type StdStatus = 'Compliant' | 'Partial' | 'Non-Compliant';
export type Lifecycle = 'Current' | 'Obsolete' | 'Expired';
export type ReqStatus = StdStatus | 'Not Applicable';

export interface Standard {
  /** Record id; live data only */
  key?: string;
  code: string;
  name: string;
  category: string;
  version: string;
  status: StdStatus;
  lifecycle: Lifecycle;
  effective: string;
  nextReview: string;
  owner: string;
  issuer: string;
  description: string;
  applicability: string[];
  /** Requirement counts: compliant, partial, non-compliant, not applicable */
  req: [number, number, number, number];
  linkedAssets: number;
  documents: number;
}

export interface Requirement {
  clause: string;
  title: string;
  status: ReqStatus;
  evidence: string;
}

export interface ComplianceCheck {
  id: string;
  date: string;
  by: string;
  score: number;
  result: StdStatus;
}

export interface StdDocument {
  name: string;
  type: string;
  updated: string;
  /** Where the file is kept; live data only */
  url?: string;
}

export const TODAY_ISO = LIVE ? today() : rdIso('2026-12-02');
export const STATUSES: StdStatus[] = ['Compliant', 'Partial', 'Non-Compliant'];

export const CATEGORY_TONE: Record<string, string> = {
  'Asset Management': 'purple', Environment: 'green', 'Health & Safety': 'amber', 'Fire Safety': 'red', 'Facilities & Assets': 'blue',
  Quality: 'teal', Energy: 'green', 'Information Security': 'grey', 'Risk & Continuity': 'purple', 'Food Safety': 'teal', Electrical: 'blue',
  'HVAC & MEP': 'blue'
};
export const CATEGORIES = Object.keys(CATEGORY_TONE);

export const ASSET_CLASSES = ['Buildings', 'MEP Systems', 'Fire Systems', 'Electrical', 'Fleet', 'Medical Equip.', 'IT & Data'];

/** Which asset classes a category applies to (Applicability Mapping) */
export const CATEGORY_CLASSES: Record<string, string[]> = {
  'Asset Management': ASSET_CLASSES,
  Environment: ['Buildings', 'MEP Systems', 'Fleet'],
  'Health & Safety': ['Buildings', 'MEP Systems', 'Fire Systems', 'Electrical', 'Fleet', 'Medical Equip.'],
  'Fire Safety': ['Buildings', 'Fire Systems'],
  'Facilities & Assets': ['Buildings', 'MEP Systems', 'Electrical'],
  Quality: ASSET_CLASSES,
  Energy: ['Buildings', 'MEP Systems', 'Electrical'],
  'Information Security': ['IT & Data'],
  'Risk & Continuity': ['Buildings', 'Electrical', 'IT & Data'],
  'Food Safety': ['Buildings', 'MEP Systems'],
  Electrical: ['Electrical', 'MEP Systems'],
  'HVAC & MEP': ['MEP Systems', 'Buildings']
};

const ISSUER_LOGOS: Record<string, Cm1LogoSpec> = {
  ISO: { text: 'ISO', tone: 'blue', round: true },
  NFPA: { text: 'NFPA', tone: 'red', round: true },
  OSHA: { text: 'OSHA', tone: 'navy', round: true },
  MC: { icon: Landmark, tone: 'red' },
  FES: { icon: ShieldCheck, tone: 'red' },
  CBA: { icon: Building2, tone: 'gold' },
  PUA: { icon: Zap, tone: 'blue' },
  OSHC: { icon: HardHat, tone: 'gold' },
  SRSB: { icon: Radiation, tone: 'gold' },
  ASHRAE: { text: 'ASH', tone: 'navy', round: true },
  ASME: { text: 'ASME', tone: 'navy', round: true },
  CEN: { text: 'CEN', tone: 'blue', round: true },
  IEC: { text: 'IEC', tone: 'navy', round: true },
  BSI: { text: 'BSI', tone: 'navy', round: true },
  Codex: { text: 'HACCP', tone: 'teal', round: true },
  USGBC: { icon: Leaf, tone: 'green' },
  DPM: { icon: Leaf, tone: 'green' }
};

export function issuerLogo(issuer: string): Cm1LogoSpec {
  return ISSUER_LOGOS[issuer] ?? { text: issuer.slice(0, 3).toUpperCase(), tone: 'purple', round: true };
}

const DESCRIPTIONS: Record<string, string> = {
  'Asset Management': 'Specifies requirements for an asset management system (AMS) to manage the lifecycle, performance, risk and value of assets.',
  Environment: 'Sets out requirements to control environmental aspects, reduce emissions and waste, and meet environmental obligations.',
  'Health & Safety': 'Defines requirements to prevent work-related injury and ill health and to provide safe and healthy workplaces.',
  'Fire Safety': 'Prescribes selection, installation, inspection, testing and maintenance of fire protection systems and equipment.',
  'Facilities & Assets': 'Defines operation, inspection and maintenance obligations for buildings, building services and facilities.',
  Quality: 'Specifies requirements for a quality management system that consistently delivers conforming products and services.',
  Energy: 'Sets requirements to establish, operate and improve energy performance, efficiency and consumption reporting.',
  'Information Security': 'Specifies requirements to establish, operate and improve an information security management system.',
  'Risk & Continuity': 'Provides principles and requirements to identify risks and keep critical operations running during disruption.',
  'Food Safety': 'Defines hygiene and hazard controls for food preparation areas, cold storage and catering equipment.',
  Electrical: 'Defines safe design, inspection, testing and preventive maintenance of electrical installations and equipment.',
  'HVAC & MEP': 'Defines minimum inspection, maintenance and performance requirements for HVAC and building services.'
};

const APPLICABILITY: Record<string, string[]> = {
  'Asset Management': ['All physical and operational assets', 'Maintenance, lifecycle and risk management', 'Asset records, performance and improvement', 'Applicable across all sites and facilities'],
  Environment: ['Sites with environmental aspects', 'Waste, emissions and refrigerants', 'Energy and water consumption', 'Contractors working on site'],
  'Health & Safety': ['All employees and contractors', 'Workplaces, plant and equipment', 'Hazard identification and risk control', 'Incident reporting and investigation'],
  'Fire Safety': ['Fire extinguishers, sprinklers and alarms', 'Emergency exits and lighting', 'Inspection, testing & maintenance records', 'All occupied buildings'],
  'Facilities & Assets': ['Buildings and building services', 'Planned preventive maintenance', 'Statutory inspections', 'Facility operating permits'],
  Quality: ['All service delivery processes', 'Document and record control', 'Internal audits and management review', 'Corrective actions and improvement'],
  Energy: ['Energy-consuming assets and systems', 'Metering and consumption data', 'Energy performance indicators', 'Efficiency improvement projects'],
  'Information Security': ['IT systems and data centres', 'CMMS and asset data', 'Access control and backups', 'Supplier security'],
  'Risk & Continuity': ['Critical assets and services', 'Business impact analysis', 'Emergency power and redundancy', 'Recovery testing'],
  'Food Safety': ['Kitchens, canteens and food stores', 'Cold chain equipment', 'Cleaning and pest control', 'Food handler training'],
  Electrical: ['LV / HV switchgear and panels', 'Generators and UPS', 'Thermography and testing', 'Electrical permits to work'],
  'HVAC & MEP': ['Chillers, AHUs and FCUs', 'Cooling towers and pumps', 'Indoor air quality', 'Filter and coil maintenance']
};

type Row = [string, string, string, string, StdStatus, string, string, string, string, Lifecycle?];

const ROWS: Row[] = mockOnly((): Row[] => [
  ['ISO 55001', 'ISO 55001 – Asset Management System', 'Asset Management', 'v2014', 'Compliant', rdIso('2014-01-15'), rdIso('2027-01-15'), 'Asset Management Team', 'ISO'],
  ['ISO 14001', 'ISO 14001 – Environmental Management System', 'Environment', 'v2015', 'Compliant', rdIso('2015-09-15'), rdIso('2027-09-15'), 'HSE Team', 'ISO'],
  ['ISO 45001', 'ISO 45001 – Occupational Health & Safety', 'Health & Safety', 'v2018', 'Partial', rdIso('2018-03-12'), rdIso('2026-12-20'), 'HSE Team', 'ISO'],
  ['NFPA 10', 'NFPA 10 – Portable Fire Extinguishers', 'Fire Safety', 'v2022', 'Compliant', rdIso('2022-01-01'), rdIso('2027-06-30'), 'Fire Safety Officer', 'NFPA'],
  ['MC-BOM', 'MC Building Operation & Maintenance Code', 'Facilities & Assets', 'v2024', 'Non-Compliant', rdIso('2024-02-01'), rdIso('2026-12-15'), 'Facility Manager', 'MC'],
  ['OSHA', 'OSHA – Workplace Safety Standards', 'Health & Safety', 'v2020', 'Partial', rdIso('2020-05-01'), rdIso('2027-05-01'), 'HSE Team', 'OSHA'],
  ['ISO 9001', 'ISO 9001 – Quality Management System', 'Quality', 'v2015', 'Compliant', rdIso('2015-09-15'), rdIso('2027-03-14'), 'Quality Manager', 'ISO'],
  ['ISO 50001', 'ISO 50001 – Energy Management System', 'Energy', 'v2018', 'Compliant', rdIso('2018-08-21'), rdIso('2027-08-21'), 'Energy Manager', 'ISO'],
  ['ISO 41001', 'ISO 41001 – Facility Management System', 'Facilities & Assets', 'v2018', 'Compliant', rdIso('2018-04-24'), rdIso('2027-04-24'), 'Facility Manager', 'ISO'],
  ['ISO 27001', 'ISO/IEC 27001 – Information Security Management', 'Information Security', 'v2022', 'Compliant', rdIso('2022-10-25'), rdIso('2027-10-25'), 'IT Security Lead', 'ISO'],
  ['ISO 22301', 'ISO 22301 – Business Continuity Management', 'Risk & Continuity', 'v2019', 'Compliant', rdIso('2019-10-30'), rdIso('2027-02-28'), 'Risk Manager', 'ISO'],
  ['ISO 31000', 'ISO 31000 – Risk Management Guidelines', 'Risk & Continuity', 'v2018', 'Compliant', rdIso('2018-02-15'), rdIso('2027-02-15'), 'Risk Manager', 'ISO'],
  ['ISO 19011', 'ISO 19011 – Auditing Management Systems', 'Quality', 'v2018', 'Compliant', rdIso('2018-07-01'), rdIso('2027-07-01'), 'Quality Manager', 'ISO'],
  ['ISO 22000', 'ISO 22000 – Food Safety Management', 'Food Safety', 'v2018', 'Compliant', rdIso('2018-06-19'), rdIso('2027-06-19'), 'Catering Supervisor', 'ISO'],
  ['NFPA 13', 'NFPA 13 – Installation of Sprinkler Systems', 'Fire Safety', 'v2022', 'Compliant', rdIso('2022-01-01'), rdIso('2027-09-01'), 'Fire Safety Officer', 'NFPA'],
  ['NFPA 25', 'NFPA 25 – Inspection of Water-Based Fire Systems', 'Fire Safety', 'v2023', 'Partial', rdIso('2023-01-01'), rdIso('2026-12-28'), 'Fire Safety Officer', 'NFPA'],
  ['NFPA 72', 'NFPA 72 – Fire Alarm & Signaling Code', 'Fire Safety', 'v2022', 'Compliant', rdIso('2022-01-01'), rdIso('2027-04-10'), 'Fire Safety Officer', 'NFPA'],
  ['NFPA 70B', 'NFPA 70B – Electrical Equipment Maintenance', 'Electrical', 'v2023', 'Non-Compliant', rdIso('2023-01-01'), rdIso('2027-01-31'), 'Electrical Engineer', 'NFPA'],
  ['NFPA 110', 'NFPA 110 – Emergency & Standby Power Systems', 'Electrical', 'v2022', 'Compliant', rdIso('2022-01-01'), rdIso('2027-05-20'), 'Electrical Engineer', 'NFPA'],
  ['India FLS', 'India Fire & Life Safety Code of Practice', 'Fire Safety', 'v2018', 'Compliant', rdIso('2018-01-01'), rdIso('2027-03-01'), 'Fire Safety Officer', 'FES'],
  ['MC-HSE', 'MC Health & Safety Requirements', 'Health & Safety', 'v2023', 'Compliant', rdIso('2023-05-01'), rdIso('2027-05-01'), 'HSE Team', 'MC'],
  ['MC-ENV', 'MC Environmental Compliance Guidelines', 'Environment', 'v2022', 'Compliant', rdIso('2022-03-01'), rdIso('2027-03-01'), 'HSE Team', 'MC'],
  ['OSHC-SF', 'OSHC System Framework v3.1', 'Health & Safety', 'v2024', 'Compliant', rdIso('2024-01-01'), rdIso('2027-06-01'), 'HSE Team', 'OSHC'],
  ['ASHRAE 62.1', 'ASHRAE 62.1 – Ventilation for Indoor Air Quality', 'HVAC & MEP', 'v2022', 'Non-Compliant', rdIso('2022-01-01'), rdIso('2027-07-15'), 'MEP Engineer', 'ASHRAE'],
  ['ASHRAE 180', 'ASHRAE 180 – HVAC Inspection & Maintenance', 'HVAC & MEP', 'v2018', 'Partial', rdIso('2018-01-01'), rdIso('2027-02-10'), 'MEP Engineer', 'ASHRAE'],
  ['ASME A17.1', 'ASME A17.1 – Safety Code for Elevators', 'Facilities & Assets', 'v2022', 'Compliant', rdIso('2022-01-01'), rdIso('2027-08-01'), 'Vertical Transport Lead', 'ASME'],
  ['EN 81-20', 'EN 81-20 – Safety Rules for Lift Construction', 'Facilities & Assets', 'v2020', 'Compliant', rdIso('2020-08-01'), rdIso('2027-08-01'), 'Vertical Transport Lead', 'CEN'],
  ['IEC 60364', 'IEC 60364 – Low-Voltage Electrical Installations', 'Electrical', 'v2017', 'Compliant', rdIso('2017-01-01'), rdIso('2027-01-25'), 'Electrical Engineer', 'IEC'],
  ['BS 7671', 'BS 7671 – IET Wiring Regulations', 'Electrical', 'v2018', 'Compliant', rdIso('2018-07-01'), rdIso('2027-06-30'), 'Electrical Engineer', 'BSI', 'Obsolete'],
  ['HACCP', 'HACCP – Hazard Analysis & Critical Control Points', 'Food Safety', 'v2020', 'Compliant', rdIso('2020-01-01'), rdIso('2027-04-18'), 'Catering Supervisor', 'Codex'],
  ['LEED O+M', 'LEED v4.1 – Operations & Maintenance', 'Energy', 'v4.1', 'Compliant', rdIso('2019-04-01'), rdIso('2027-04-01'), 'Sustainability Lead', 'USGBC'],
  ['ESTIDAMA', 'Estidama Pearl Building Rating System', 'Environment', 'v1.0', 'Partial', rdIso('2010-01-01'), rdIso('2027-03-31'), 'Sustainability Lead', 'DPM'],
  ['CBA-FEH', 'CBA Food Establishment Hygiene Code', 'Food Safety', 'v2023', 'Compliant', rdIso('2023-01-01'), rdIso('2026-12-31'), 'Catering Supervisor', 'CBA'],
  ['PUA-ER', 'PUA Electrical Regulations', 'Electrical', 'v2023', 'Compliant', rdIso('2023-01-01'), rdIso('2027-09-30'), 'Electrical Engineer', 'PUA'],
  ['SRSB-REG-24', 'SRSB Radiation Safety Regulation', 'Health & Safety', 'v2019', 'Compliant', rdIso('2019-01-01'), rdIso('2027-10-01'), 'Radiation Safety Officer', 'SRSB'],
  ['ISO 9001:2008', 'ISO 9001:2008 – Quality Management (superseded)', 'Quality', 'v2008', 'Compliant', rdIso('2008-11-15'), rdIso('2018-09-15'), 'Quality Manager', 'ISO', 'Expired']
], []);

function reqCounts(status: StdStatus, i: number): [number, number, number, number] {
  const total = 16 + ((i * 7) % 28);
  const partial = status === 'Compliant' ? (i % 3 === 0 ? 1 : 0) : 2 + (i % 3);
  const nc = status === 'Non-Compliant' ? 3 + (i % 3) : status === 'Partial' ? 1 : 0;
  const na = i % 4 === 0 ? 1 : 0;
  return [total - partial - nc - na, partial, nc, na];
}

export const STANDARDS: Standard[] = ROWS.map(([code, name, category, version, status, effective, nextReview, owner, issuer, lifecycle], i) => ({
  code, name, category, version, status, effective, nextReview, owner, issuer, lifecycle: lifecycle ?? 'Current',
  description: code === 'ISO 55001'
    ? 'Specifies requirements for an asset management system (AMS) to manage the lifecycle, performance, risk and value of assets.'
    : DESCRIPTIONS[category] ?? '',
  applicability: APPLICABILITY[category] ?? [],
  req: code === 'ISO 55001' ? [39, 2, 1, 0] : reqCounts(status, i),
  linkedAssets: code === 'ISO 55001' ? 1024 : 40 + ((i * 137) % 860),
  documents: code === 'ISO 55001' ? 8 : 2 + (i % 6)
}));

const CLAUSES = [
  'Context of the organization', 'Understanding stakeholder needs', 'Scope of the management system', 'Leadership and commitment', 'Policy',
  'Roles, responsibilities and authorities', 'Actions to address risks and opportunities', 'Objectives and planning to achieve them', 'Resources',
  'Competence', 'Awareness', 'Communication', 'Information requirements', 'Documented information', 'Operational planning and control',
  'Management of change', 'Outsourcing', 'Monitoring, measurement, analysis and evaluation', 'Internal audit', 'Management review',
  'Nonconformity and corrective action', 'Preventive action', 'Continual improvement'
];
const EVIDENCE = ['SOP & records reviewed', 'CMMS work order history', 'Inspection certificates', 'Training matrix', 'Audit report', 'Risk register'];

/** Requirement register of a standard, ordered non-compliant → partial → compliant → N/A */
export function requirementsOf(s: Standard): Requirement[] {
  const [c, p, n, na] = s.req;
  const statuses: ReqStatus[] = [
    ...Array<ReqStatus>(n).fill('Non-Compliant'), ...Array<ReqStatus>(p).fill('Partial'), ...Array<ReqStatus>(c).fill('Compliant'), ...Array<ReqStatus>(na).fill('Not Applicable')
  ];
  return statuses.map((status, i) => ({
    clause: `${4 + Math.floor(i / 6)}.${(i % 6) + 1}`,
    title: CLAUSES[(i + s.code.length) % CLAUSES.length]!,
    status,
    evidence: status === 'Not Applicable' ? '–' : EVIDENCE[(i + s.code.length) % EVIDENCE.length]!
  }));
}

const CHECKERS = ['Demo Admin', 'Ananya Rao', 'Compliance Team', 'External Auditor'];

export function checksOf(s: Standard): ComplianceCheck[] {
  const [c, p, n, na] = s.req;
  const base = Math.round((c / Math.max(1, c + p + n)) * 1000) / 10;
  return [0, 3, 6, 9].map((m, i) => {
    const score = Math.max(40, Math.min(100, Math.round((base - i * 2.4) * 10) / 10));
    return {
      id: `CHK-${s.code.replace(/\W/g, '').slice(0, 8)}-${4 - i}`,
      date: addMonthsIso(TODAY_ISO, -m - 1),
      by: CHECKERS[(i + na) % CHECKERS.length]!,
      score,
      result: score >= 90 ? 'Compliant' : score >= 70 ? 'Partial' : 'Non-Compliant'
    };
  });
}

const DOC_NAMES = ['Standard text (licensed copy)', 'Gap assessment report', 'Compliance procedure', 'Internal audit checklist', 'Management review minutes',
  'Certificate of conformity', 'Training records', 'Corrective action log'];

export function documentsOf(s: Standard): StdDocument[] {
  return Array.from({ length: s.documents }, (_, i) => ({
    name: `${s.code} – ${DOC_NAMES[i % DOC_NAMES.length]}`,
    type: i % 3 === 0 ? 'PDF' : i % 3 === 1 ? 'DOCX' : 'XLSX',
    updated: addMonthsIso(TODAY_ISO, -(i * 2 + 1))
  }));
}

export interface StandardForm {
  code: string;
  name: string;
  category: string;
  version: string;
  status: StdStatus;
  effective: string;
  nextReview: string;
  owner: string;
  issuer: string;
  description: string;
}

export const EMPTY_STANDARD: StandardForm = {
  code: '', name: '', category: '', version: '', status: 'Compliant', effective: TODAY_ISO, nextReview: addMonthsIso(TODAY_ISO, 12), owner: '', issuer: 'ISO', description: ''
};
export const ISSUERS = Object.keys(ISSUER_LOGOS);
