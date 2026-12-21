/**
 * THE sample dataset for the sales demo ("Demo Manufacturing Co."). Every mock page reads from here, so the numbers agree
 * everywhere: dashboard KPIs = Asset List totals = maintenance / inspection / disposal counts.
 *
 * Rules: fictional company, generic names and ids (AST-0001, TAG-0001, GW-01, Zone A), INR, dates relative to today.
 * No names from a real deployment. Nothing here is real data.
 *
 * dataMode (environment.dataMode): 'mock' shows this dataset; 'api' shows ONLY backend data. Pages must read mock data
 * through mockOnly() / isMockMode() so that api mode shows empty states instead of falling back to this file.
 */
import { environment } from '@a360/app-environment';

// ---------------------------------------------------------------- data mode

export type DataMode = 'mock' | 'api';

export function dataMode(): DataMode {
  return (environment as { dataMode?: DataMode }).dataMode === 'api' ? 'api' : 'mock';
}

export function isMockMode(): boolean {
  return dataMode() === 'mock';
}

/** The mock value in mock mode, `empty` in api mode. Wrap every read of this file's data in it. */
export function mockOnly<T>(read: () => T, empty: T): T {
  return isMockMode() ? read() : empty;
}

// ---------------------------------------------------------------- dates relative to today

const DAY = 86_400_000;
const NOW = new Date();
const pad = (n: number) => String(n).padStart(2, '0');

export const SAMPLE_NOW = NOW;

/** 'YYYY-MM-DD', `offset` days from today (negative = past). */
export function sampleDay(offset: number): string {
  const d = new Date(NOW.getTime() + offset * DAY);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/** Local 'YYYY-MM-DDTHH:MM', `offset` days from today at hh:mm. */
export function sampleDateTime(offset: number, time = '09:00'): string {
  return `${sampleDay(offset)}T${time}`;
}

/** Deterministic pseudo-random 0..1 for a pair of integers (same output on every load). */
export function sampleNoise(a: number, b: number): number {
  let s = (a * 374761393 + b * 668265263) >>> 0;
  s = Math.imul(s ^ (s >>> 13), 1274126177) >>> 0;
  return ((s ^ (s >>> 16)) >>> 0) / 4294967296;
}

// ---------------------------------------------------------------- company, people, vendors

export const SAMPLE_COMPANY = { name: 'Demo Manufacturing Co.', currency: 'INR', country: 'India' } as const;

/** Fictional staff (name, department). The first one is the signed-in demo user in approvals. */
export const SAMPLE_PEOPLE: { name: string; department: string; role: string }[] = [
  { name: 'Demo Admin', department: 'Administration', role: 'Administrator' },
  { name: 'Aarav Mehta', department: 'Production', role: 'Plant Manager' },
  { name: 'Isha Verma', department: 'Maintenance', role: 'Maintenance Planner' },
  { name: 'Rohan Desai', department: 'Maintenance', role: 'Technician' },
  { name: 'Neha Kulkarni', department: 'Quality', role: 'Quality Inspector' },
  { name: 'Vikram Joshi', department: 'Logistics', role: 'Warehouse Supervisor' },
  { name: 'Ananya Rao', department: 'IT', role: 'IT Administrator' },
  { name: 'Kabir Shah', department: 'Facilities', role: 'Facilities Lead' },
  { name: 'Meera Iyer', department: 'Safety', role: 'Safety Officer' },
  { name: 'Sanjay Patil', department: 'Finance', role: 'Finance Controller' },
];

/** Names of the people who do maintenance work (technician pick lists). Empty in api mode. */
export const SAMPLE_TECHNICIANS: string[] = mockOnly(() => SAMPLE_PEOPLE.filter((p) => ['Maintenance', 'Facilities'].includes(p.department)).map((p) => p.name), [] as string[]);

export const SAMPLE_VENDORS: string[] = ['Apex Industrial Supplies', 'Northwind Equipment Co.', 'Summit Service Partners', 'Orion Electricals'];

const MAKERS = {
  power: 'Meridian Power', climate: 'Vertex Climate', controls: 'Altair Controls', handling: 'Ironclad Handling', solar: 'Helios Solar',
  security: 'Sentinel Systems', compute: 'Quanta Devices', fire: 'Flameguard',
};

// ---------------------------------------------------------------- sites, zones, gateways

export interface SampleSite {
  id: string;
  name: string;
  code: string;
  type: string;
  city: string;
  country: string;
  lat: number;
  lng: number;
  /** Map colour and icon of the IoT overview's site cards. */
  color: string;
  image: 'factory' | 'warehouse';
  building: string;
  zones: string[];
  gateways: string[];
  /** Signal repeaters that extend the gateways' range. */
  repeaters: string[];
}

export const SAMPLE_SITES: SampleSite[] = [
  { id: 'site-01', name: 'Riverside Plant', code: 'S01', type: 'Manufacturing Plant', city: 'Pune', country: 'India', lat: 18.5204, lng: 73.8567, color: '#2563eb', image: 'factory', building: 'Production Block 1', zones: ['Zone A', 'Zone B', 'Zone C', 'Zone D'], gateways: ['GW-01', 'GW-02', 'GW-03'], repeaters: ['RP-01', 'RP-02'] },
  { id: 'site-02', name: 'Central Warehouse', code: 'S02', type: 'Warehouse', city: 'Bhiwandi', country: 'India', lat: 19.2813, lng: 73.0483, color: '#0d9488', image: 'warehouse', building: 'Warehouse Hall 1', zones: ['Zone A', 'Zone B'], gateways: ['GW-04', 'GW-05'], repeaters: ['RP-03'] },
  { id: 'site-03', name: 'Tech Park Office', code: 'S03', type: 'Office', city: 'Bengaluru', country: 'India', lat: 12.9716, lng: 77.5946, color: '#7c3aed', image: 'factory', building: 'Tower 1', zones: ['Floor 1', 'Floor 2'], gateways: [], repeaters: [] },
];

export const sampleSite = (id: string): SampleSite => SAMPLE_SITES.find((s) => s.id === id)!;

// ---------------------------------------------------------------- assets

export type SampleStatus = 'Active' | 'Under Maintenance' | 'In Repair' | 'In Storage' | 'Checked Out' | 'Disposed';
export type SampleCriticality = 'Critical' | 'High' | 'Medium' | 'Low';
export type SampleCondition = 'Good' | 'Fair' | 'Poor';
export type SampleNetwork = 'Online' | 'Idle' | 'Offline';
export type SampleIcon = 'generator' | 'chiller' | 'ups' | 'forklift' | 'fire' | 'ac' | 'laptop' | 'cctv' | 'transformer' | 'solar';

export interface SampleDevice {
  /** IoT tag id (TAG-0001). */
  tagId: string;
  network: SampleNetwork;
  gateway: string;
  firmware: string;
  battery: number;
  signal: number;
  temperature: number;
  vibration: number;
}

export interface SampleAsset {
  /** 1-based position in the register (AST-0001 = 1). */
  id: number;
  registrationId: string;
  /** Asset tag shown everywhere: AST-0001. */
  tag: string;
  name: string;
  category: string;
  subCategory: string;
  type: string;
  /** Key of the type's detail template (see SAMPLE_TYPES). */
  typeKey: string;
  siteId: string;
  siteName: string;
  building: string;
  floor: string;
  zone: string;
  room: string;
  /** "Building - Zone" as the Assets list shows it. */
  area: string;
  custodian: string;
  department: string;
  status: SampleStatus;
  criticality: SampleCriticality;
  condition: SampleCondition;
  health: number;
  prevHealth: number;
  utilization: number;
  manufacturer: string;
  model: string;
  serial: string;
  /** ISO dates (yyyy-mm-dd). */
  purchaseDate: string;
  cost: number;
  vendor: string;
  warrantyEnd: string;
  lastService: string;
  /** '' when nothing is scheduled (disposed / storage). */
  nextService: string;
  every: [number, string];
  documents: string[];
  image: string;
  icon: SampleIcon;
  /** IoT tag on the asset; null when it has no tracker. */
  device: SampleDevice | null;
  lat: number;
  lng: number;
  createdAt: string;
}

interface TypeDef {
  key: string;
  type: string;
  names: string[];
  models: string[];
  category: string;
  subCategory: string;
  maker: string;
  icon: SampleIcon;
  image: string;
  cost: number;
  every: [number, string];
  tracked: boolean;
}

export const SAMPLE_TYPES: Record<string, TypeDef> = {
  gen: { key: 'gen', type: 'Generator', names: ['Diesel Generator 250 kVA', 'Diesel Generator 500 kVA'], models: ['MP-250D', 'MP-500D'], category: 'Power Generation', subCategory: 'Diesel Generators', maker: MAKERS.power, icon: 'generator', image: 'asset-generator.svg', cost: 2_400_000, every: [6, 'Months'], tracked: false },
  chl: { key: 'chl', type: 'Chiller', names: ['HVAC Chiller 120 TR'], models: ['VC-120X'], category: 'HVAC', subCategory: 'Chillers', maker: MAKERS.climate, icon: 'chiller', image: 'asset-images/chiller-overview.svg', cost: 3_500_000, every: [3, 'Months'], tracked: false },
  ahu: { key: 'ahu', type: 'AHU', names: ['Air Handling Unit'], models: ['VC-AHU 30'], category: 'HVAC', subCategory: 'Air Handling Units', maker: MAKERS.climate, icon: 'chiller', image: 'asset-images/ahu-overview.svg', cost: 780_000, every: [3, 'Months'], tracked: false },
  ac: { key: 'ac', type: 'Air Conditioner', names: ['Split AC 5 Ton', 'Split AC 2 Ton'], models: ['VC-S140', 'VC-S071'], category: 'HVAC', subCategory: 'Split Air Conditioners', maker: MAKERS.climate, icon: 'ac', image: 'asset-images/ac-overview.svg', cost: 145_000, every: [6, 'Months'], tracked: false },
  ups: { key: 'ups', type: 'UPS', names: ['UPS 100 kVA', 'UPS 60 kVA'], models: ['AC-U100', 'AC-U060'], category: 'Electrical', subCategory: 'UPS Systems', maker: MAKERS.controls, icon: 'ups', image: 'asset-images/ups-overview.svg', cost: 1_250_000, every: [6, 'Months'], tracked: false },
  trf: { key: 'trf', type: 'Transformer', names: ['Transformer 1 MVA', 'Transformer 500 kVA'], models: ['MP-T1000', 'MP-T500'], category: 'Electrical', subCategory: 'Transformers', maker: MAKERS.power, icon: 'transformer', image: 'asset-images/transformer-overview.svg', cost: 1_800_000, every: [12, 'Months'], tracked: false },
  sol: { key: 'sol', type: 'Solar Panel', names: ['Solar Array 550 W'], models: ['HS-550'], category: 'Renewable Energy', subCategory: 'Solar Panels', maker: MAKERS.solar, icon: 'solar', image: 'asset-images/solar-array.svg', cost: 42_000, every: [6, 'Months'], tracked: false },
  flt: { key: 'flt', type: 'Forklift', names: ['Electric Forklift 2 Ton'], models: ['IH-E20'], category: 'Material Handling', subCategory: 'Forklifts', maker: MAKERS.handling, icon: 'forklift', image: 'asset-images/forklift-overview.svg', cost: 1_650_000, every: [3, 'Months'], tracked: true },
  pjk: { key: 'pjk', type: 'Pallet Jack', names: ['Electric Pallet Jack'], models: ['IH-P12'], category: 'Material Handling', subCategory: 'Pallet Jacks', maker: MAKERS.handling, icon: 'forklift', image: 'asset-images/palletjack-overview.svg', cost: 320_000, every: [3, 'Months'], tracked: true },
  trl: { key: 'trl', type: 'Trolley', names: ['Platform Trolley', 'Cage Trolley', 'Tugger Trolley'], models: ['IH-T300', 'IH-T450', 'IH-T450'], category: 'Material Handling', subCategory: 'Trolleys', maker: MAKERS.handling, icon: 'forklift', image: 'asset-images/trolley-overview.svg', cost: 78_000, every: [2, 'Months'], tracked: true },
  fpm: { key: 'fpm', type: 'Fire Pump', names: ['Fire Pump'], models: ['FG-NK150'], category: 'Safety & Security', subCategory: 'Fire Pumps', maker: MAKERS.fire, icon: 'fire', image: 'asset-images/firepump-overview.svg', cost: 620_000, every: [3, 'Months'], tracked: false },
  fap: { key: 'fap', type: 'Fire Alarm Panel', names: ['Fire Alarm Panel'], models: ['FG-3030'], category: 'Safety & Security', subCategory: 'Fire Alarm Panels', maker: MAKERS.fire, icon: 'fire', image: 'asset-images/alarmpanel-overview.svg', cost: 210_000, every: [6, 'Months'], tracked: false },
  cdm: { key: 'cdm', type: 'CCTV Camera', names: ['CCTV Camera - Dome'], models: ['SS-D2143'], category: 'Security', subCategory: 'CCTV Cameras', maker: MAKERS.security, icon: 'cctv', image: 'asset-images/cctvdome-overview.svg', cost: 18_000, every: [6, 'Months'], tracked: false },
  cbl: { key: 'cbl', type: 'CCTV Camera', names: ['CCTV Camera - Bullet'], models: ['SS-B1455'], category: 'Security', subCategory: 'CCTV Cameras', maker: MAKERS.security, icon: 'cctv', image: 'asset-images/cctvbullet-overview.svg', cost: 22_000, every: [6, 'Months'], tracked: false },
  lap: { key: 'lap', type: 'Laptop', names: ['Business Laptop 14"'], models: ['QD-L5440'], category: 'IT Equipment', subCategory: 'Laptops', maker: MAKERS.compute, icon: 'laptop', image: 'asset-images/laptop-overview.svg', cost: 95_000, every: [12, 'Months'], tracked: false },
};

/**
 * One row per asset: type key, variant index, site (0-2), zone index, status, criticality, network (tracked assets only).
 * 60 assets: 43 Active, 4 Under Maintenance, 2 In Repair, 4 In Storage, 3 Checked Out, 4 Disposed (see SAMPLE_COUNTS).
 */
type Spec = [type: string, variant: number, site: number, zone: number, status: SampleStatus, crit: SampleCriticality, net?: SampleNetwork];
const A: SampleStatus = 'Active';
const UM: SampleStatus = 'Under Maintenance';
const IR: SampleStatus = 'In Repair';
const IS: SampleStatus = 'In Storage';
const CO: SampleStatus = 'Checked Out';
const DI: SampleStatus = 'Disposed';

const SPECS: Spec[] = [
  // ---- Riverside Plant (30)
  ['gen', 0, 0, 0, A, 'Critical'], ['gen', 1, 0, 1, A, 'Critical'], ['gen', 0, 0, 2, UM, 'High'],
  ['chl', 0, 0, 0, A, 'High'], ['chl', 0, 0, 1, A, 'High'],
  ['ahu', 0, 0, 2, A, 'Medium'], ['ahu', 0, 0, 3, UM, 'Medium'],
  ['trf', 0, 0, 0, A, 'Critical'], ['trf', 1, 0, 1, A, 'High'], ['trf', 1, 0, 3, IR, 'High'],
  ['ups', 0, 0, 1, A, 'Critical'],
  ['flt', 0, 0, 0, A, 'High', 'Online'], ['flt', 0, 0, 1, A, 'High', 'Online'], ['flt', 0, 0, 2, IR, 'High', 'Offline'],
  ['pjk', 0, 0, 0, A, 'Low', 'Online'], ['pjk', 0, 0, 2, UM, 'Low', 'Offline'],
  ['trl', 0, 0, 0, A, 'Medium', 'Online'], ['trl', 0, 0, 0, A, 'Medium', 'Online'], ['trl', 0, 0, 1, A, 'Medium', 'Online'], ['trl', 1, 0, 1, A, 'Critical', 'Online'],
  ['trl', 1, 0, 2, IS, 'Medium', 'Idle'], ['trl', 2, 0, 2, A, 'Medium', 'Online'], ['trl', 2, 0, 3, CO, 'Medium', 'Idle'], ['trl', 0, 0, 3, DI, 'Low', 'Offline'],
  ['fpm', 0, 0, 1, A, 'Critical'], ['fpm', 0, 0, 3, UM, 'Critical'],
  ['fap', 0, 0, 0, A, 'High'],
  ['cdm', 0, 0, 0, A, 'Medium'], ['cdm', 0, 0, 2, A, 'Medium'],
  ['sol', 0, 0, 3, A, 'Low'],
  // ---- Central Warehouse (18)
  ['flt', 0, 1, 0, A, 'High', 'Online'], ['flt', 0, 1, 0, A, 'High', 'Online'], ['flt', 0, 1, 1, A, 'High', 'Online'],
  ['pjk', 0, 1, 0, A, 'Low', 'Online'], ['pjk', 0, 1, 1, A, 'Low', 'Idle'], ['pjk', 0, 1, 1, IS, 'Low', 'Idle'],
  ['trl', 0, 1, 0, A, 'Medium', 'Online'], ['trl', 0, 1, 0, A, 'Medium', 'Online'], ['trl', 1, 1, 0, A, 'Medium', 'Online'], ['trl', 1, 1, 1, IS, 'Medium', 'Idle'],
  ['trl', 2, 1, 1, A, 'Medium', 'Online'], ['trl', 2, 1, 1, DI, 'Low', 'Offline'],
  ['cdm', 0, 1, 0, DI, 'Medium'], ['cbl', 0, 1, 0, A, 'Medium'], ['cbl', 0, 1, 1, A, 'Medium'],
  ['fpm', 0, 1, 1, A, 'Critical'], ['fap', 0, 1, 0, A, 'High'], ['ac', 0, 1, 0, IS, 'Low'],
  // ---- Tech Park Office (12)
  ['lap', 0, 2, 0, A, 'Medium'], ['lap', 0, 2, 0, A, 'Medium'], ['lap', 0, 2, 1, CO, 'Low'], ['lap', 0, 2, 1, CO, 'Low'],
  ['ups', 1, 2, 0, A, 'High'], ['ups', 1, 2, 1, A, 'High'],
  ['ac', 0, 2, 0, A, 'Medium'], ['ac', 1, 2, 1, A, 'Low'], ['ac', 1, 2, 1, DI, 'Low'],
  ['ahu', 0, 2, 0, A, 'Medium'], ['cdm', 0, 2, 0, A, 'Medium'], ['fap', 0, 2, 0, A, 'High'],
];

const PEOPLE_BY_DEPT: Record<string, string[]> = {
  Production: ['Aarav Mehta'], Maintenance: ['Rohan Desai', 'Isha Verma'], Quality: ['Neha Kulkarni'], Logistics: ['Vikram Joshi'],
  IT: ['Ananya Rao'], Facilities: ['Kabir Shah'], Safety: ['Meera Iyer'],
};

function departmentOf(typeKey: string, site: number): string {
  if (typeKey === 'lap') return 'IT';
  if (typeKey === 'fpm' || typeKey === 'fap') return 'Safety';
  if (typeKey === 'cdm' || typeKey === 'cbl') return site === 1 ? 'Logistics' : 'Facilities';
  if (['flt', 'pjk', 'trl'].includes(typeKey)) return site === 1 ? 'Logistics' : 'Production';
  if (['chl', 'ahu', 'ac', 'ups'].includes(typeKey)) return site === 2 ? 'IT' : 'Facilities';
  return 'Maintenance';
}

const SERVICE_DOCS = ['Purchase Order.pdf', 'Invoice.pdf', 'Warranty Certificate.pdf', 'Inspection Report.pdf', 'Datasheet.pdf'];
const round1 = (v: number) => Math.round(v * 10) / 10;
const round6 = (v: number) => Math.round(v * 1e6) / 1e6;
const ZONE_OFFSET: [number, number][] = [[0.0006, -0.0009], [0.0007, 0.0008], [-0.0006, -0.0007], [-0.0007, 0.0009]];

function build(spec: Spec, i: number): SampleAsset {
  const [typeKey, variant, siteIdx, zoneIdx, status, criticality, net] = spec;
  const t = SAMPLE_TYPES[typeKey];
  const site = SAMPLE_SITES[siteIdx];
  const n = i + 1;
  const tag = `AST-${String(n).padStart(4, '0')}`;
  const department = departmentOf(typeKey, siteIdx);
  const pool = PEOPLE_BY_DEPT[department] ?? ['Kabir Shah'];
  const unassigned = status === 'In Storage' || status === 'Disposed';
  const custodian = unassigned ? '' : pool[n % pool.length];
  const zone = site.zones[zoneIdx % site.zones.length];
  const years = 1 + Math.floor(sampleNoise(n, 3) * 7) + (status === 'Disposed' ? 5 : 0);
  const purchaseDate = sampleDay(-Math.round(years * 365 + sampleNoise(n, 9) * 120));
  const health = status === 'Disposed' ? 28 + Math.floor(sampleNoise(n, 1) * 8)
    : status === 'In Repair' ? 38 + Math.floor(sampleNoise(n, 1) * 12)
    : status === 'Under Maintenance' ? 55 + Math.floor(sampleNoise(n, 1) * 10)
    : 76 + Math.floor(sampleNoise(n, 1) * 20);
  const prevHealth = Math.max(5, Math.min(99, health + (status === 'Active' ? Math.round(sampleNoise(n, 2) * 4 - 2) : 8 + Math.round(sampleNoise(n, 2) * 6))));
  const condition: SampleCondition = status === 'In Repair' || status === 'Disposed' ? 'Poor' : status === 'Under Maintenance' ? 'Fair' : 'Good';
  const cost = Math.round((t.cost * (0.85 + sampleNoise(n, 5) * 0.3)) / 1000) * 1000;
  const every = t.every;
  const lastService = sampleDay(-(10 + Math.floor(sampleNoise(n, 6) * 80)));
  // next service: some overdue (negative), most within the next 2 months; none when stored / disposed
  const nextOffset = Math.round(-12 + sampleNoise(n, 7) * 80);
  const nextService = unassigned ? '' : sampleDay(nextOffset);
  const gateway = site.gateways.length ? site.gateways[(zoneIdx + n) % site.gateways.length] : '';
  const device: SampleDevice | null = net && t.tracked && gateway
    ? {
        tagId: `TAG-${String(n).padStart(4, '0')}`,
        network: net,
        gateway,
        firmware: net === 'Offline' ? 'v4.0.3' : net === 'Idle' && n % 2 ? 'v4.1.0' : 'v4.2.1',
        battery: net === 'Offline' ? 8 + (n % 30) : net === 'Idle' ? 22 + (n % 45) : 66 + (n % 32),
        signal: net === 'Offline' ? 0 : -(50 + (n % 24)),
        temperature: round1(29 + sampleNoise(n, 11) * 7),
        vibration: net === 'Offline' ? round1(6 + sampleNoise(n, 12) * 3) : round1(0.4 + sampleNoise(n, 12) * 3.4),
      }
    : null;
  const [dLat, dLng] = ZONE_OFFSET[zoneIdx % 4];
  const utilization = status === 'Active' ? 60 + Math.floor(sampleNoise(n, 4) * 30) : status === 'Checked Out' ? 12 : status === 'In Storage' ? 9 : 0;
  const warrantyYear = Number(purchaseDate.slice(0, 4)) + 3;
  return {
    id: n,
    registrationId: `AR-${purchaseDate.slice(0, 4)}-${String(1000 + n)}`,
    tag,
    name: t.names[variant % t.names.length],
    category: t.category,
    subCategory: t.subCategory,
    type: t.type,
    typeKey,
    siteId: site.id,
    siteName: site.name,
    building: site.building,
    floor: siteIdx === 2 ? zone : 'Ground Floor',
    zone,
    room: siteIdx === 2 ? `Room ${zoneIdx + 1}0${(n % 4) + 1}` : `Bay ${zoneIdx + 1}`,
    area: `${site.building} - ${zone}`,
    custodian,
    department,
    status,
    criticality,
    condition,
    health,
    prevHealth,
    utilization,
    manufacturer: t.maker,
    model: t.models[variant % t.models.length],
    serial: `${t.maker.slice(0, 3).toUpperCase()}-${t.models[variant % t.models.length].replace(/[^A-Z0-9]/gi, '').slice(0, 6).toUpperCase()}-${52000 + n * 131}`,
    purchaseDate,
    cost,
    vendor: SAMPLE_VENDORS[n % SAMPLE_VENDORS.length],
    warrantyEnd: `${warrantyYear}${purchaseDate.slice(4)}`,
    lastService,
    nextService,
    every,
    documents: status === 'Disposed' ? SERVICE_DOCS.slice(0, 2) : SERVICE_DOCS.slice(0, 3 + (n % 3)),
    image: t.image,
    icon: t.icon,
    device,
    lat: round6(site.lat + dLat + (n % 3) * 0.0002),
    lng: round6(site.lng + dLng + (n % 2) * 0.0002),
    createdAt: `${purchaseDate}T09:${pad(10 + (n % 50))}:00Z`,
  };
}

export const SAMPLE_ASSETS: SampleAsset[] = SPECS.map(build);

export const sampleAssetByTag = (tag: string | null | undefined): SampleAsset | undefined => (tag ? SAMPLE_ASSETS.find((a) => a.tag === tag) : undefined);

// ---------------------------------------------------------------- counts (the single source of every headline number)

const STATUS_LIST: SampleStatus[] = ['Active', 'Under Maintenance', 'In Repair', 'Checked Out', 'In Storage', 'Disposed'];

function countBy<T extends string>(keys: readonly T[], pick: (a: SampleAsset) => T): Record<T, number> {
  const out = {} as Record<T, number>;
  for (const k of keys) out[k] = SAMPLE_ASSETS.filter((a) => pick(a) === k).length;
  return out;
}

export const SAMPLE_COUNTS = {
  assets: SAMPLE_ASSETS.length,
  byStatus: countBy(STATUS_LIST, (a) => a.status),
  bySite: countBy(SAMPLE_SITES.map((s) => s.id), (a) => a.siteId),
  tracked: SAMPLE_ASSETS.filter((a) => a.device).length,
};

// ---------------------------------------------------------------- work orders (Maintenance module + dashboards)

export type SampleWoStatus = 'Open' | 'In Progress' | 'On Hold' | 'Completed';
export type SampleWoKind = 'Preventive' | 'Corrective' | 'Predictive';

export interface SampleWorkOrder {
  code: string;
  assetTag: string;
  kind: SampleWoKind;
  priority: SampleCriticality;
  status: SampleWoStatus;
  title: string;
  /** ISO dates. */
  created: string;
  due: string;
  completed: string | null;
  assignee: string;
  /** Total cost in INR (planned for open orders, actual for completed). */
  cost: number;
  /** True when open and past its due date. */
  overdue: boolean;
}

const TECHS = ['Rohan Desai', 'Isha Verma', 'Kabir Shah'];

function buildWorkOrders(): SampleWorkOrder[] {
  const out: Omit<SampleWorkOrder, 'code' | 'overdue'>[] = [];
  const push = (a: SampleAsset, kind: SampleWoKind, status: SampleWoStatus, createdOff: number, dueOff: number, doneOff: number | null, title: string) => {
    out.push({
      assetTag: a.tag, kind, priority: a.criticality, status, title,
      created: sampleDay(createdOff), due: sampleDay(dueOff), completed: doneOff === null ? null : sampleDay(doneOff),
      assignee: TECHS[a.id % TECHS.length], cost: Math.round((a.cost * (kind === 'Corrective' ? 0.04 : 0.012)) / 100) * 100,
    });
  };
  // every asset under maintenance / in repair has an open corrective work order
  for (const a of SAMPLE_ASSETS.filter((x) => x.status === 'Under Maintenance' || x.status === 'In Repair')) {
    const inProgress = a.status === 'Under Maintenance';
    push(a, 'Corrective', inProgress ? 'In Progress' : 'On Hold', -(3 + (a.id % 6)), inProgress ? 2 + (a.id % 5) : -(1 + (a.id % 3)), null,
      inProgress ? `Scheduled overhaul - ${a.name}` : `Repair - ${a.name}`);
  }
  // preventive orders for active assets whose next service is within 21 days (or overdue)
  for (const a of SAMPLE_ASSETS.filter((x) => x.status === 'Active' && x.nextService)) {
    const due = Math.round((new Date(a.nextService).getTime() - NOW.getTime()) / DAY);
    if (due <= 21) push(a, 'Preventive', due < 0 ? 'Open' : due < 7 ? 'In Progress' : 'Open', -(5 + (a.id % 9)), due, null, `${a.every[0]}-${a.every[1].toLowerCase().replace(/s$/, '')} service - ${a.name}`);
  }
  // predictive: three active critical assets with a degrading health score
  for (const a of SAMPLE_ASSETS.filter((x) => x.status === 'Active' && x.criticality === 'Critical' && x.prevHealth - x.health >= 0).slice(0, 3)) {
    push(a, 'Predictive', 'Open', -2, 10 + (a.id % 5), null, `Condition alert - ${a.name}`);
  }
  // completed history: every 3rd active asset had a service in the last 90 days
  for (const a of SAMPLE_ASSETS.filter((x) => x.status === 'Active' && x.id % 3 === 0)) {
    const done = new Date(a.lastService).getTime();
    const doneOff = Math.round((done - NOW.getTime()) / DAY);
    push(a, 'Preventive', 'Completed', doneOff - 6, doneOff - 1, doneOff, `Routine service - ${a.name}`);
  }
  return out
    .sort((x, y) => (x.status === 'Completed' ? 1 : 0) - (y.status === 'Completed' ? 1 : 0) || x.due.localeCompare(y.due))
    .map((w, i) => ({ ...w, code: `WO-${String(i + 1).padStart(4, '0')}`, overdue: w.status !== 'Completed' && w.due < sampleDay(0) }));
}

export const SAMPLE_WORK_ORDERS: SampleWorkOrder[] = buildWorkOrders();

export const SAMPLE_WORK_ORDER_COUNTS = {
  total: SAMPLE_WORK_ORDERS.length,
  open: SAMPLE_WORK_ORDERS.filter((w) => w.status === 'Open').length,
  inProgress: SAMPLE_WORK_ORDERS.filter((w) => w.status === 'In Progress').length,
  onHold: SAMPLE_WORK_ORDERS.filter((w) => w.status === 'On Hold').length,
  completed: SAMPLE_WORK_ORDERS.filter((w) => w.status === 'Completed').length,
  overdue: SAMPLE_WORK_ORDERS.filter((w) => w.overdue).length,
};

// ---------------------------------------------------------------- disposal requests (Assets > Asset Disposal)

export type SampleDisposalStatus = 'Draft' | 'Pending' | 'Approved' | 'Completed' | 'Rejected' | 'Cancelled';
export type SampleDisposalMethod = 'Recycle' | 'Return to Vendor' | 'Donate' | 'Scrap' | 'Sell' | 'Auction';

export interface SampleDisposal {
  assetTag: string;
  method: SampleDisposalMethod;
  status: SampleDisposalStatus;
  /** Days before today the request was raised. */
  daysAgo: number;
  reason: string;
  /** Estimated recovery value in INR. */
  value: number;
}

/**
 * 12 requests, newest first: 1 Draft, 3 Pending, 2 Approved, 4 Completed, 1 Rejected, 1 Cancelled. Each Completed request is
 * for one of the 4 assets with status Disposed; every other request is for an asset still in the register (poor condition,
 * in repair, in storage or surplus). Tiles: 12 / 3 pending / 4 completed / 1 rejected.
 */
function disposalPlan(): SampleDisposal[] {
  const disposed = SAMPLE_ASSETS.filter((a) => a.status === 'Disposed').map((a) => a.tag);
  const live = SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed');
  const poor = live.filter((a) => a.status === 'In Repair' || a.status === 'In Storage' || a.condition !== 'Good');
  const rest = live.filter((a) => !poor.includes(a)).sort((x, y) => x.health - y.health);
  const pool = [...poor, ...rest].map((a) => a.tag);
  const methods: SampleDisposalMethod[] = ['Scrap', 'Recycle', 'Sell', 'Return to Vendor', 'Auction', 'Donate'];
  const reasons = ['End of Life', 'Damaged Beyond Repair', 'Obsolete', 'Replaced by Upgrade', 'Surplus'];
  const statuses: SampleDisposalStatus[] = ['Pending', 'Draft', 'Pending', 'Pending', 'Completed', 'Approved', 'Approved', 'Completed', 'Completed', 'Rejected', 'Cancelled', 'Completed'];
  let p = 0;
  let d = 0;
  return statuses.map((status, i) => {
    const tag = status === 'Completed' ? disposed[d++] : pool[p++];
    const a = sampleAssetByTag(tag)!;
    return {
      assetTag: tag, status, method: methods[(i + a.id) % methods.length], reason: reasons[(i + a.id) % reasons.length],
      daysAgo: 1 + Math.round(i * 4.6), value: Math.round((a.cost * (0.04 + sampleNoise(a.id, 8) * 0.08)) / 100) * 100,
    };
  });
}

export const SAMPLE_DISPOSALS: SampleDisposal[] = disposalPlan();

// ---------------------------------------------------------------- inspections (Inspection module + dashboards)

export type SampleInspectionStatus = 'Scheduled' | 'In Progress' | 'Completed' | 'Overdue';

export interface SampleInspection {
  code: string;
  assetTag: string;
  title: string;
  status: SampleInspectionStatus;
  /** Days from today (negative = past). */
  dayOffset: number;
  inspector: string;
  /** Completed inspections only: 'Pass' | 'Pass with remarks' | 'Fail'. */
  result: 'Pass' | 'Pass with remarks' | 'Fail' | null;
}

function buildInspections(): SampleInspection[] {
  const inspectors = ['Neha Kulkarni', 'Meera Iyer', 'Kabir Shah'];
  const active = SAMPLE_ASSETS.filter((a) => a.status === 'Active');
  const out: SampleInspection[] = [];
  const add = (a: SampleAsset, status: SampleInspectionStatus, dayOffset: number, result: SampleInspection['result'], kind: string) =>
    out.push({ code: '', assetTag: a.tag, title: `${kind} - ${a.name}`, status, dayOffset, inspector: inspectors[a.id % inspectors.length], result });
  // 4 overdue, 5 in progress, 10 scheduled, 16 completed = 35 inspections
  active.filter((_, i) => i % 5 === 0).slice(0, 4).forEach((a, i) => add(a, 'Overdue', -(2 + i * 3), null, 'Safety inspection'));
  active.filter((_, i) => i % 5 === 1).slice(0, 5).forEach((a) => add(a, 'In Progress', 0, null, 'Condition inspection'));
  active.filter((_, i) => i % 3 === 2).slice(0, 10).forEach((a, i) => add(a, 'Scheduled', 1 + i * 3, null, i % 2 ? 'Preventive inspection' : 'Statutory inspection'));
  active.filter((_, i) => i % 2 === 0).slice(0, 16).forEach((a, i) => add(a, 'Completed', -(2 + i * 4), i % 8 === 7 ? 'Fail' : i % 4 === 3 ? 'Pass with remarks' : 'Pass', 'Condition inspection'));
  return out.map((x, i) => ({ ...x, code: `INS-${String(i + 1).padStart(4, '0')}` }));
}

export const SAMPLE_INSPECTIONS: SampleInspection[] = buildInspections();

export const SAMPLE_INSPECTION_COUNTS = {
  total: SAMPLE_INSPECTIONS.length,
  scheduled: SAMPLE_INSPECTIONS.filter((i) => i.status === 'Scheduled').length,
  inProgress: SAMPLE_INSPECTIONS.filter((i) => i.status === 'In Progress').length,
  completed: SAMPLE_INSPECTIONS.filter((i) => i.status === 'Completed').length,
  overdue: SAMPLE_INSPECTIONS.filter((i) => i.status === 'Overdue').length,
  failed: SAMPLE_INSPECTIONS.filter((i) => i.result === 'Fail').length,
};
