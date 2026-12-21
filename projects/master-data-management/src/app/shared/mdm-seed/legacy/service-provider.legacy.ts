import { sampleDay, mockOnly, SAMPLE_SERVICE_PROVIDER_ROWS } from 'shared-ui';
import { VENDOR_PALETTE, blankAddress, blankVendorBase, demoDocuments, domainFor } from './vendor.legacy';
import { ServiceProviderRecord } from '../../../vendor/service-provider/service-provider.model';

/* DEMO MODE: the sample service providers (SAMPLE_SERVICE_PROVIDER_ROWS); empty in api mode. */

export const SERVICE_TYPES = [
  'Installation', 'Maintenance', 'Facilities Management', 'Inspection', 'Calibration', 'Cleaning', 'Security Services',
  'Pest Control', 'Testing & Commissioning', 'Repairs'
];
export const COVERAGE_AREAS = ['Pune', 'Bengaluru', 'Bhiwandi'];

// [code, name, service type, country, contact, phone, email, rating, inactive?]
type Seed = [string, string, string, string, string, string, string, number, boolean];
const SEEDS: Seed[] = mockOnly(
  () => SAMPLE_SERVICE_PROVIDER_ROWS.map(([name, type, , contact, phone, local, rating, inactive], i): Seed => [
    `SRV-${String(i + 1).padStart(3, '0')}`, name, type, 'India', contact, phone, `${local}@${domainFor(name)}`, rating, inactive,
  ]),
  [] as Seed[],
);

const SKILLS = ['Electrical', 'Mechanical', 'HVAC', 'Plumbing', 'Civil', 'Fire Protection', 'Calibration', 'IT/Network', 'Instrumentation'];

function stamp(day: number): string {
  return `${sampleDay(-Math.max(1, 900 - day))}T${String(8 + (day % 9)).padStart(2, '0')}:30`;
}

function build(i: number, [code, name, serviceType, country, contactPerson, phone, email, rating, inactive]: Seed): ServiceProviderRecord {
  const domain = email.split('@')[1];
  const local = country === 'India';
  return {
    ...blankVendorBase(),
    code,
    name,
    brandColor: VENDOR_PALETTE[i % VENDOR_PALETTE.length],
    website: `https://www.${domain}`,
    contactPerson,
    email,
    phone,
    status: inactive ? 'Inactive' : 'Active',
    address: { ...blankAddress(country), line1: `Unit ${100 + i}, MIDC Industrial Area`, city: SAMPLE_SERVICE_PROVIDER_ROWS[i]?.[2] ?? 'Pune' },
    alternateContact: 'Operations Desk',
    alternateEmail: `ops@${domain}`,
    documents: demoDocuments(i, ['Business Registration', 'Insurance', 'ISO Certificate']),
    serviceType,
    country,
    rating,
    services: [serviceType, SERVICE_TYPES[(i * 3 + 1) % SERVICE_TYPES.length]].filter((s, n, a) => a.indexOf(s) === n),
    skills: [SKILLS[i % SKILLS.length], SKILLS[(i + 4) % SKILLS.length]],
    coverage: local ? ['Pune', 'Bhiwandi', 'Bengaluru'].slice(0, 1 + (i % 3)) : [country],
    technicians: 8 + ((i * 7) % 60),
    responseHours: [2, 4, 8, 24][i % 4],
    licenceNo: `REG-${100000 + i * 731}`,
    licenceExpiry: `${2027 + (i % 2)}-${String(1 + ((i * 5) % 12)).padStart(2, '0')}-28`,
    insurancePolicy: `POL-${20240 + i}`,
    insuranceExpiry: `${2026 + ((i + 1) % 2)}-${String(1 + ((i * 7) % 12)).padStart(2, '0')}-15`,
    isoCertified: i % 3 !== 1,
    hseApproved: i % 4 !== 3,
    preferred: i < 3 || i % 6 === 0,
    approved: !inactive,
    portalAccess: true,
    emergencyCallout: serviceType === 'Maintenance' || serviceType === 'Repairs' || i % 4 === 0,
    createdOn: stamp(i * 5),
    updatedOn: stamp(480 + i * 4)
  };
}

export function initialServiceProviders(): ServiceProviderRecord[] {
  return SEEDS.map((seed, i) => build(i, seed));
}

export function blankServiceProvider(): ServiceProviderRecord {
  return {
    ...blankVendorBase(),
    serviceType: '',
    country: '',
    rating: 0,
    services: [],
    skills: [],
    coverage: [],
    technicians: 0,
    responseHours: 24,
    licenceNo: '',
    licenceExpiry: '',
    insurancePolicy: '',
    insuranceExpiry: '',
    isoCertified: false,
    hseApproved: false,
    preferred: false,
    approved: false,
    portalAccess: false,
    emergencyCallout: false
  };
}
