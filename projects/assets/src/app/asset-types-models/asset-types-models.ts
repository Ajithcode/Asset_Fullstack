import { Component, HostListener } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  AirVent,
  Archive,
  Armchair,
  BatteryCharging,
  BellRing,
  Boxes,
  Car,
  Cctv,
  Check,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  CircuitBoard,
  Cog,
  Container,
  Drill,
  EllipsisVertical,
  ExternalLink,
  Eye,
  Fan,
  FileStack,
  Factory,
  Flame,
  Forklift,
  GitBranch,
  Globe,
  Hexagon,
  History,
  ImageUp,
  Inbox,
  Info,
  KeyRound,
  Laptop,
  Layers,
  LayoutTemplate,
  Link2,
  Lock,
  Monitor,
  Network,
  Package,
  Plus,
  Power,
  PowerOff,
  Printer,
  Puzzle,
  Ruler,
  Search,
  Server,
  Snowflake,
  SquarePen,
  ToggleRight,
  Trash2,
  Truck,
  Wind,
  X,
  Zap,
} from 'lucide-angular';

type Status = 'Active' | 'Inactive';
/** Data-source codes from the owner review: FE frontend input, LM linked master, BE backend-calculated. */
type DataSource = 'FE' | 'LM' | 'BE';

/** One published version of a model template. Assets keep the version they were approved on. */
interface ModelVersion {
  v: number;
  date: string;
  by: string;
  change: string;
  /** Approved assets registered on this version. */
  assets: number;
}

/** Model Master record (review 4.4). */
interface ModelSpec {
  specs: { label: string; value: string }[];
  warrantyMonths: number;
  usefulLifeYears: number;
  /** Model Component Template code ('' when none). */
  componentTemplate: string;
  spareParts: string[];
  maintenanceTemplate: string;
  inspectionTemplate: string;
  meters: string[];
  sensors: string[];
  documents: string[];
  images: number;
  /** ISO date, '' when not announced. */
  endOfSupport: string;
  version: number;
  versions: ModelVersion[];
}

interface AssetModel {
  id: number;
  name: string;
  /** Model number (shown as "Model Number"). */
  code: string;
  manufacturer: string;
  assetCount: number;
  status: Status;
  spec: ModelSpec;
}

/** Manufacturer Master (review 4.4, P0). */
interface Manufacturer {
  id: number;
  name: string;
  code: string;
  country: string;
  website: string;
  support: string;
  status: Status;
}

interface ComponentLine {
  name: string;
  partNo: string;
  qty: number;
  replaceable: boolean;
}

/** Model Component Template (review 4.4, P1): standard components created with each new asset of a model. */
interface ComponentTemplate {
  code: string;
  name: string;
  typeCode: string;
  version: number;
  updated: string;
  status: Status;
  components: ComponentLine[];
}

type DrawerTab = 'overview' | 'components' | 'service' | 'versions' | 'inherit';

interface AssetType {
  id: number;
  name: string;
  code: string;
  category: string;
  description: string;
  status: Status;
  icon: keyof AssetTypesModels['typeIcons'];
  /** Uploaded image as a data URL; the icon is shown when absent. */
  image?: string;
  models: AssetModel[];
}

/** A model with the asset type it belongs to, as listed on the Models tab. */
interface ModelRow {
  m: AssetModel;
  t: AssetType;
}

type PageTab = 'types' | 'models' | 'manufacturers' | 'templates';

interface TypeForm {
  name: string;
  code: string;
  category: string;
  description: string;
  status: Status;
}

interface ModelForm {
  name: string;
  code: string;
  manufacturer: string;
  status: Status;
  warrantyMonths: number;
  usefulLifeYears: number;
  endOfSupport: string;
}

interface ManufacturerForm {
  name: string;
  code: string;
  country: string;
  website: string;
  support: string;
  status: Status;
}

/**
 * Client-side pagination state for one table. `page` is the requested page; reads clamp it to the
 * row count so deleting or filtering rows never leaves the table on an empty page.
 */
class Pager {
  page = 1;
  size = 10;

  totalPages(count: number): number {
    return Math.max(1, Math.ceil(count / this.size));
  }

  current(count: number): number {
    return Math.min(this.page, this.totalPages(count));
  }

  pages(count: number): number[] {
    return Array.from({ length: this.totalPages(count) }, (_, i) => i + 1);
  }

  slice<T>(rows: T[]): T[] {
    const start = (this.current(rows.length) - 1) * this.size;
    return rows.slice(start, start + this.size);
  }

  start(count: number): number {
    return count ? (this.current(count) - 1) * this.size + 1 : 0;
  }

  end(count: number): number {
    return Math.min(this.current(count) * this.size, count);
  }

  go(p: number, count: number): void {
    if (p >= 1 && p <= this.totalPages(count)) this.page = p;
  }
}

let nextId = 1;

interface TypeSeed {
  name: string;
  code: string;
  category: string;
  description: string;
  icon: AssetType['icon'];
  manufacturers: string[];
  modelCount: number;
  status?: Status;
}

// Generator / Transformer are asset TYPES (under the Power Generation / Power Distribution subcategories), never categories.
const TYPE_SEEDS: TypeSeed[] = [
  { name: 'Generator', code: 'GEN', category: 'Power Generation', description: 'Diesel / Gas Generators', icon: 'generator', manufacturers: ['Caterpillar', 'Cummins', 'Perkins', 'Kohler'], modelCount: 6 },
  { name: 'Transformer', code: 'TRF', category: 'Power Distribution', description: 'Power transformers and distribution transformers used in electrical power systems.', icon: 'transformer', manufacturers: [], modelCount: 0 },
  { name: 'UPS', code: 'UPS', category: 'Power Generation', description: 'Uninterruptible Power Supply', icon: 'ups', manufacturers: ['APC', 'Eaton', 'Vertiv'], modelCount: 5 },
  { name: 'Switchgear', code: 'SWG', category: 'Power Distribution', description: 'LV / MV Switchgear', icon: 'switchgear', manufacturers: ['ABB', 'Schneider', 'Siemens'], modelCount: 7 },
  { name: 'Control Panel', code: 'CP', category: 'Power Distribution', description: 'Electrical Control Panels', icon: 'panel', manufacturers: ['Rittal', 'Schneider', 'ABB'], modelCount: 5 },
  { name: 'Chiller', code: 'CHL', category: 'HVAC', description: 'Chillers', icon: 'chiller', manufacturers: ['Carrier', 'Trane', 'York'], modelCount: 6 },
  { name: 'AHU', code: 'AHU', category: 'HVAC', description: 'Air Handling Units', icon: 'ahu', manufacturers: ['Trane', 'Daikin'], modelCount: 4 },
  { name: 'Split AC', code: 'SAC', category: 'HVAC', description: 'Split Air Conditioners', icon: 'ac', manufacturers: ['Daikin', 'LG', 'Mitsubishi'], modelCount: 6 },
  { name: 'CCTV Camera', code: 'CCTV', category: 'Security & Safety', description: 'Security Cameras', icon: 'cctv', manufacturers: ['Hikvision', 'Axis'], modelCount: 4 },
  { name: 'Laptop', code: 'LAP', category: 'IT Equipment', description: 'Laptops', icon: 'laptop', manufacturers: ['Dell', 'HP', 'Lenovo', 'Apple'], modelCount: 12 },
  { name: 'Desktop', code: 'DSK', category: 'IT Equipment', description: 'Desktop Computers and Workstations', icon: 'desktop', manufacturers: ['Dell', 'HP', 'Lenovo'], modelCount: 6 },
  { name: 'Server', code: 'SRV', category: 'IT Equipment', description: 'Rack and Tower Servers', icon: 'server', manufacturers: ['Dell', 'HPE'], modelCount: 4 },
  { name: 'Network Switch', code: 'NSW', category: 'IT Equipment', description: 'Managed / Unmanaged Switches', icon: 'network', manufacturers: ['Cisco', 'Aruba'], modelCount: 5 },
  { name: 'Printer', code: 'PRN', category: 'IT Equipment', description: 'Printers, Scanners and MFPs', icon: 'printer', manufacturers: ['HP', 'Canon', 'Ricoh'], modelCount: 3 },
  { name: 'Fire Alarm Panel', code: 'FAP', category: 'Security & Safety', description: 'Fire Alarm Control Panels', icon: 'alarm', manufacturers: ['Honeywell', 'Siemens'], modelCount: 3 },
  { name: 'Access Controller', code: 'ACC', category: 'Security & Safety', description: 'Door Controllers and Card Readers', icon: 'access', manufacturers: ['HID', 'Suprema'], modelCount: 4 },
  { name: 'Fire Pump', code: 'FP', category: 'Security & Safety', description: 'Fire Fighting Pumps', icon: 'fire', manufacturers: ['Grundfos', 'Xylem'], modelCount: 2 },
  { name: 'Forklift', code: 'FLT', category: 'Material Handling', description: 'Electric / Diesel Forklifts', icon: 'forklift', manufacturers: ['Toyota', 'Linde', 'Jungheinrich'], modelCount: 5 },
  { name: 'Conveyor', code: 'CNV', category: 'Material Handling', description: 'Belt and Roller Conveyors', icon: 'conveyor', manufacturers: ['Interroll', 'Dorner'], modelCount: 3 },
  { name: 'Crane', code: 'CRN', category: 'Material Handling', description: 'Overhead and Gantry Cranes', icon: 'crane', manufacturers: ['Konecranes', 'Demag'], modelCount: 2, status: 'Inactive' },
  { name: 'Car', code: 'CAR', category: 'Vehicles & Fleet', description: 'Passenger Cars and SUVs', icon: 'car', manufacturers: ['Toyota', 'Nissan', 'Hyundai'], modelCount: 6 },
  { name: 'Truck', code: 'TRK', category: 'Vehicles & Fleet', description: 'Light and Heavy Trucks', icon: 'truck', manufacturers: ['Isuzu', 'Volvo'], modelCount: 4 },
  { name: 'Power Drill', code: 'PDR', category: 'Tools & Instruments', description: 'Cordless and Corded Drills', icon: 'drill', manufacturers: ['Bosch', 'Makita', 'DeWalt'], modelCount: 5 },
  { name: 'Multimeter', code: 'MLT', category: 'Tools & Instruments', description: 'Digital Multimeters', icon: 'meter', manufacturers: ['Fluke', 'Keysight'], modelCount: 3 },
  { name: 'Filing Cabinet', code: 'CAB', category: 'Furniture & Fixtures', description: 'Filing and Storage Cabinets', icon: 'cabinet', manufacturers: ['Steelcase', 'Herman Miller'], modelCount: 2 },
];

/** Parent category of each subcategory used by asset types (Category › Subcategory). */
const PARENT_CATEGORY: Record<string, string> = {
  'Power Generation': 'Machinery & Equipment',
  'Power Distribution': 'Machinery & Equipment',
  HVAC: 'Machinery & Equipment',
  'Material Handling': 'Machinery & Equipment',
};

/** Asset tag numbering rule inherited from the category (see Asset Categories › Defaults & Rules). */
const CATEGORY_NUMBERING: Record<string, string> = {
  'Machinery & Equipment': '{TYPE}-#####',
  'IT Equipment': 'IT-{TYPE}-####',
  'Vehicles & Fleet': 'VEH-#####',
};

/** Generator models — one Model Master: AST-0001 is a Meridian Power MP-250D (Diesel Generator 250 kVA). */
const GENERATOR_MODELS: Omit<AssetModel, 'id' | 'spec'>[] = [
  { name: 'C250D6E', code: 'C250D6E', manufacturer: 'Caterpillar', assetCount: 18, status: 'Active' },
  { name: 'C500D5', code: 'C500D5', manufacturer: 'Caterpillar', assetCount: 10, status: 'Active' },
  { name: 'C275D5', code: 'C275D5', manufacturer: 'Cummins', assetCount: 12, status: 'Active' },
  { name: 'P300E', code: 'P300E', manufacturer: 'Perkins', assetCount: 8, status: 'Active' },
  { name: 'KD300', code: 'KD300', manufacturer: 'Kohler', assetCount: 8, status: 'Active' },
  { name: 'KD150', code: 'KD150', manufacturer: 'Kohler', assetCount: 0, status: 'Inactive' },
];

/** Type-level defaults used to build each model's master record. */
interface TypeDefaults {
  specs: [string, string][];
  warranty: number;
  life: number;
  maintenance: string;
  inspection: string;
  meters: string[];
  sensors: string[];
  spares: string[];
  template: string;
}

const TYPE_DEFAULTS: Record<string, TypeDefaults> = {
  GEN: {
    specs: [['Prime Power', '250 kVA / 200 kW'], ['Voltage', '415 V, 3-phase, 50 Hz'], ['Engine', 'Cat C9, 6-cyl diesel'], ['Fuel Tank', '500 L'], ['Fuel Consumption', '52 L/h @ 100% load'], ['Weight', '2,650 kg']],
    warranty: 24,
    life: 20,
    maintenance: 'PM – Diesel Generator (250 h / Quarterly)',
    inspection: 'Generator Load Bank Test',
    meters: ['Run Hours (h)', 'Fuel Level (%)', 'Output Energy (kWh)'],
    sensors: ['Coolant Temperature Sensor', 'Vibration Sensor (BLE)', 'Fuel Level Sensor'],
    spares: ['1R-0751 Fuel Filter', '1R-0739 Oil Filter', '142-1339 Air Filter', 'Starter Battery 12 V'],
    template: 'CT-GEN-STD',
  },
  TRF: {
    specs: [['Rating', '1,000 kVA'], ['Voltage Ratio', '11 kV / 433 V'], ['Cooling', 'ONAN'], ['Vector Group', 'Dyn11'], ['Impedance', '5%']],
    warranty: 36,
    life: 30,
    maintenance: 'Transformer Oil Test (Annual)',
    inspection: 'Electrical Thermography Inspection',
    meters: ['Load (kVA)', 'Oil Temperature (°C)'],
    sensors: ['Oil Temperature Sensor', 'Dissolved Gas Analyser'],
    spares: ['Silica Gel Breather', 'HV Bushing 12 kV', 'Buchholz Relay'],
    template: 'CT-TRF-OIL',
  },
  UPS: {
    specs: [['Capacity', '60 kVA'], ['Topology', 'Online double-conversion'], ['Backup Time', '30 min @ full load'], ['Battery', '40 × 12 V VRLA']],
    warranty: 24,
    life: 10,
    maintenance: 'UPS Battery & Fan Service (Semi-annual)',
    inspection: 'Electrical Thermography Inspection',
    meters: ['Load (%)', 'Battery Autonomy (min)'],
    sensors: ['Battery Monitoring Sensor', 'Room Temperature Sensor'],
    spares: ['VRLA Battery 12 V 100 Ah', 'Cooling Fan Kit'],
    template: 'CT-UPS-STD',
  },
  CHL: {
    specs: [['Cooling Capacity', '300 TR'], ['Refrigerant', 'R-134a'], ['Compressor', 'Screw × 2'], ['Power Input', '210 kW']],
    warranty: 24,
    life: 20,
    maintenance: 'HVAC Filter & Coil Service (Monthly)',
    inspection: 'General Equipment Safety Checklist',
    meters: ['Run Hours (h)', 'Energy (kWh)'],
    sensors: ['Chilled Water Temperature Sensor', 'Vibration Sensor (BLE)'],
    spares: ['Oil Filter Kit', 'Expansion Valve'],
    template: 'CT-CHL-STD',
  },
  LAP: {
    specs: [['Processor', 'Intel Core i7'], ['Memory', '16 GB'], ['Storage', '512 GB SSD'], ['Display', '14" FHD']],
    warranty: 36,
    life: 4,
    maintenance: 'IT Hardware Health Check (Semi-annual)',
    inspection: '— None —',
    meters: [],
    sensors: ['BLE Asset Tag'],
    spares: ['Battery Pack', 'USB-C Charger 65 W'],
    template: 'CT-LAP-STD',
  },
};

const GENERIC_DEFAULTS: TypeDefaults = {
  specs: [['Rated Capacity', 'As per datasheet'], ['Dimensions (W × D × H)', 'As per datasheet'], ['Weight', 'As per datasheet']],
  warranty: 12,
  life: 8,
  maintenance: 'PM – General Equipment (Annual)',
  inspection: 'General Equipment Safety Checklist',
  meters: [],
  sensors: [],
  spares: [],
  template: '',
};

/** Builds a model's master record, with a version history whose asset counts add up to the model's assets. */
function buildSpec(typeCode: string, m: Omit<AssetModel, 'id' | 'spec'>, seed: number): ModelSpec {
  const d = TYPE_DEFAULTS[typeCode] ?? GENERIC_DEFAULTS;
  if (typeCode === 'GEN' && m.code === 'C250D6E') {
    return {
      specs: d.specs.map(([label, value]) => ({ label, value })),
      warrantyMonths: 24,
      usefulLifeYears: 20,
      componentTemplate: 'CT-GEN-C250',
      spareParts: d.spares,
      maintenanceTemplate: d.maintenance,
      inspectionTemplate: d.inspection,
      meters: d.meters,
      sensors: d.sensors,
      documents: ['C250D6E Operation & Maintenance Manual.pdf', 'C250D6E Datasheet.pdf', 'Wiring Diagram EMCP 4.2.pdf'],
      images: 3,
      endOfSupport: '2034-12-31',
      version: 3,
      versions: [
        { v: 1, date: '2022-03-14', by: 'Asset Admin', change: 'Initial model template', assets: 6 },
        { v: 2, date: '2023-08-02', by: 'Reliability Engineer', change: 'Added coolant temperature sensor; 250 h oil service', assets: 9 },
        { v: 3, date: '2025-02-10', by: 'Asset Admin', change: 'Updated spare parts list (fuel filter 1R-0751)', assets: 3 },
      ],
    };
  }
  const version = 1 + (seed % 3);
  const versions: ModelVersion[] = [];
  let remaining = m.assetCount;
  for (let v = 1; v <= version; v++) {
    const assets = v === version ? remaining : Math.floor(remaining / 2);
    remaining -= assets;
    versions.push({
      v,
      date: `${2021 + v}-0${(seed % 8) + 1}-1${v}`,
      by: v === 1 ? 'Asset Admin' : 'Reliability Engineer',
      change: v === 1 ? 'Initial model template' : v === 2 ? 'Updated maintenance template' : 'Revised technical specifications',
      assets,
    });
  }
  return {
    specs: d.specs.map(([label, value]) => ({ label, value })),
    warrantyMonths: d.warranty,
    usefulLifeYears: d.life,
    componentTemplate: d.template,
    spareParts: d.spares,
    maintenanceTemplate: d.maintenance,
    inspectionTemplate: d.inspection,
    meters: d.meters,
    sensors: d.sensors,
    documents: [`${m.code} Datasheet.pdf`, `${m.code} User Manual.pdf`],
    images: 1 + (seed % 3),
    endOfSupport: m.status === 'Inactive' ? '2025-12-31' : `${2030 + (seed % 6)}-12-31`,
    version,
    versions,
  };
}

/** Manufacturer Master seed: name | code | country | website. */
const MANUFACTURER_SEED = `Caterpillar|CAT|United States|www.cat.com
Cummins|CMI|United States|www.cummins.com
Perkins|PRK|United Kingdom|www.perkins.com
Kohler|KOH|United States|www.kohlerpower.com
ABB|ABB|Switzerland|www.abb.com
Siemens|SIE|Germany|www.siemens.com
Schneider|SCH|France|www.se.com
Eaton|ETN|Ireland|www.eaton.com
GE|GE|United States|www.ge.com
Hitachi|HIT|Japan|www.hitachi.com
APC|APC|United States|www.apc.com
Vertiv|VRT|United States|www.vertiv.com
Rittal|RIT|Germany|www.rittal.com
Carrier|CAR|United States|www.carrier.com
Trane|TRN|Ireland|www.trane.com
York|YRK|United States|www.york.com
Daikin|DKN|Japan|www.daikin.com
LG|LG|South Korea|www.lg.com
Mitsubishi|MIT|Japan|www.mitsubishielectric.com
Hikvision|HIK|China|www.hikvision.com
Axis|AXS|Sweden|www.axis.com
Dell|DEL|United States|www.dell.com
HP|HP|United States|www.hp.com
Lenovo|LNV|China|www.lenovo.com
Apple|APL|United States|www.apple.com
HPE|HPE|United States|www.hpe.com
Cisco|CSC|United States|www.cisco.com
Aruba|ARB|United States|www.arubanetworks.com
Canon|CAN|Japan|www.canon.com
Ricoh|RIC|Japan|www.ricoh.com
Honeywell|HON|United States|www.honeywell.com
HID|HID|United States|www.hidglobal.com
Suprema|SUP|South Korea|www.supremainc.com
Grundfos|GRF|Denmark|www.grundfos.com
Xylem|XYL|United States|www.xylem.com
Toyota|TYT|Japan|www.toyota-industries.com
Linde|LND|Germany|www.linde-mh.com
Jungheinrich|JHR|Germany|www.jungheinrich.com
Interroll|ITR|Switzerland|www.interroll.com
Dorner|DOR|United States|www.dornerconveyors.com
Konecranes|KON|Finland|www.konecranes.com
Demag|DMG|Germany|www.demagcranes.com
Nissan|NSN|Japan|www.nissan-global.com
Hyundai|HYU|South Korea|www.hyundai.com
Isuzu|ISZ|Japan|www.isuzu.com
Volvo|VOL|Sweden|www.volvogroup.com
Bosch|BSH|Germany|www.bosch.com
Makita|MAK|Japan|www.makita.com
DeWalt|DWT|United States|www.dewalt.com
Fluke|FLK|United States|www.fluke.com
Keysight|KEY|United States|www.keysight.com
Steelcase|STC|United States|www.steelcase.com
Herman Miller|HMI|United States|www.hermanmiller.com
Mahindra Powerol|MPW|India|www.mahindrapowerol.com`;

function buildManufacturers(): Manufacturer[] {
  return MANUFACTURER_SEED.split('\n').map((line, i) => {
    const [name, code, country, website] = line.split('|');
    return {
      id: 10000 + i,
      name,
      code,
      country,
      website,
      support: name === 'Caterpillar' ? 'Cat dealer service desk (24 × 7)' : 'Authorised dealer service desk',
      // Mahindra Powerol: onboarded but no models yet; kept inactive in the sample.
      status: name === 'Mahindra Powerol' ? 'Inactive' : 'Active',
    };
  });
}

/** Model Component Templates. */
const COMPONENT_TEMPLATES: ComponentTemplate[] = [
  {
    code: 'CT-GEN-C250',
    name: 'Cat C250D6E Standard Components',
    typeCode: 'GEN',
    version: 3,
    updated: '2025-02-10',
    status: 'Active',
    components: [
      { name: 'Engine – Cat C9', partNo: 'C9-ATAAC', qty: 1, replaceable: false },
      { name: 'Alternator 250 kVA', partNo: 'LC5014J', qty: 1, replaceable: true },
      { name: 'Controller EMCP 4.2', partNo: 'EMCP-4.2B', qty: 1, replaceable: true },
      { name: 'Radiator', partNo: '366-6327', qty: 1, replaceable: true },
      { name: 'Starter Battery 12 V', partNo: '153-5720', qty: 2, replaceable: true },
      { name: 'Fuel Filter', partNo: '1R-0751', qty: 2, replaceable: true },
      { name: 'Air Filter', partNo: '142-1339', qty: 1, replaceable: true },
    ],
  },
  {
    code: 'CT-GEN-STD',
    name: 'Diesel Generator – Generic',
    typeCode: 'GEN',
    version: 2,
    updated: '2024-06-18',
    status: 'Active',
    components: [
      { name: 'Diesel Engine', partNo: '—', qty: 1, replaceable: false },
      { name: 'Alternator', partNo: '—', qty: 1, replaceable: true },
      { name: 'Control Panel', partNo: '—', qty: 1, replaceable: true },
      { name: 'Starter Battery', partNo: '—', qty: 2, replaceable: true },
    ],
  },
  {
    code: 'CT-TRF-OIL',
    name: 'Oil-immersed Transformer',
    typeCode: 'TRF',
    version: 1,
    updated: '2023-11-02',
    status: 'Active',
    components: [
      { name: 'Core & Windings', partNo: '—', qty: 1, replaceable: false },
      { name: 'HV Bushing', partNo: 'BSH-12KV', qty: 3, replaceable: true },
      { name: 'LV Bushing', partNo: 'BSH-1KV', qty: 4, replaceable: true },
      { name: 'Buchholz Relay', partNo: 'BR-80', qty: 1, replaceable: true },
      { name: 'Silica Gel Breather', partNo: 'SGB-2', qty: 1, replaceable: true },
    ],
  },
  {
    code: 'CT-UPS-STD',
    name: 'Online UPS',
    typeCode: 'UPS',
    version: 2,
    updated: '2024-09-05',
    status: 'Active',
    components: [
      { name: 'Rectifier Module', partNo: '—', qty: 1, replaceable: true },
      { name: 'Inverter Module', partNo: '—', qty: 1, replaceable: true },
      { name: 'Static Bypass Switch', partNo: '—', qty: 1, replaceable: true },
      { name: 'Battery String (12 V VRLA)', partNo: 'VRLA-12-100', qty: 40, replaceable: true },
      { name: 'Cooling Fan', partNo: 'FAN-120', qty: 4, replaceable: true },
    ],
  },
  {
    code: 'CT-CHL-STD',
    name: 'Water-cooled Screw Chiller',
    typeCode: 'CHL',
    version: 1,
    updated: '2023-05-21',
    status: 'Active',
    components: [
      { name: 'Screw Compressor', partNo: '—', qty: 2, replaceable: true },
      { name: 'Condenser', partNo: '—', qty: 1, replaceable: false },
      { name: 'Evaporator', partNo: '—', qty: 1, replaceable: false },
      { name: 'Electronic Expansion Valve', partNo: '—', qty: 2, replaceable: true },
      { name: 'Unit Controller', partNo: '—', qty: 1, replaceable: true },
    ],
  },
  {
    code: 'CT-LAP-STD',
    name: 'Business Laptop',
    typeCode: 'LAP',
    version: 1,
    updated: '2024-01-15',
    status: 'Active',
    components: [
      { name: 'Battery Pack', partNo: '—', qty: 1, replaceable: true },
      { name: 'SSD', partNo: '—', qty: 1, replaceable: true },
      { name: 'Charger', partNo: '—', qty: 1, replaceable: true },
    ],
  },
];

/** Models shown for Transformer in the design mock. */
const TRANSFORMER_MODELS: Omit<AssetModel, 'id' | 'spec'>[] = [
  { name: 'TX-500', code: 'TX500', manufacturer: 'ABB', assetCount: 12, status: 'Active' },
  { name: 'TX-1000', code: 'TX1000', manufacturer: 'Siemens', assetCount: 8, status: 'Active' },
  { name: 'TX-2000', code: 'TX2000', manufacturer: 'Schneider', assetCount: 6, status: 'Active' },
  { name: 'DTR-315', code: 'DTR315', manufacturer: 'Eaton', assetCount: 4, status: 'Active' },
  { name: 'DTR-630', code: 'DTR630', manufacturer: 'GE', assetCount: 3, status: 'Active' },
  { name: 'TX-3000', code: 'TX3000', manufacturer: 'Hitachi', assetCount: 2, status: 'Inactive' },
];

function buildMockTypes(): AssetType[] {
  return TYPE_SEEDS.map((s, ti) => {
    const seeds: Omit<AssetModel, 'id' | 'spec'>[] =
      s.code === 'TRF'
        ? TRANSFORMER_MODELS
        : s.code === 'GEN'
          ? GENERATOR_MODELS
          : Array.from({ length: s.modelCount }, (_, k) => {
              const series = 100 * (k + 1) + ((ti * 17) % 50);
              const status: Status = k === s.modelCount - 1 && k > 2 ? 'Inactive' : 'Active';
              return {
                name: `${s.code}-${series}`,
                code: `${s.code}${series}`,
                manufacturer: s.manufacturers[k % s.manufacturers.length],
                assetCount: (ti * 7 + k * 5) % 15,
                status,
              };
            });
    const models: AssetModel[] = seeds.map((m, k) => {
      const id = nextId++;
      return { ...m, id, spec: buildSpec(s.code, m, ti + k) };
    });
    return {
      id: nextId++,
      name: s.name,
      code: s.code,
      category: s.category,
      description: s.description,
      status: s.status ?? 'Active',
      icon: s.icon,
      models,
    };
  });
}

const EMPTY_TYPE: TypeForm = { name: '', code: '', category: '', description: '', status: 'Active' };
const EMPTY_MODEL: ModelForm = { name: '', code: '', manufacturer: '', status: 'Active', warrantyMonths: 12, usefulLifeYears: 10, endOfSupport: '' };
const EMPTY_MANUFACTURER: ManufacturerForm = { name: '', code: '', country: '', website: '', support: '', status: 'Active' };
const TODAY_ISO = new Date().toISOString().slice(0, 10);
const MAX_IMAGE_BYTES = 2 * 1024 * 1024;

@Component({
  selector: 'app-asset-types-models',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './asset-types-models.html',
  styleUrl: './asset-types-models.css',
})
export class AssetTypesModels {
  readonly icons = {
    Check, ChevronDown, ChevronLeft, ChevronRight, EllipsisVertical, ExternalLink, Eye, Factory, FileStack, GitBranch, Globe, Hexagon,
    History, ImageUp, Inbox, Info, Layers, LayoutTemplate, Link2, Lock, Plus, Power, PowerOff, Puzzle, Search, SquarePen,
    Trash2, X,
  };

  /** Legend for the data-source tags shown on fields and columns. */
  readonly dataSources: { code: DataSource; label: string; hint: string }[] = [
    { code: 'FE', label: 'Frontend Input', hint: 'Entered or configured on this screen' },
    { code: 'LM', label: 'Linked Master', hint: "Selected from another module's master" },
    { code: 'BE', label: 'Backend Processing', hint: 'Generated, calculated or aggregated' },
  ];

  readonly typeIcons = {
    generator: Zap,
    transformer: Cog,
    ups: BatteryCharging,
    switchgear: ToggleRight,
    panel: CircuitBoard,
    chiller: Snowflake,
    ahu: Fan,
    ac: AirVent,
    vrf: Wind,
    cctv: Cctv,
    laptop: Laptop,
    desktop: Monitor,
    server: Server,
    network: Network,
    printer: Printer,
    alarm: BellRing,
    access: KeyRound,
    fire: Flame,
    forklift: Forklift,
    conveyor: Package,
    crane: Container,
    pallet: Boxes,
    car: Car,
    truck: Truck,
    drill: Drill,
    meter: Ruler,
    cabinet: Archive,
    furniture: Armchair,
  };

  readonly pageSizeOptions = [10, 25, 50];

  types: AssetType[] = buildMockTypes();
  manufacturers: Manufacturer[] = buildManufacturers();
  readonly componentTemplates: ComponentTemplate[] = COMPONENT_TEMPLATES;
  selectedTypeId: number;
  /** Asset Types tab (types table + details) or Models tab (models of every type). */
  tab: PageTab = 'types';

  // Types table
  typeSearch = '';
  typeCategory = '';
  typePager = new Pager();
  checkedTypes = new Set<number>();

  // Type details (read-only until "Edit")
  editing = false;
  detailForm: TypeForm = { ...EMPTY_TYPE };
  detailSubmitted = false;

  // Models table
  modelSearch = '';
  /** Asset type filter (type id), '' for all types. */
  modelType: number | '' = '';
  modelStatus: '' | Status = '';
  modelPager = new Pager();
  checkedModels = new Set<number>();

  // Add-type modal
  typeModalOpen = false;
  typeModal: TypeForm = { ...EMPTY_TYPE };
  typeModalSubmitted = false;
  private typeCodeTouched = false;

  // Add/edit-model modal
  modelModalOpen = false;
  editingModel: AssetModel | null = null;
  modelModal: ModelForm = { ...EMPTY_MODEL };
  /** Asset type the model in the modal belongs to. */
  modelModalTypeId: number | null = null;
  modelModalSubmitted = false;

  // Manufacturer Master
  mfrSearch = '';
  mfrStatus: '' | Status = '';
  mfrPager = new Pager();
  mfrModalOpen = false;
  editingMfr: Manufacturer | null = null;
  mfrModal: ManufacturerForm = { ...EMPTY_MANUFACTURER };
  mfrModalSubmitted = false;

  // Model Component Templates
  tplSearch = '';
  expandedTpl: string | null = 'CT-GEN-C250';

  // Model Master details drawer
  detailModel: AssetModel | null = null;
  drawerTab: DrawerTab = 'overview';
  versionNote = '';

  openMenu: string | null = null;
  deleteTarget:
    | { kind: 'type'; item: AssetType }
    | { kind: 'model'; item: AssetModel }
    | { kind: 'manufacturer'; item: Manufacturer }
    | null = null;

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor(private readonly router: Router) {
    this.selectedTypeId = this.types.find((t) => t.code === 'TRF')?.id ?? this.types[0].id;
    this.loadDetailForm();
  }

  // ===== Lookups =====

  get categoryOptions(): string[] {
    return [...new Set(this.types.map((t) => t.category))].sort((a, b) => a.localeCompare(b));
  }

  get selectedType(): AssetType | null {
    return this.types.find((t) => t.id === this.selectedTypeId) ?? null;
  }

  get manufacturerOptions(): string[] {
    return [...new Set(this.types.flatMap((t) => t.models.map((m) => m.manufacturer)))].sort((a, b) => a.localeCompare(b));
  }

  typeAssetCount(t: AssetType): number {
    return t.models.reduce((sum, m) => sum + m.assetCount, 0);
  }

  /** "Category › Subcategory" for a type's category value. */
  categoryPath(category: string): string {
    const parent = PARENT_CATEGORY[category];
    return parent ? `${parent} › ${category}` : category;
  }

  /** Asset tag numbering rule inherited from the type's category, resolved for this type, e.g. GEN-#####. */
  numberingFor(t: AssetType): string {
    const top = PARENT_CATEGORY[t.category] ?? t.category;
    const rule = CATEGORY_NUMBERING[top] ?? CATEGORY_NUMBERING[t.category] ?? '{TYPE}-#####';
    return rule.replace('{TYPE}', t.code).replace('{CAT}', t.code);
  }

  /** Delete restriction for a type in use, or null when it can be deleted. */
  typeDeleteBlock(t: AssetType): string | null {
    const assets = this.typeAssetCount(t);
    return assets > 0 ? `In use by ${assets} asset${assets === 1 ? '' : 's'}. Reassign them before deleting.` : null;
  }

  // ===== Types table =====

  get filteredTypes(): AssetType[] {
    const q = this.typeSearch.trim().toLowerCase();
    return this.types.filter(
      (t) =>
        (!q || [t.name, t.code, t.category, t.description].some((v) => v.toLowerCase().includes(q))) &&
        (!this.typeCategory || t.category === this.typeCategory),
    );
  }

  get pageTypes(): AssetType[] {
    return this.typePager.slice(this.filteredTypes);
  }

  onTypeFilterChange(): void {
    this.typePager.page = 1;
  }

  selectType(t: AssetType): void {
    if (t.id === this.selectedTypeId) return;
    if (this.editing && !confirm('Discard unsaved changes to this asset type?')) return;
    this.selectedTypeId = t.id;
    this.editing = false;
    this.loadDetailForm();
  }

  // ===== Tabs =====

  setTab(tab: PageTab): void {
    if (tab === this.tab) return;
    if (this.editing && !confirm('Discard unsaved changes to this asset type?')) return;
    this.editing = false;
    this.loadDetailForm();
    this.tab = tab;
    this.openMenu = null;
  }

  /** Opens the Models tab filtered to one asset type. */
  showModelsOf(t: AssetType): void {
    this.openMenu = null;
    this.setTab('models');
    if (this.tab !== 'models') return;
    this.modelType = t.id;
    this.modelSearch = '';
    this.modelStatus = '';
    this.onModelFilterChange();
  }

  get modelCount(): number {
    return this.types.reduce((sum, t) => sum + t.models.length, 0);
  }

  get allTypesChecked(): boolean {
    return this.pageTypes.length > 0 && this.pageTypes.every((t) => this.checkedTypes.has(t.id));
  }

  get someTypesChecked(): boolean {
    return !this.allTypesChecked && this.pageTypes.some((t) => this.checkedTypes.has(t.id));
  }

  toggleAllTypes(): void {
    const on = !this.allTypesChecked;
    this.pageTypes.forEach((t) => (on ? this.checkedTypes.add(t.id) : this.checkedTypes.delete(t.id)));
  }

  toggleChecked(set: Set<number>, id: number): void {
    if (set.has(id)) set.delete(id);
    else set.add(id);
  }

  setTypeStatusForChecked(status: Status): void {
    const rows = this.types.filter((t) => this.checkedTypes.has(t.id));
    rows.forEach((t) => (t.status = status));
    this.checkedTypes.clear();
    this.showToast(`${rows.length} asset type${rows.length === 1 ? '' : 's'} marked ${status.toLowerCase()}.`);
    this.loadDetailForm();
  }

  // ===== Type details =====

  private loadDetailForm(): void {
    const t = this.selectedType;
    this.detailForm = t
      ? { name: t.name, code: t.code, category: t.category, description: t.description, status: t.status }
      : { ...EMPTY_TYPE };
    this.detailSubmitted = false;
  }

  startEdit(t?: AssetType): void {
    this.openMenu = null;
    if (t) this.selectType(t);
    if (this.selectedTypeId === t?.id || !t) this.editing = true;
  }

  cancelEdit(): void {
    this.editing = false;
    this.loadDetailForm();
  }

  saveDetails(): void {
    const t = this.selectedType;
    if (!t) return;
    this.detailSubmitted = true;
    const error = this.validateType(this.detailForm, t.id);
    if (error) {
      this.showToast(error);
      return;
    }
    Object.assign(t, this.cleanType(this.detailForm));
    this.editing = false;
    this.loadDetailForm();
    this.showToast(`${t.name} updated.`);
  }

  private cleanType(f: TypeForm): TypeForm {
    return { ...f, name: f.name.trim(), code: f.code.trim().toUpperCase(), category: f.category.trim(), description: f.description.trim() };
  }

  isTypeCodeTaken(code: string, exceptId: number | null): boolean {
    const c = code.trim().toUpperCase();
    return !!c && this.types.some((t) => t.id !== exceptId && t.code.toUpperCase() === c);
  }

  private validateType(f: TypeForm, exceptId: number | null): string | null {
    if (!f.name.trim()) return 'Type name is required.';
    if (!f.code.trim()) return 'Type code is required.';
    if (!f.category.trim()) return 'Category is required.';
    if (this.isTypeCodeTaken(f.code, exceptId)) return `Code "${f.code.trim().toUpperCase()}" is already used by another type.`;
    return null;
  }

  onImageSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    const target = this.selectedType;
    if (!file || !target) return;
    if (!['image/jpeg', 'image/png'].includes(file.type)) {
      this.showToast('Please choose a JPG or PNG image.');
      return;
    }
    if (file.size > MAX_IMAGE_BYTES) {
      this.showToast('Image must be 2 MB or smaller.');
      return;
    }
    const reader = new FileReader();
    reader.onload = () => {
      target.image = reader.result as string;
      this.showToast('Type image updated.');
    };
    reader.readAsDataURL(file);
  }

  removeImage(): void {
    if (this.selectedType) this.selectedType.image = undefined;
  }

  toggleTypeStatus(t: AssetType): void {
    this.openMenu = null;
    t.status = t.status === 'Active' ? 'Inactive' : 'Active';
    if (t.id === this.selectedTypeId) this.loadDetailForm();
    this.showToast(`${t.name} is now ${t.status.toLowerCase()}.`);
  }

  // ===== Add type modal =====

  openTypeModal(): void {
    this.typeModal = { ...EMPTY_TYPE, category: this.typeCategory };
    this.typeModalSubmitted = false;
    this.typeCodeTouched = false;
    this.typeModalOpen = true;
  }

  /** Suggests a code from the name until the user types their own. */
  onTypeNameChange(): void {
    if (this.typeCodeTouched) return;
    const words = this.typeModal.name.trim().split(/\s+/).filter(Boolean);
    this.typeModal.code = (words.length > 1 ? words.map((w) => w[0]).join('') : (words[0] ?? '').slice(0, 3))
      .toUpperCase()
      .replace(/[^A-Z0-9]/g, '');
  }

  markTypeCodeTouched(): void {
    this.typeCodeTouched = true;
  }

  saveTypeModal(): void {
    this.typeModalSubmitted = true;
    if (this.validateType(this.typeModal, null)) return;
    const created: AssetType = { id: nextId++, ...this.cleanType(this.typeModal), icon: 'pallet', models: [] };
    this.types.push(created);
    this.typeModalOpen = false;
    this.typeSearch = '';
    this.typeCategory = '';
    this.typePager.page = this.typePager.totalPages(this.types.length);
    this.selectType(created);
    this.showToast(`${created.name} added.`);
  }

  // ===== Models table =====

  /** Every model with its asset type, in type order. */
  private get modelRows(): ModelRow[] {
    return this.types.flatMap((t) => t.models.map((m) => ({ m, t })));
  }

  get filteredModels(): ModelRow[] {
    const q = this.modelSearch.trim().toLowerCase();
    return this.modelRows.filter(
      ({ m, t }) =>
        (this.modelType === '' || t.id === this.modelType) &&
        (!q || [m.name, m.code, m.manufacturer, t.name].some((v) => v.toLowerCase().includes(q))) &&
        (!this.modelStatus || m.status === this.modelStatus),
    );
  }

  get pageModels(): ModelRow[] {
    return this.modelPager.slice(this.filteredModels);
  }

  /** The type the Models tab is filtered to, if any. */
  get modelFilterType(): AssetType | null {
    return this.modelType === '' ? null : (this.types.find((t) => t.id === this.modelType) ?? null);
  }

  onModelFilterChange(): void {
    this.modelPager.page = 1;
  }

  /** Asset type a model belongs to. */
  typeOf(m: AssetModel): AssetType | null {
    return this.types.find((t) => t.models.includes(m)) ?? null;
  }

  get allModelsChecked(): boolean {
    return this.pageModels.length > 0 && this.pageModels.every((r) => this.checkedModels.has(r.m.id));
  }

  get someModelsChecked(): boolean {
    return !this.allModelsChecked && this.pageModels.some((r) => this.checkedModels.has(r.m.id));
  }

  toggleAllModels(): void {
    const on = !this.allModelsChecked;
    this.pageModels.forEach((r) => (on ? this.checkedModels.add(r.m.id) : this.checkedModels.delete(r.m.id)));
  }

  setModelStatusForChecked(status: Status): void {
    const rows = this.modelRows.filter((r) => this.checkedModels.has(r.m.id));
    rows.forEach((r) => (r.m.status = status));
    this.checkedModels.clear();
    this.showToast(`${rows.length} model${rows.length === 1 ? '' : 's'} marked ${status.toLowerCase()}.`);
  }

  toggleModelStatus(m: AssetModel): void {
    this.openMenu = null;
    m.status = m.status === 'Active' ? 'Inactive' : 'Active';
    this.showToast(`${m.name} is now ${m.status.toLowerCase()}.`);
  }

  viewModelAssets(m: AssetModel): void {
    this.openMenu = null;
    this.router.navigate(['/assets/list'], { queryParams: { type: this.typeOf(m)?.code, model: m.code } });
  }

  // ===== Add / edit model modal =====

  get modalType(): AssetType | null {
    return this.types.find((t) => t.id === this.modelModalTypeId) ?? null;
  }

  openModelModal(m?: AssetModel): void {
    this.openMenu = null;
    this.editingModel = m ?? null;
    this.modelModal = m
      ? {
          name: m.name,
          code: m.code,
          manufacturer: m.manufacturer,
          status: m.status,
          warrantyMonths: m.spec.warrantyMonths,
          usefulLifeYears: m.spec.usefulLifeYears,
          endOfSupport: m.spec.endOfSupport,
        }
      : { ...EMPTY_MODEL };
    // a new model goes to the type the table is filtered to, else the selected type
    this.modelModalTypeId = m ? (this.typeOf(m)?.id ?? null) : this.modelType === '' ? this.selectedTypeId : this.modelType;
    this.modelModalSubmitted = false;
    this.modelModalOpen = true;
  }

  /** Manufacturer picker (Manufacturer Master, active only) plus the model's current one if it was deactivated. */
  get modalManufacturerOptions(): string[] {
    const names = this.activeManufacturers.map((x) => x.name);
    const current = this.modelModal.manufacturer;
    return current && !names.includes(current) ? [current, ...names] : names;
  }

  /** Model codes are unique within their asset type. */
  isModelCodeTaken(code: string): boolean {
    const c = code.trim().toUpperCase();
    return !!c && (this.modalType?.models ?? []).some((m) => m !== this.editingModel && m.code.toUpperCase() === c);
  }

  saveModelModal(): void {
    this.modelModalSubmitted = true;
    const f = this.modelModal;
    const t = this.modalType;
    if (!t || !f.name.trim() || !f.code.trim() || !f.manufacturer.trim() || this.isModelCodeTaken(f.code)) return;

    const values = { name: f.name.trim(), code: f.code.trim().toUpperCase(), manufacturer: f.manufacturer.trim(), status: f.status };
    const m = this.editingModel;
    if (m) {
      const specChanged =
        m.spec.warrantyMonths !== f.warrantyMonths || m.spec.usefulLifeYears !== f.usefulLifeYears || m.spec.endOfSupport !== f.endOfSupport;
      Object.assign(m, values);
      if (specChanged) {
        // Template change: publish a new version; approved assets keep the version they were registered on.
        const changes: string[] = [];
        if (m.spec.warrantyMonths !== f.warrantyMonths) changes.push(`standard warranty ${f.warrantyMonths} months`);
        if (m.spec.usefulLifeYears !== f.usefulLifeYears) changes.push(`useful life ${f.usefulLifeYears} years`);
        if (m.spec.endOfSupport !== f.endOfSupport) changes.push(`end of support ${f.endOfSupport || 'cleared'}`);
        Object.assign(m.spec, { warrantyMonths: f.warrantyMonths, usefulLifeYears: f.usefulLifeYears, endOfSupport: f.endOfSupport });
        this.bumpVersion(m, 'Updated ' + changes.join(', '));
      }
      // moved to another asset type
      const from = this.typeOf(m);
      if (from && from !== t) {
        from.models.splice(from.models.indexOf(m), 1);
        t.models.push(m);
      }
      if (!specChanged) this.showToast(`${values.name} updated.`);
    } else {
      const spec = buildSpec(t.code, { ...values, assetCount: 0 }, 0);
      Object.assign(spec, {
        warrantyMonths: f.warrantyMonths,
        usefulLifeYears: f.usefulLifeYears,
        endOfSupport: f.endOfSupport,
        version: 1,
        versions: [{ v: 1, date: TODAY_ISO, by: 'You', change: 'Initial model template', assets: 0 }],
      });
      t.models.push({ id: nextId++, assetCount: 0, ...values, spec });
      // show the new model: filter to its type and go to the last page
      this.modelType = t.id;
      this.modelSearch = '';
      this.modelStatus = '';
      this.modelPager.page = this.modelPager.totalPages(t.models.length);
      this.showToast(`${values.name} added to ${t.name}.`);
    }
    this.modelModalOpen = false;
  }

  // ===== Delete =====

  askDeleteType(t: AssetType): void {
    this.openMenu = null;
    const assets = this.typeAssetCount(t);
    if (assets > 0) {
      this.showToast(`${t.name} has ${assets} asset${assets === 1 ? '' : 's'} registered. Reassign them before deleting.`);
      return;
    }
    this.deleteTarget = { kind: 'type', item: t };
  }

  modelDeleteBlock(m: AssetModel): string | null {
    return m.assetCount > 0 ? `In use by ${m.assetCount} asset${m.assetCount === 1 ? '' : 's'}. Deactivate it instead.` : null;
  }

  askDeleteModel(m: AssetModel): void {
    this.openMenu = null;
    if (m.assetCount > 0) {
      this.showToast(`${m.name} has ${m.assetCount} asset${m.assetCount === 1 ? '' : 's'} registered. Reassign them before deleting.`);
      return;
    }
    this.deleteTarget = { kind: 'model', item: m };
  }

  confirmDelete(): void {
    const target = this.deleteTarget;
    if (!target) return;
    if (target.kind === 'type') {
      this.types = this.types.filter((t) => t !== target.item);
      this.checkedTypes.delete(target.item.id);
      if (this.modelType === target.item.id) this.modelType = '';
      if (target.item.id === this.selectedTypeId) {
        this.selectedTypeId = this.filteredTypes[0]?.id ?? this.types[0]?.id ?? -1;
        this.editing = false;
        this.loadDetailForm();
      }
    } else if (target.kind === 'model') {
      const models = this.typeOf(target.item)?.models ?? [];
      models.splice(models.indexOf(target.item), 1);
      this.checkedModels.delete(target.item.id);
      if (this.detailModel === target.item) this.detailModel = null;
    } else {
      this.manufacturers = this.manufacturers.filter((x) => x !== target.item);
    }
    this.showToast(`${target.item.name} deleted.`);
    this.deleteTarget = null;
  }

  // ===== Manufacturer Master =====

  /** Active manufacturers for the model picker (linked master). */
  get activeManufacturers(): Manufacturer[] {
    return this.manufacturers.filter((x) => x.status === 'Active').sort((a, b) => a.name.localeCompare(b.name));
  }

  private modelsOfManufacturer(name: string): ModelRow[] {
    return this.modelRows.filter((r) => r.m.manufacturer === name);
  }

  mfrModelCount(x: Manufacturer): number {
    return this.modelsOfManufacturer(x.name).length;
  }

  mfrTypeNames(x: Manufacturer): string {
    return [...new Set(this.modelsOfManufacturer(x.name).map((r) => r.t.name))].join(', ');
  }

  get filteredMfrs(): Manufacturer[] {
    const q = this.mfrSearch.trim().toLowerCase();
    return this.manufacturers.filter(
      (x) =>
        (!q || [x.name, x.code, x.country, x.website].some((v) => v.toLowerCase().includes(q))) &&
        (!this.mfrStatus || x.status === this.mfrStatus),
    );
  }

  get pageMfrs(): Manufacturer[] {
    return this.mfrPager.slice(this.filteredMfrs);
  }

  onMfrFilterChange(): void {
    this.mfrPager.page = 1;
  }

  /** Opens the Models tab searched to one manufacturer. */
  showModelsOfMfr(x: Manufacturer): void {
    this.openMenu = null;
    this.setTab('models');
    if (this.tab !== 'models') return;
    this.modelType = '';
    this.modelStatus = '';
    this.modelSearch = x.name;
    this.onModelFilterChange();
  }

  openMfrModal(x?: Manufacturer): void {
    this.openMenu = null;
    this.editingMfr = x ?? null;
    this.mfrModal = x
      ? { name: x.name, code: x.code, country: x.country, website: x.website, support: x.support, status: x.status }
      : { ...EMPTY_MANUFACTURER };
    this.mfrModalSubmitted = false;
    this.mfrModalOpen = true;
  }

  isMfrTaken(field: 'name' | 'code', value: string): boolean {
    const v = value.trim().toLowerCase();
    return !!v && this.manufacturers.some((x) => x !== this.editingMfr && x[field].toLowerCase() === v);
  }

  saveMfrModal(): void {
    this.mfrModalSubmitted = true;
    const f = this.mfrModal;
    if (!f.name.trim() || !f.code.trim() || this.isMfrTaken('name', f.name) || this.isMfrTaken('code', f.code)) return;
    const values = {
      name: f.name.trim(),
      code: f.code.trim().toUpperCase(),
      country: f.country.trim(),
      website: f.website.trim(),
      support: f.support.trim(),
      status: f.status,
    };
    const x = this.editingMfr;
    if (x) {
      // keep the models linked to this manufacturer in step with a rename
      if (x.name !== values.name) this.modelsOfManufacturer(x.name).forEach((r) => (r.m.manufacturer = values.name));
      Object.assign(x, values);
      this.showToast(`${values.name} updated.`);
    } else {
      this.manufacturers.push({ id: nextId++, ...values });
      this.mfrSearch = '';
      this.mfrStatus = '';
      this.mfrPager.page = this.mfrPager.totalPages(this.manufacturers.length);
      this.showToast(`${values.name} added to the Manufacturer Master.`);
    }
    this.mfrModalOpen = false;
  }

  toggleMfrStatus(x: Manufacturer): void {
    this.openMenu = null;
    x.status = x.status === 'Active' ? 'Inactive' : 'Active';
    this.showToast(`${x.name} is now ${x.status.toLowerCase()}.`);
  }

  mfrDeleteBlock(x: Manufacturer): string | null {
    const n = this.mfrModelCount(x);
    return n > 0 ? `Linked to ${n} model${n === 1 ? '' : 's'}. Deactivate it instead.` : null;
  }

  askDeleteMfr(x: Manufacturer): void {
    this.openMenu = null;
    const reason = this.mfrDeleteBlock(x);
    if (reason) {
      this.showToast(`${x.name} cannot be deleted. ${reason}`);
      return;
    }
    this.deleteTarget = { kind: 'manufacturer', item: x };
  }

  // ===== Model Component Templates =====

  get filteredTemplates(): ComponentTemplate[] {
    const q = this.tplSearch.trim().toLowerCase();
    return this.componentTemplates.filter((c) => !q || [c.code, c.name, this.typeNameOf(c.typeCode)].some((v) => v.toLowerCase().includes(q)));
  }

  template(code: string): ComponentTemplate | null {
    return this.componentTemplates.find((c) => c.code === code) ?? null;
  }

  typeNameOf(code: string): string {
    return this.types.find((t) => t.code === code)?.name ?? code;
  }

  /** Models that use a component template. */
  templateModels(c: ComponentTemplate): string {
    return this.modelRows
      .filter((r) => r.m.spec.componentTemplate === c.code)
      .map((r) => r.m.name)
      .join(', ');
  }

  componentCount(c: ComponentTemplate): number {
    return c.components.reduce((sum, x) => sum + x.qty, 0);
  }

  toggleTemplate(c: ComponentTemplate): void {
    this.expandedTpl = this.expandedTpl === c.code ? null : c.code;
  }

  // ===== Model Master details =====

  openModelDetail(m: AssetModel, tab: DrawerTab = 'overview'): void {
    this.openMenu = null;
    this.detailModel = m;
    this.drawerTab = tab;
    this.versionNote = '';
  }

  closeModelDetail(): void {
    this.detailModel = null;
  }

  isEndOfSupport(m: AssetModel): boolean {
    return !!m.spec.endOfSupport && m.spec.endOfSupport < TODAY_ISO;
  }

  /** Fields that registration auto-fills when this model is selected (model inheritance). */
  inheritance(m: AssetModel): { field: string; value: string; source: DataSource; owner: string }[] {
    const t = this.typeOf(m);
    const tpl = this.template(m.spec.componentTemplate);
    return [
      { field: 'Asset Type', value: t?.name ?? '—', source: 'LM', owner: 'Asset Types' },
      { field: 'Category › Subcategory', value: t ? this.categoryPath(t.category) : '—', source: 'LM', owner: 'Asset Categories' },
      { field: 'Manufacturer', value: m.manufacturer, source: 'LM', owner: 'Manufacturer Master' },
      { field: 'Model / Model Number', value: `${m.name} (${m.code})`, source: 'LM', owner: 'Model Master' },
      { field: 'Asset Tag Numbering', value: t ? this.numberingFor(t) : '—', source: 'BE', owner: 'Category rule' },
      { field: 'Technical Specifications', value: m.spec.specs.map((s) => `${s.label}: ${s.value}`).join(' · '), source: 'LM', owner: 'Model Master' },
      { field: 'Installed Components', value: tpl ? `${tpl.name} v${tpl.version} (${this.componentCount(tpl)} items)` : 'No template', source: 'LM', owner: 'Component Template' },
      { field: 'Maintenance Plan', value: m.spec.maintenanceTemplate, source: 'LM', owner: 'from Maintenance' },
      { field: 'Inspection Checklist', value: m.spec.inspectionTemplate, source: 'LM', owner: 'from Inspection' },
      { field: 'Warranty Expiry', value: `Install date + ${m.spec.warrantyMonths} months`, source: 'BE', owner: 'Warranty & Contracts' },
      { field: 'Expected End of Life', value: `Install date + ${m.spec.usefulLifeYears} years`, source: 'BE', owner: 'Asset Lifecycle' },
      { field: 'Meters & Sensors', value: [...m.spec.meters, ...m.spec.sensors].join(', ') || 'None', source: 'LM', owner: 'Tracking & IoT' },
      { field: 'Model Template Version', value: `v${m.spec.version}`, source: 'BE', owner: 'Model Master' },
    ];
  }

  private bumpVersion(m: AssetModel, change: string): void {
    const v = m.spec.version + 1;
    m.spec.versions.push({ v, date: TODAY_ISO, by: 'You', change, assets: 0 });
    m.spec.version = v;
    this.showToast(`${m.name} template v${v} published. Existing approved assets keep v${v - 1}; new assets use v${v}.`);
  }

  publishVersion(m: AssetModel): void {
    const note = this.versionNote.trim();
    if (!note) return;
    this.bumpVersion(m, note);
    this.versionNote = '';
  }

  /** Newest version first. */
  versionsDesc(m: AssetModel): ModelVersion[] {
    return [...m.spec.versions].sort((a, b) => b.v - a.v);
  }

  // ===== Menus =====

  toggleMenu(key: string, event: MouseEvent): void {
    event.stopPropagation();
    this.openMenu = this.openMenu === key ? null : key;
  }

  @HostListener('document:click')
  closeMenu(): void {
    this.openMenu = null;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.openMenu = null;
    this.typeModalOpen = false;
    this.modelModalOpen = false;
    this.mfrModalOpen = false;
    if (!this.deleteTarget) this.detailModel = null;
    this.deleteTarget = null;
  }

  trackById(_: number, row: { id: number }): number {
    return row.id;
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 2800);
  }
}
