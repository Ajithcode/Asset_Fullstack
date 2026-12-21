import { sampleDay } from 'shared-ui';
import { MANUFACTURERS, manufacturerCode } from './asset-model.legacy';
import { ManufacturerRecord, PaymentTerms } from '../../../asset/manufacturer/manufacturer.model';

/*
 * DEMO MODE: hard-coded manufacturers until the API is wired up. The first ten rows match the
 * approved design and the totals match it too (86 manufacturers, 8 inactive). They are the same
 * manufacturers the Asset Model master uses.
 */

export interface ManufacturerCountry {
  name: string;
  flag: string;
  dial: string;
}

export const MANUFACTURER_COUNTRIES: ManufacturerCountry[] = [
  { name: 'India', flag: '🇮🇳', dial: '+91' },
  { name: 'USA', flag: '🇺🇸', dial: '+1' },
  { name: 'China', flag: '🇨🇳', dial: '+86' },
  { name: 'Japan', flag: '🇯🇵', dial: '+81' },
  { name: 'South Korea', flag: '🇰🇷', dial: '+82' },
  { name: 'Taiwan', flag: '🇹🇼', dial: '+886' },
  { name: 'Germany', flag: '🇩🇪', dial: '+49' },
  { name: 'United Kingdom', flag: '🇬🇧', dial: '+44' },
  { name: 'France', flag: '🇫🇷', dial: '+33' },
  { name: 'Italy', flag: '🇮🇹', dial: '+39' },
  { name: 'Sweden', flag: '🇸🇪', dial: '+46' },
  { name: 'Finland', flag: '🇫🇮', dial: '+358' },
  { name: 'Denmark', flag: '🇩🇰', dial: '+45' },
  { name: 'Switzerland', flag: '🇨🇭', dial: '+41' },
  { name: 'Austria', flag: '🇦🇹', dial: '+43' },
  { name: 'Ireland', flag: '🇮🇪', dial: '+353' },
  { name: 'Liechtenstein', flag: '🇱🇮', dial: '+423' },
  { name: 'Latvia', flag: '🇱🇻', dial: '+371' },
  { name: 'Netherlands', flag: '🇳🇱', dial: '+31' }
];

export const PAYMENT_TERMS: PaymentTerms[] = ['Advance', 'Net 15', 'Net 30', 'Net 45', 'Net 60'];

export function countryInfo(name: string): ManufacturerCountry | undefined {
  return MANUFACTURER_COUNTRIES.find((c) => c.name === name);
}

// [name, code, country, contact, email, phone, brand colour, website, [line1, city, state, postal]]

// Every other manufacturer: home country
const COUNTRY_OF: Record<string, string> = {
  Acer: 'Taiwan', Asus: 'Taiwan', Microsoft: 'USA', Epson: 'Japan', Canon: 'Japan', Brother: 'Japan', Xerox: 'USA',
  LG: 'South Korea', BenQ: 'Taiwan', Sony: 'Japan', Huawei: 'China', Juniper: 'USA', Aruba: 'USA', Fortinet: 'USA',
  'Palo Alto Networks': 'USA', Ubiquiti: 'USA', Netgear: 'USA', MikroTik: 'Latvia', Ruckus: 'USA', Hikvision: 'China',
  Axis: 'Sweden', Bosch: 'Germany', NetApp: 'USA', Synology: 'Taiwan', Cummins: 'USA', Perkins: 'United Kingdom',
  Kohler: 'USA', Haas: 'USA', 'DMG Mori': 'Germany', Mazak: 'Japan', 'Atlas Copco': 'Sweden', 'Ingersoll Rand': 'USA',
  Siemens: 'Germany', ABB: 'Switzerland', Grundfos: 'Denmark', KSB: 'Germany', Engel: 'Austria', Komatsu: 'Japan',
  Hyster: 'USA', Linde: 'Germany', Jungheinrich: 'Germany', Crown: 'USA', Nissan: 'Japan', Ford: 'USA', Isuzu: 'Japan',
  'Mercedes-Benz': 'Germany', Volvo: 'Sweden', Carrier: 'USA', 'Mitsubishi Electric': 'Japan', Gree: 'China',
  Midea: 'China', Hitachi: 'Japan', Trane: 'Ireland', York: 'USA', 'Johnson Controls': 'Ireland', Lennox: 'USA',
  APC: 'USA', Eaton: 'Ireland', Vertiv: 'USA', 'Schneider Electric': 'France', Legrand: 'France', Otis: 'USA',
  Schindler: 'Switzerland', KONE: 'Finland', Thyssenkrupp: 'Germany', Ariston: 'Italy', Rheem: 'USA', Kidde: 'USA',
  Tyco: 'Switzerland', Honeywell: 'USA', Makita: 'Japan', DeWalt: 'USA', Hilti: 'Liechtenstein', Fluke: 'USA',
  'Herman Miller': 'USA', Steelcase: 'USA'
};

// City, state and postal code used for a country's generated headquarters
const HQ_OF: Record<string, [string, string, string]> = {
  USA: ['New York', 'New York', '10001'],
  China: ['Shenzhen', 'Guangdong', '518000'],
  Japan: ['Tokyo', 'Tokyo', '100-0005'],
  'South Korea': ['Seoul', 'Seoul', '04524'],
  Taiwan: ['Taipei', 'Taipei', '110'],
  Germany: ['Munich', 'Bavaria', '80333'],
  'United Kingdom': ['Peterborough', 'Cambridgeshire', 'PE1 5FQ'],
  France: ['Rueil-Malmaison', 'Ile-de-France', '92500'],
  Italy: ['Fabriano', 'Marche', '60044'],
  Sweden: ['Stockholm', 'Stockholm', '111 20'],
  Finland: ['Espoo', 'Uusimaa', '02150'],
  Denmark: ['Bjerringbro', 'Central Jutland', '8850'],
  Switzerland: ['Zurich', 'Zurich', '8001'],
  Austria: ['Schwertberg', 'Upper Austria', '4311'],
  Ireland: ['Dublin', 'Leinster', 'D02 R296'],
  Liechtenstein: ['Schaan', 'Schaan', '9494'],
  Latvia: ['Riga', 'Riga', 'LV-1009']
};

const INACTIVE: string[] = [];

const CONTACTS = ['Aarav Mehta', 'Isha Verma', 'Rohan Desai', 'Neha Kulkarni', 'Vikram Joshi', 'Ananya Rao', 'Kabir Shah', 'Meera Iyer'];
const DESIGNATIONS = ['Enterprise Sales Manager', 'Key Account Manager', 'Regional Sales Director', 'Channel Partner Manager'];
const PALETTE = ['#2563eb', '#0f766e', '#b45309', '#7c3aed', '#be123c', '#0369a1', '#4d7c0f', '#c2410c', '#334155', '#9333ea'];

const DOMAIN_OVERRIDES: Record<string, string> = {
  'Palo Alto Networks': 'paloaltonetworks.com',
  'Mercedes-Benz': 'mercedes-benz.com',
  'Mitsubishi Electric': 'mitsubishielectric.com',
  'Johnson Controls': 'johnsoncontrols.com'
};

function domainOf(name: string): string {
  return DOMAIN_OVERRIDES[name] ?? `${name.toLowerCase().replace(/[^a-z0-9]/g, '')}.example.com`;
}

function phoneFor(dial: string, n: number): string {
  return `${dial} ${200 + ((n * 37) % 700)} ${100 + ((n * 53) % 900)} ${1000 + ((n * 7919) % 9000)}`;
}

/** Short label shown in the logo badge: DELL, HP, EN for Extreme Networks, L for Lenovo. */
export function badgeText(name: string): string {
  const words = name.split(/[\s-]+/).filter(Boolean);
  if (words.length > 1) return words.slice(0, 3).map((w) => w[0].toUpperCase()).join('');
  return name.length <= 4 ? name.toUpperCase() : name[0].toUpperCase();
}

/** Dark text on light brand colours (e.g. Caterpillar yellow), white otherwise. */
export function badgeInk(hex: string): string {
  const v = parseInt(hex.slice(1), 16);
  const luminance = (0.299 * (v >> 16) + 0.587 * ((v >> 8) & 255) + 0.114 * (v & 255)) / 255;
  return luminance > 0.6 ? '#111827' : '#ffffff';
}

function stamp(day: number): string {
  return `${sampleDay(-Math.max(1, 900 - day))}T${String(8 + (day % 9)).padStart(2, '0')}:30`;
}

function record(i: number, name: string, code: string, country: string, contact: string, email: string, phone: string, color: string, website: string, hq: [string, string, string, string]): ManufacturerRecord {
  const domain = website.replace(/^https?:\/\/(www\.)?/, '');
  const dial = countryInfo(country)?.dial ?? '+1';
  const second = CONTACTS[(i * 5 + 3) % CONTACTS.length];
  const [first, last] = second.toLowerCase().split(' ');
  return {
    code,
    name,
    country,
    website,
    description: `${name} manufactures equipment used across the organization.`,
    logo: null,
    brandColor: color,
    status: INACTIVE.includes(name) ? 'Inactive' : 'Active',
    primaryContact: contact,
    designation: DESIGNATIONS[i % DESIGNATIONS.length],
    email,
    phone,
    secondaryContact: second,
    secondaryEmail: `${first}.${last}@${domain}`,
    secondaryPhone: phoneFor(dial, i + 97),
    address: { line1: hq[0], line2: '', city: hq[1], state: hq[2], postalCode: hq[3], country },
    supportPortal: `${website}/support`,
    supportEmail: `support@${domain}`,
    supportPhone: phone,
    standardWarrantyMonths: [12, 24, 36][i % 3],
    slaResponseHours: [4, 8, 24, 48][i % 4],
    defaultCurrency: country === 'USA' ? 'USD - US Dollar' : 'INR - Indian Rupee',
    paymentTerms: (['Net 30', 'Net 45', 'Net 60', 'Net 30'] as PaymentTerms[])[i % 4],
    preferred: i < 10 || i % 4 === 0,
    warrantyRegistration: i % 3 !== 2,
    autoCreateWarranty: true,
    documents: 1 + ((i * 3) % 7),
    createdOn: `${sampleDay(-700 + i * 7)}T10:30`,
    createdBy: ['Demo Admin', 'Isha Verma', 'Rohan Desai'][i % 3],
    updatedOn: `${sampleDay(-45 + i * 3)}T14:45`
  };
}

export function initialManufacturers(): ManufacturerRecord[] {
  // The manufacturers of the sample register (see SAMPLE_ASSETS); all fictional, Indian-registered.
  const HQ: [string, string, string][] = [['Pune', 'Maharashtra', '411019'], ['Bengaluru', 'Karnataka', '560001'], ['Mumbai', 'Maharashtra', '400051'], ['Hyderabad', 'Telangana', '500081']];
  return MANUFACTURERS.map((name, k) => {
    const [city, state, postal] = HQ[k % 3];
    const domain = domainOf(name);
    const code = `MFG-${manufacturerCode(name)}`;
    return record(
      k, name, code, 'India', CONTACTS[k % CONTACTS.length], `${['support', 'sales', 'info', 'enterprise'][k % 4]}@${domain}`,
      phoneFor('+91', k + 3), PALETTE[k % PALETTE.length], `https://www.${domain}`, [`${100 + ((k * 37) % 800)} Industrial Estate`, city, state, postal]
    );
  });
}

export function blankManufacturer(): ManufacturerRecord {
  return {
    code: '',
    name: '',
    country: '',
    website: '',
    description: '',
    logo: null,
    brandColor: PALETTE[0],
    status: 'Active',
    primaryContact: '',
    designation: '',
    email: '',
    phone: '',
    secondaryContact: '',
    secondaryEmail: '',
    secondaryPhone: '',
    address: { line1: '', line2: '', city: '', state: '', postalCode: '', country: '' },
    supportPortal: '',
    supportEmail: '',
    supportPhone: '',
    standardWarrantyMonths: 12,
    slaResponseHours: 24,
    defaultCurrency: 'INR - Indian Rupee',
    paymentTerms: 'Net 30',
    preferred: false,
    warrantyRegistration: true,
    autoCreateWarranty: true,
    documents: 0,
    createdOn: '',
    createdBy: '',
    updatedOn: ''
  };
}

export const BRAND_PALETTE = PALETTE;
