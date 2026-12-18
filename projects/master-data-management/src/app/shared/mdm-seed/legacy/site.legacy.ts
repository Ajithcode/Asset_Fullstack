import { sampleDay, SAMPLE_COUNTS, mockOnly } from 'shared-ui';
import { SiteContact, SiteRecord, SiteType } from '../../../organization/site/site.model';

/*
 * DEMO MODE: sample sites (the shared dataset's 3 sites) until the API is wired up. S01-S03 are also the
 * sites used by the Building / Floor / Zone master.
 */

const NO_CONTACT: SiteContact = { name: '', designation: '', email: '', phoneCountry: 'India', phone: '' };

function base(): Omit<SiteRecord, 'id' | 'code' | 'name' | 'siteType' | 'businessUnit' | 'department'> {
  return {
    organizationCode: 'DMC',
    parentId: null,
    timeZone: '(GMT+05:30) Kolkata',
    description: '',
    status: 'Active',
    image: null,
    images: [],
    address: { line1: '', line2: '', city: '', state: '', country: 'India', postalCode: '' },
    lat: null,
    lng: null,
    manager: { ...NO_CONTACT },
    emergency: { ...NO_CONTACT },
    openTime: '08:00',
    closeTime: '18:00',
    workingDays: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
    open24x7: false,
    allowAssetAssignment: true,
    enableTracking: true,
    assets: 0,
    people: 0,
    createdOn: `${sampleDay(-1030)}T10:30`,
    updatedOn: `${sampleDay(-12)}T14:45`
  };
}

function seeds(): SiteRecord[] {
  return [
    {
      ...base(),
      id: 'S01', code: 'S01', name: 'Riverside Plant', siteType: 'Plant', organizationCode: 'DMC', businessUnit: 'Manufacturing', department: 'Production',
      description: 'Main manufacturing facility for production and assembly operations.',
      address: { line1: 'Industrial Area Phase 1', line2: 'Plot No. 21', city: 'Pune', state: 'Maharashtra', country: 'India', postalCode: '411001' },
      lat: 18.5204, lng: 73.8567,
      manager: { name: 'Aarav Mehta', designation: 'Plant Manager', email: 'aarav.mehta@example.com', phoneCountry: 'India', phone: '98765 43210' },
      emergency: { name: 'Meera Iyer', designation: 'Safety Officer', email: 'meera.iyer@example.com', phoneCountry: 'India', phone: '98765 43211' },
      openTime: '06:00', closeTime: '22:00', workingDays: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'],
      assets: SAMPLE_COUNTS.bySite['site-01'], people: 320
    },
    {
      ...base(),
      id: 'S02', code: 'S02', name: 'Central Warehouse', siteType: 'Warehouse', organizationCode: 'DMC', businessUnit: 'Logistics', department: 'Warehouse',
      address: { line1: 'Logistics Park Road', line2: 'Warehouse Hall 1', city: 'Bhiwandi', state: 'Maharashtra', country: 'India', postalCode: '421302' },
      lat: 19.2813, lng: 73.0483, manager: { name: 'Vikram Joshi', designation: 'Warehouse Supervisor', email: 'vikram.joshi@example.com', phoneCountry: 'India', phone: '98765 43212' },
      assets: SAMPLE_COUNTS.bySite['site-02'], people: 46
    },
    {
      ...base(),
      id: 'S03', code: 'S03', name: 'Tech Park Office', siteType: 'Office', organizationCode: 'DMC', businessUnit: 'Corporate Services', department: 'Administration',
      address: { line1: 'Tech Park Main Road', line2: 'Tower 1', city: 'Bengaluru', state: 'Karnataka', country: 'India', postalCode: '560001' },
      lat: 12.9716, lng: 77.5946, manager: { name: 'Sanjay Patil', designation: 'Office Manager', email: 'sanjay.patil@example.com', phoneCountry: 'India', phone: '98765 43213' },
      assets: SAMPLE_COUNTS.bySite['site-03'], people: 85
    }
  ];
}

// [code, name, type, business unit, department, city, state, country, lat, lng, inactive]
type Gen = [string, string, SiteType, string, string, string, string, string, number, number, boolean?];
const GENERATED: Gen[] = [];

const ZONES_BY_COUNTRY: Record<string, string> = {
  India: '(GMT+05:30) Kolkata'
};

export function initialSites(): SiteRecord[] {
  const generated = GENERATED.map(([code, name, siteType, businessUnit, department, city, state, country, lat, lng, inactive], i): SiteRecord => {
    const created = new Date(Date.UTC(2024, 2, 1) + i * 11 * 86400000).toISOString().slice(0, 16);
    return {
      ...base(),
      id: `S${String(i + 7).padStart(2, '0')}`,
      code,
      name,
      siteType,
      organizationCode: 'DMC',
      businessUnit,
      department,
      status: inactive ? 'Inactive' : 'Active',
      timeZone: ZONES_BY_COUNTRY[country] ?? '(GMT+05:30) Kolkata',
      address: { line1: `Plot ${120 + i}`, line2: '', city, state, country, postalCode: '00000' },
      lat,
      lng,
      openTime: siteType === 'Data Center' ? '00:00' : '08:00',
      closeTime: siteType === 'Data Center' ? '23:59' : '18:00',
      open24x7: siteType === 'Data Center',
      workingDays: siteType === 'Data Center' ? ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'] : ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
      assets: inactive ? 0 : 40 + ((i * 137) % 700),
      people: inactive ? 0 : 5 + ((i * 29) % 120),
      createdOn: created,
      updatedOn: created
    };
  });
  return mockOnly(() => [...seeds(), ...generated], []);
}

export function blankSite(): SiteRecord {
  const now = new Date().toISOString().slice(0, 16);
  return {
    ...base(),
    id: '',
    code: '',
    name: '',
    siteType: '' as SiteType,
    businessUnit: '',
    department: '',
    createdOn: now,
    updatedOn: now
  };
}
