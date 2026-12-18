import { sampleDay, mockOnly } from 'shared-ui';
import { OrganizationRecord, OrganizationSettings } from '../../../organization/organization/organization.model';

/* DEMO MODE: hard-coded organizations from the approved design until the API is wired up. */

export const COUNTRIES = [
  { name: 'India', dial: '+91', flag: '🇮🇳' },
  { name: 'United Kingdom', dial: '+44', flag: '🇬🇧' },
  { name: 'United States', dial: '+1', flag: '🇺🇸' }
];

export const CURRENCIES = [
  'INR - Indian Rupee',
  'USD - US Dollar',
  'GBP - British Pound',
  'EUR - Euro'
];

export const TIME_ZONES = [
  '(GMT+05:30) Kolkata',
  '(GMT+00:00) London',
  '(GMT-05:00) New York'
];

export const LANGUAGES = ['English', 'Arabic', 'Hindi'];
export const DATE_FORMATS = ['DD-MMM-YYYY', 'DD/MM/YYYY', 'MM/DD/YYYY', 'YYYY-MM-DD'];

function svgLogo(svg: string): string {
  return 'data:image/svg+xml;utf8,' + encodeURIComponent(svg);
}

// Simple stand-in logos drawn after the design
const LOGOS = {
  dcs: svgLogo(
    '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 40"><rect x="4" y="4" width="32" height="32" rx="8" fill="#7c3aed"/><path d="M13 11h8a9 9 0 0 1 0 18h-8z" fill="#fff"/><path d="M17 15h4a5 5 0 0 1 0 10h-4z" fill="#7c3aed"/><rect x="13" y="22" width="4" height="7" fill="#c026d3"/></svg>'
  ),
  dcsUae: svgLogo(
    '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 40"><path d="M5 25c5-9 9-9 13-3s8 6 13-3" fill="none" stroke="#0ea5e9" stroke-width="4" stroke-linecap="round"/><path d="M9 29c5-9 9-9 13-3s8 6 13-3" fill="none" stroke="#1d4ed8" stroke-width="4" stroke-linecap="round"/></svg>'
  ),
  dcsKsa: svgLogo(
    '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 40"><path d="M20 15c-2 8-3 14-3 21h6c0-7-1-13-3-21z" fill="#a16207"/><path d="M20 15c-5-6-11-5-14-1 5-1 9 0 14 1zM20 15c5-6 11-5 14-1-5-1-9 0-14 1zM20 15c-3-5-2-10 2-12-1 4-1 8-2 12zM20 15c-7 0-11 4-11 9 3-4 7-7 11-9zM20 15c7 0 11 4 11 9-3-4-7-7-11-9z" fill="#16a34a"/></svg>'
  ),
  piq: svgLogo(
    '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 40"><path d="M20 3l15 8.5v17L20 37 5 28.5v-17z" fill="#6d28d9"/><path d="M20 3l15 8.5L20 20 5 11.5z" fill="#a78bfa"/><path d="M20 20l15-8.5v17L20 37z" fill="#4c1d95"/></svg>'
  )
};

const GULF_SETTINGS: OrganizationSettings = {
  currency: 'INR - Indian Rupee',
  timeZone: '(GMT+05:30) Kolkata',
  language: 'English',
  dateFormat: 'DD-MMM-YYYY',
  effectiveFrom: '2020-01-01',
  effectiveTo: '',
  allowSubOrganizations: true,
  allowMultipleLocations: true,
  useForAssetNumbering: true,
  enableFinancialTracking: false
};

export function initialOrganizations(): OrganizationRecord[] {
  return mockOnly(() => [
    {
      code: 'DMC',
      name: 'Demo Manufacturing Co.',
      type: 'Parent Company',
      parentCode: null,
      logo: LOGOS.dcs,
      registrationNumber: 'U00000MH2010PTC000001',
      website: 'https://www.example.com',
      description: 'Fictional manufacturing company used for the sales demo.',
      businessUnits: 3,
      sites: 3,
      status: 'Active',
      address: { line1: 'Industrial Area Phase 1', line2: 'Plot No. 21', city: 'Pune', state: 'Maharashtra', country: 'India', postalCode: '411001' },
      contact: { person: 'Aarav Mehta', designation: 'Managing Director', email: 'aarav.mehta@example.com', phoneCountry: 'India', phone: '98765 43210' },
      settings: { ...GULF_SETTINGS, effectiveFrom: '2015-01-01', enableFinancialTracking: true },
      createdOn: `${sampleDay(-1029)}T09:00`,
      updatedOn: `${sampleDay(-43)}T11:20`
    },
    {
      code: 'DMC-IN',
      name: 'Demo Manufacturing India Pvt Ltd',
      type: 'Legal Entity',
      parentCode: 'DMC',
      logo: LOGOS.dcsUae,
      registrationNumber: 'U00000MH2012PTC000002',
      website: 'https://www.example.com',
      description: 'Operating entity for the three sites (plant, warehouse and office).',
      businessUnits: 3,
      sites: 3,
      status: 'Active',
      address: { line1: 'Industrial Area Phase 1', line2: 'Plot No. 21', city: 'Pune', state: 'Maharashtra', country: 'India', postalCode: '411001' },
      contact: { person: 'Sanjay Patil', designation: 'Finance Controller', email: 'sanjay.patil@example.com', phoneCountry: 'India', phone: '98765 43213' },
      settings: { ...GULF_SETTINGS },
      createdOn: `${sampleDay(-1029)}T09:30`,
      updatedOn: `${sampleDay(-9)}T16:05`
    }
  ], []);
}

export function blankOrganization(): OrganizationRecord {
  return {
    code: '',
    name: '',
    type: '' as OrganizationRecord['type'],
    parentCode: null,
    logo: null,
    registrationNumber: '',
    website: '',
    description: '',
    businessUnits: 0,
    sites: 0,
    status: 'Active',
    address: { line1: '', line2: '', city: '', state: '', country: 'India', postalCode: '' },
    contact: { person: '', designation: '', email: '', phoneCountry: 'India', phone: '' },
    settings: { ...GULF_SETTINGS, effectiveFrom: new Date().toISOString().slice(0, 10) },
    createdOn: '',
    updatedOn: ''
  };
}
