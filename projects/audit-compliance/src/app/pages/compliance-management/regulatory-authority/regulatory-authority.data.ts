import { BadgeCheck, Building2, Bus, HardHat, Landmark, Leaf, Radiation, ShieldCheck, Zap } from 'lucide-angular';
import { Cm1LogoSpec, addMonthsIso } from '../cm1-common';
import { rdIso, mockOnly } from 'shared-ui';
import { LIVE, today } from '../../../api/ac-api';

export type AuthorityStatus = 'Active' | 'Inactive';
export type ObligationStatus = 'Compliant' | 'Due Soon' | 'Non-Compliant';

export interface AuthorityRegulation {
  /** Live data only */
  id?: string;
  name: string;
  ref: string;
  frequency: string;
}

export interface AuthorityContact {
  dept: string;
  email: string;
  phone: string;
}

export interface Authority {
  /** Record id; live data only */
  key?: string;
  code: string;
  name: string;
  country: string;
  category: string;
  status: AuthorityStatus;
  logo: Cm1LogoSpec;
  website: string;
  description: string;
  contacts: AuthorityContact[];
  scope: string[];
  regulations: AuthorityRegulation[];
  /** Obligation counts: total, of which due soon and non-compliant (the rest are compliant) */
  obligations: number;
  dueSoon: number;
  nonCompliant: number;
  linkedAssets: number;
}

export interface Obligation {
  /** The authority's record id and the obligation's own number; live data only */
  authorityKey?: string;
  number?: number;
  id: string;
  authority: string;
  title: string;
  regulation: string;
  frequency: string;
  nextDue: string;
  owner: string;
  status: ObligationStatus;
}

export const COUNTRIES = ['India', 'USA', 'UK', 'Singapore'];
export const CATEGORIES = [
  'Facilities & Assets', 'Fire & Life Safety', 'Workplace & Labor', 'Health & Safety', 'Healthcare Assets', 'Environment',
  'Utilities', 'Quality & Standards', 'Fleet & Transport', 'Radiation Safety'
];
export const STATUSES: AuthorityStatus[] = ['Active', 'Inactive'];
export const FREQUENCIES = ['Monthly', 'Quarterly', 'Semi-Annual', 'Annual', 'Biennial', 'On Change'];

/** Reference "today" of the sample data; the real one with live data */
export const TODAY_ISO = LIVE ? today() : rdIso('2026-12-02');

function contacts(domain: string, second: string, phoneBase: string): AuthorityContact[] {
  return [
    { dept: 'Compliance Dept.', email: `compliance@${domain}`, phone: `${phoneBase}8888` },
    { dept: second, email: `${second.split(' ')[0]!.toLowerCase()}@${domain}`, phone: `${phoneBase}8899` }
  ];
}

export const AUTHORITIES: Authority[] = mockOnly(() => [
  {
    code: 'MC', name: 'Municipal Corporation (MC)', country: 'India', category: 'Facilities & Assets', status: 'Active',
    logo: { icon: Landmark, tone: 'red' }, website: 'www.mc.gov.example',
    description: 'Regulatory authority for facilities, buildings, infrastructure and public health & safety within the city.',
    contacts: [
      { dept: 'Compliance Dept.', email: 'compliance@mc.gov.example', phone: '+91 2 678 8888' },
      { dept: 'Permit & Inspection', email: 'inspection@mc.gov.example', phone: '+91 2 678 8899' }
    ],
    scope: ['Facility & building regulations', 'Health, safety and environmental (HSE)', 'Asset maintenance & operational standards', 'Waste, water and environmental controls'],
    regulations: [
      { name: 'Building Operation & Maintenance Code', ref: 'MC-BOM-2024', frequency: 'Annual' },
      { name: 'Health & Safety Requirements', ref: 'MC-HSE-2023', frequency: 'Semi-Annual' },
      { name: 'Environmental Compliance Guidelines', ref: 'MC-ENV-2022', frequency: 'Annual' },
      { name: 'Public Health Facility Standards', ref: 'MC-PHF-2023', frequency: 'Annual' },
      { name: 'Building Permit & Fit-out Rules', ref: 'MC-BPF-2024', frequency: 'On Change' },
      { name: 'Waste Management Regulation', ref: 'MC-WMR-2022', frequency: 'Quarterly' },
      { name: 'Water Tank Cleaning & Disinfection', ref: 'MC-WTC-2023', frequency: 'Semi-Annual' },
      { name: 'Pest Control Requirements', ref: 'MC-PCR-2021', frequency: 'Quarterly' }
    ],
    obligations: 24, dueSoon: 2, nonCompliant: 1, linkedAssets: 342
  },
  {
    code: 'FES', name: 'Fire & Emergency Services (FES)', country: 'India', category: 'Fire & Life Safety', status: 'Active',
    logo: { icon: ShieldCheck, tone: 'red' }, website: 'www.fes.gov.example',
    description: 'Statutory fire and life safety authority issuing NOCs, approving fire systems and inspecting buildings across the city.',
    contacts: contacts('fes.gov.example', 'Fire Prevention Section', '+91 4 211 '),
    scope: ['Fire detection & alarm systems', 'Fire suppression and extinguishers', 'Emergency exits, lighting & signage', 'Annual fire safety NOC renewal'],
    regulations: [
      { name: 'India Fire & Life Safety Code of Practice', ref: 'FES-FLS-2018', frequency: 'Annual' },
      { name: 'Fire Alarm System Maintenance', ref: 'FES-FAS-2022', frequency: 'Quarterly' },
      { name: 'Portable Fire Extinguisher Inspection', ref: 'FES-PFE-2022', frequency: 'Monthly' },
      { name: 'Emergency Lighting & Exit Signage', ref: 'FES-ELS-2021', frequency: 'Semi-Annual' },
      { name: 'Fire Safety NOC Renewal', ref: 'FES-NOC-2024', frequency: 'Annual' }
    ],
    obligations: 18, dueSoon: 1, nonCompliant: 1, linkedAssets: 516
  },
  {
    code: 'LED', name: 'Labour & Employment Department (LED)', country: 'India', category: 'Workplace & Labor', status: 'Active',
    logo: { icon: Landmark, tone: 'gold' }, website: 'www.led.gov.example',
    description: 'Federal ministry regulating labour relations, workplace welfare, working hours and occupational protection of employees.',
    contacts: contacts('led.gov.example', 'Inspection Affairs', '+91 4 702 '),
    scope: ['Workplace welfare & accommodation', 'Heat stress and midday break rules', 'Occupational injury reporting', 'Worker training records'],
    regulations: [
      { name: 'Heat Stress Prevention Rules', ref: 'LED-MDB-2024', frequency: 'Annual' },
      { name: 'Workplace Welfare Standards', ref: 'LED-LAS-2022', frequency: 'Annual' },
      { name: 'Occupational Injury Reporting', ref: 'LED-OIR-2021', frequency: 'On Change' }
    ],
    obligations: 10, dueSoon: 0, nonCompliant: 0, linkedAssets: 64
  },
  {
    code: 'NHS', name: 'National Health Services (NHS)', country: 'India', category: 'Health & Safety', status: 'Active',
    logo: { text: 'NHS', tone: 'navy' }, website: 'www.nhs.gov.example',
    description: 'Federal health services provider setting health & safety requirements for medical facilities and their equipment.',
    contacts: contacts('nhs.gov.example', 'Facility Licensing', '+91 4 230 '),
    scope: ['Medical facility licensing', 'Biomedical equipment safety', 'Infection control in facilities', 'Medical gas systems'],
    regulations: [
      { name: 'Health Facility Design Guidelines', ref: 'NHS-HFD-2023', frequency: 'On Change' },
      { name: 'Biomedical Equipment Safety Testing', ref: 'NHS-BME-2022', frequency: 'Annual' },
      { name: 'Medical Gas Pipeline Systems', ref: 'NHS-MGP-2021', frequency: 'Semi-Annual' }
    ],
    obligations: 12, dueSoon: 1, nonCompliant: 0, linkedAssets: 128
  },
  {
    code: 'SHS', name: 'State Health Services (SHS)', country: 'India', category: 'Healthcare Assets', status: 'Active',
    logo: { text: 'SHS', tone: 'teal' }, website: 'www.shs.gov.example',
    description: 'State healthcare operator governing the upkeep, calibration and safety of healthcare assets and buildings.',
    contacts: contacts('shs.gov.example', 'Asset Management Office', '+91 2 410 '),
    scope: ['Healthcare asset calibration', 'Planned preventive maintenance', 'Critical systems uptime', 'Clinical engineering records'],
    regulations: [
      { name: 'Healthcare Asset Maintenance Policy', ref: 'SHS-HAM-2023', frequency: 'Quarterly' },
      { name: 'Medical Device Calibration Standard', ref: 'SHS-MDC-2022', frequency: 'Annual' }
    ],
    obligations: 9, dueSoon: 0, nonCompliant: 0, linkedAssets: 210
  },
  {
    code: 'ENV', name: 'State Environment Agency (SEA)', country: 'India', category: 'Environment', status: 'Inactive',
    logo: { icon: Leaf, tone: 'green' }, website: 'www.sea.gov.example',
    description: 'Environmental regulator for air quality, emissions, waste, water and biodiversity protection in the state.',
    contacts: contacts('sea.gov.example', 'Permitting Unit', '+91 2 693 '),
    scope: ['Air emissions monitoring', 'Hazardous waste handling', 'Refrigerant management', 'Environmental permits'],
    regulations: [
      { name: 'Air Quality & Emissions Standard', ref: 'SEA-AQE-2022', frequency: 'Quarterly' },
      { name: 'Hazardous Waste Management', ref: 'SEA-HWM-2021', frequency: 'Semi-Annual' },
      { name: 'Ozone Depleting Substances Control', ref: 'SEA-ODS-2020', frequency: 'Annual' }
    ],
    obligations: 8, dueSoon: 0, nonCompliant: 1, linkedAssets: 87
  },
  {
    code: 'CBA', name: 'City Building Authority (CBA)', country: 'India', category: 'Facilities & Assets', status: 'Active',
    logo: { icon: Building2, tone: 'gold' }, website: 'www.cba.gov.example',
    description: 'Municipal authority for building codes, public health, food safety and environmental services in the city.',
    contacts: contacts('cba.gov.example', 'Building Inspection', '+91 4 221 '),
    scope: ['City Building Code', 'Food establishment hygiene', 'Swimming pool safety', 'Facade & structural inspections'],
    regulations: [
      { name: 'City Building Code', ref: 'CBA-BC-2021', frequency: 'On Change' },
      { name: 'Food Establishment Hygiene', ref: 'CBA-FEH-2023', frequency: 'Quarterly' },
      { name: 'Facade Inspection Regulation', ref: 'CBA-FIR-2022', frequency: 'Biennial' }
    ],
    obligations: 14, dueSoon: 1, nonCompliant: 0, linkedAssets: 295
  },
  {
    code: 'PUA', name: 'Power & Water Utility Authority (PUA)', country: 'India', category: 'Utilities', status: 'Active',
    logo: { icon: Zap, tone: 'blue' }, website: 'www.pua.gov.example',
    description: 'Utility regulator for electrical installations, substations, water connections and energy efficiency in the city.',
    contacts: contacts('pua.gov.example', 'Connections Services', '+91 4 601 '),
    scope: ['Electrical installation safety', 'Substation access & maintenance', 'Water meter & connection rules', 'Energy efficiency reporting'],
    regulations: [
      { name: 'PUA Electrical Regulations', ref: 'PUA-ER-2023', frequency: 'Annual' },
      { name: 'Green Building Energy Reporting', ref: 'PUA-GBE-2024', frequency: 'Annual' }
    ],
    obligations: 9, dueSoon: 1, nonCompliant: 0, linkedAssets: 178
  },
  {
    code: 'SQCC', name: 'State Quality & Conformity Council', country: 'India', category: 'Quality & Standards', status: 'Active',
    logo: { icon: BadgeCheck, tone: 'purple' }, website: 'www.sqcc.gov.example',
    description: 'Quality infrastructure body for conformity assessment, metrology and product certification schemes in the state.',
    contacts: contacts('sqcc.gov.example', 'Metrology Services', '+91 2 406 '),
    scope: ['Legal metrology & weighing equipment', 'Product conformity schemes', 'Calibration laboratory accreditation', 'Trustmark certification'],
    regulations: [
      { name: 'Legal Metrology Regulation', ref: 'QCC-LMR-2022', frequency: 'Annual' },
      { name: 'Conformity Assessment Scheme', ref: 'QCC-CAS-2023', frequency: 'Biennial' }
    ],
    obligations: 6, dueSoon: 0, nonCompliant: 0, linkedAssets: 46
  },
  {
    code: 'OSHC', name: 'State Occupational Safety & Health Centre', country: 'India', category: 'Health & Safety', status: 'Active',
    logo: { icon: HardHat, tone: 'gold' }, website: 'www.oshc.gov.example',
    description: 'Regulator of the State OSH management system framework (OSHC-SF) for entities and contractors.',
    contacts: contacts('oshc.gov.example', 'Audit & Inspection', '+91 2 404 '),
    scope: ['OSHC-SF management system', 'Lifting equipment inspection', 'Confined space and permits to work', 'Incident notification'],
    regulations: [
      { name: 'OSHC System Framework v3.1', ref: 'OSHC-SF-2024', frequency: 'Annual' },
      { name: 'Lifting Equipment & Accessories', ref: 'OSHC-COP-24', frequency: 'Semi-Annual' }
    ],
    obligations: 8, dueSoon: 0, nonCompliant: 0, linkedAssets: 152
  },
  {
    code: 'TRA', name: 'Regional Transport Authority (RTA)', country: 'India', category: 'Fleet & Transport', status: 'Active',
    logo: { icon: Bus, tone: 'red' }, website: 'www.tra.gov.example',
    description: 'Transport regulator for vehicle registration, fleet safety inspections and commercial transport permits in the city.',
    contacts: contacts('tra.gov.example', 'Licensing Agency', '+91 4 284 '),
    scope: ['Vehicle registration & testing', 'Commercial fleet permits', 'Driver qualification', 'Speed limiter & tracking devices'],
    regulations: [
      { name: 'Vehicle Technical Inspection', ref: 'TRA-VTI-2023', frequency: 'Annual' },
      { name: 'Commercial Fleet Operating Permit', ref: 'TRA-CFP-2024', frequency: 'Annual' }
    ],
    obligations: 6, dueSoon: 0, nonCompliant: 1, linkedAssets: 74
  },
  {
    code: 'SRSB', name: 'State Radiation Safety Board (SRSB)', country: 'India', category: 'Radiation Safety', status: 'Active',
    logo: { icon: Radiation, tone: 'gold' }, website: 'www.srsb.gov.example',
    description: 'Federal regulator licensing radiation sources such as X-ray, CT and industrial radiography equipment.',
    contacts: contacts('srsb.gov.example', 'Licensing Department', '+91 2 651 '),
    scope: ['Radiation source licensing', 'Dosimetry and exposure records', 'Shielding surveys', 'Source disposal'],
    regulations: [{ name: 'Radiation Safety Regulation (SRSB-REG-24)', ref: 'SRSB-REG-24', frequency: 'Annual' }],
    obligations: 4, dueSoon: 0, nonCompliant: 0, linkedAssets: 18
  }
], []);

const OBLIGATION_TITLES = [
  'Submit annual compliance report', 'Renew operating permit', 'Quarterly inspection & test records', 'Maintain asset register for inspection',
  'Third-party certification audit', 'Update emergency response plan', 'Staff competency & training records', 'Calibration certificates on file',
  'Incident notification within 24 h', 'Preventive maintenance evidence', 'Waste disposal manifests', 'Signage & labelling check'
];
const OWNERS = ['Compliance Team', 'Facility Manager', 'HSE Officer', 'Maintenance Lead', 'Quality Manager'];

/** Builds the obligation register of an authority: non-compliant first, then due soon, then compliant */
export function buildObligations(a: Authority): Obligation[] {
  const seed = a.code.length + a.regulations.length;
  return Array.from({ length: a.obligations }, (_, i) => {
    const status: ObligationStatus = i < a.nonCompliant ? 'Non-Compliant' : i < a.nonCompliant + a.dueSoon ? 'Due Soon' : 'Compliant';
    const reg = a.regulations[i % a.regulations.length]!;
    const offset = status === 'Non-Compliant' ? -1 : status === 'Due Soon' ? 0 : 1 + ((i + seed) % 11);
    return {
      id: `${a.code}-OB-${String(i + 1).padStart(3, '0')}`,
      authority: a.code,
      title: OBLIGATION_TITLES[(i + seed) % OBLIGATION_TITLES.length]!,
      regulation: reg.ref,
      frequency: reg.frequency,
      nextDue: addMonthsIso(TODAY_ISO, offset),
      owner: OWNERS[(i + seed) % OWNERS.length]!,
      status
    };
  });
}

const ASSET_NAMES = ['Chiller Unit', 'Fire Pump Set', 'Diesel Generator', 'Passenger Lift', 'AHU', 'Fire Alarm Panel', 'Water Tank', 'LV Switchboard', 'Cooling Tower', 'Sprinkler Riser'];
const SITES = ['Tech Park Office', 'Central Warehouse', 'Riverside Plant'];

export interface LinkedAsset {
  id: string;
  name: string;
  site: string;
  status: ObligationStatus | '–';
}

/** First few linked assets of an authority (the count shows the full total) */
export function linkedAssetsOf(a: Authority, take = 8): LinkedAsset[] {
  return Array.from({ length: Math.min(take, a.linkedAssets) }, (_, i) => ({
    id: `AST-${String(1000 + a.code.length * 97 + i * 13).padStart(5, '0')}`,
    name: `${ASSET_NAMES[(i + a.code.length) % ASSET_NAMES.length]} ${String(i + 1).padStart(2, '0')}`,
    site: SITES[(i + a.regulations.length) % SITES.length]!,
    status: i < a.nonCompliant ? 'Non-Compliant' : i < a.nonCompliant + a.dueSoon ? 'Due Soon' : 'Compliant'
  }));
}

export interface AuthorityForm {
  code: string;
  name: string;
  country: string;
  category: string;
  status: AuthorityStatus;
  website: string;
  description: string;
}

export const EMPTY_AUTHORITY: AuthorityForm = { code: '', name: '', country: 'India', category: '', status: 'Active', website: '', description: '' };

export interface ContactForm {
  dept: string;
  email: string;
  phone: string;
}
