import { SAMPLE_ASSETS, sampleDay } from 'shared-ui';
import { AssetModelIcon } from '../../../asset/asset-model/asset-model.icons';
import { AssetModelRecord, AssetTypeInfo, Criticality, MaintenanceStrategy, ModelSpec, PmFrequency, TrackingMethod } from '../../../asset/asset-model/asset-model.model';

/*
 * DEMO MODE: hard-coded asset models until the API is wired up. The first ten rows match the
 * approved design, and the totals match it too (520 models, 52 inactive, 86 manufacturers,
 * 42 asset types). The rest are generated from the asset types below.
 */

// [asset type, category, icon, tag prefix, lifecycle years, warranty months, manufacturers, series name]
type TypeSeed = [string, string, AssetModelIcon, string, number, number, string[], string];
const LEGACY_TYPE_SEEDS: TypeSeed[] = [
  ['Laptop', 'IT Equipment', 'laptop', 'LAP', 4, 36, ['Dell', 'Lenovo', 'HP', 'Apple', 'Acer', 'Asus', 'Microsoft', 'Quanta Devices'], 'Notebook'],
  ['Desktop', 'IT Equipment', 'monitor', 'DSK', 5, 36, ['Dell', 'HP', 'Lenovo', 'Acer'], 'Tower'],
  ['Mobile Device', 'IT Equipment', 'smartphone', 'MOB', 3, 12, ['Apple', 'Samsung', 'Huawei'], 'Phone'],
  ['Tablet', 'IT Equipment', 'tablet', 'TAB', 3, 12, ['Apple', 'Samsung', 'Microsoft', 'Lenovo'], 'Tab'],
  ['Printer', 'IT Equipment', 'printer', 'PRN', 5, 12, ['HP', 'Epson', 'Canon', 'Brother', 'Xerox'], 'LaserPro'],
  ['Monitor', 'IT Equipment', 'monitor', 'MON', 6, 36, ['Dell', 'LG', 'Samsung', 'BenQ'], 'Display'],
  ['Server', 'IT Equipment', 'server', 'SRV', 6, 36, ['Dell', 'HP', 'Lenovo', 'Cisco'], 'Rack Server'],
  ['Projector', 'IT Equipment', 'projector', 'PRJ', 5, 24, ['Epson', 'BenQ', 'Sony'], 'Beam'],
  ['Scanner', 'IT Equipment', 'scanner', 'SCN', 5, 12, ['Canon', 'Epson', 'Brother'], 'DocScan'],
  ['CCTV Camera', 'Security', 'cctv', 'CAM', 5, 24, ['Hikvision', 'Axis', 'Bosch', 'Sony', 'Sentinel Systems'], 'Dome Cam'],
  ['Storage Array', 'IT Equipment', 'storage', 'STG', 6, 36, ['NetApp', 'Synology', 'Dell'], 'NAS'],
  ['Network Switch', 'Network Equipment', 'network', 'SWT', 7, 60, ['Cisco', 'Juniper', 'Aruba', 'Extreme Networks', 'Huawei', 'Netgear'], 'Switch'],
  ['Access Point', 'Network Equipment', 'wifi', 'APT', 5, 36, ['Extreme Networks', 'Aruba', 'Cisco', 'Ubiquiti', 'Ruckus'], 'AP'],
  ['Router', 'Network Equipment', 'router', 'RTR', 7, 36, ['Cisco', 'Juniper', 'MikroTik', 'Huawei'], 'Edge Router'],
  ['Firewall', 'Network Equipment', 'firewall', 'FWL', 5, 36, ['Fortinet', 'Palo Alto Networks', 'Cisco'], 'NGFW'],
  ['Wireless Controller', 'Network Equipment', 'server', 'WLC', 7, 36, ['Aruba', 'Ruckus', 'Cisco'], 'WLC'],
  ['Generator', 'Machinery', 'generator', 'GEN', 15, 24, ['Caterpillar', 'Cummins', 'Perkins', 'Kohler', 'Meridian Power'], 'GenSet'],
  ['CNC Machine', 'Machinery', 'machine', 'CNC', 15, 24, ['Haas', 'DMG Mori', 'Mazak'], 'VMC'],
  ['Compressor', 'Machinery', 'gauge', 'CMP', 12, 24, ['Atlas Copco', 'Ingersoll Rand'], 'Screw Compressor'],
  ['Conveyor', 'Machinery', 'conveyor', 'CNV', 12, 12, ['Siemens', 'ABB'], 'Belt Conveyor'],
  ['Pump', 'Machinery', 'gauge', 'PMP', 10, 24, ['Grundfos', 'KSB'], 'Centrifugal Pump'],
  ['Lathe', 'Machinery', 'machine', 'LTH', 15, 24, ['Mazak', 'DMG Mori', 'Haas'], 'Turning Center'],
  ['Injection Moulding Machine', 'Machinery', 'factory', 'IMM', 15, 24, ['Engel'], 'Injection Press'],
  ['Forklift', 'Vehicles', 'forklift', 'FLT', 10, 24, ['Toyota', 'Komatsu', 'Hyster', 'Linde', 'Jungheinrich', 'Crown', 'Ironclad Handling'], 'Forklift'],
  ['Reach Truck', 'Vehicles', 'forklift', 'RCH', 10, 24, ['Crown', 'Jungheinrich', 'Linde'], 'Reach Truck'],
  ['Pickup Truck', 'Vehicles', 'truck', 'PKP', 8, 36, ['Toyota', 'Nissan', 'Ford', 'Isuzu'], 'Pickup'],
  ['Van', 'Vehicles', 'car', 'VAN', 8, 36, ['Ford', 'Mercedes-Benz', 'Toyota', 'Nissan'], 'Cargo Van'],
  ['Bus', 'Vehicles', 'bus', 'BUS', 12, 36, ['Volvo', 'Mercedes-Benz', 'Isuzu'], 'Staff Bus'],
  ['Air Conditioner', 'HVAC', 'ac', 'ACU', 12, 24, ['Daikin', 'Carrier', 'Mitsubishi Electric', 'Gree', 'LG', 'Midea', 'Hitachi', 'Vertex Climate'], 'Split AC'],
  ['Chiller', 'HVAC', 'chiller', 'CHL', 20, 24, ['Carrier', 'Trane', 'York', 'Daikin', 'Johnson Controls', 'Vertex Climate'], 'Chiller'],
  ['Cooling Tower', 'HVAC', 'fan', 'CTW', 20, 24, ['Johnson Controls', 'Trane', 'Lennox'], 'Cooling Tower'],
  ['Fan Coil Unit', 'HVAC', 'fan', 'FCU', 15, 24, ['Carrier', 'Daikin', 'Trane', 'Lennox'], 'FCU'],
  ['UPS', 'Electrical', 'battery', 'UPS', 10, 24, ['APC', 'Eaton', 'Vertiv', 'Schneider Electric', 'Altair Controls'], 'UPS'],
  ['Transformer', 'Electrical', 'generator', 'TRF', 25, 24, ['ABB', 'Siemens', 'Schneider Electric', 'Meridian Power'], 'Transformer'],
  ['Distribution Panel', 'Electrical', 'panel', 'DBP', 20, 12, ['Schneider Electric', 'ABB', 'Legrand', 'Eaton'], 'MDB Panel'],
  ['Elevator', 'Facilities', 'elevator', 'ELV', 25, 24, ['Otis', 'Schindler', 'KONE', 'Thyssenkrupp'], 'Passenger Lift'],
  ['Water Heater', 'Facilities', 'flame', 'WHT', 10, 24, ['Ariston', 'Rheem'], 'Water Heater'],
  ['Fire Extinguisher', 'Safety & Security', 'flame', 'FEX', 10, 12, ['Kidde', 'Tyco'], 'CO2 Extinguisher'],
  ['Fire Alarm Panel', 'Safety & Security', 'siren', 'FAP', 12, 24, ['Honeywell', 'Tyco', 'Bosch', 'Siemens', 'Flameguard'], 'FACP'],
  ['Power Drill', 'Tools', 'drill', 'DRL', 5, 12, ['Makita', 'DeWalt', 'Bosch', 'Hilti'], 'Hammer Drill'],
  ['Calibration Kit', 'Tools', 'gauge', 'CAL', 8, 12, ['Fluke'], 'Calibrator'],
  ['Office Chair', 'Furniture', 'chair', 'CHR', 7, 60, ['Herman Miller', 'Steelcase'], 'Task Chair'],
  ['Air Handling Unit', 'HVAC', 'ac', 'AHU', 15, 24, ['Vertex Climate', 'Trane'], 'AHU'],
  ['Solar Panel', 'Electrical', 'solar', 'SOL', 25, 120, ['Helios Solar'], 'Solar Array'],
  ['Pallet Jack', 'Vehicles', 'forklift', 'PLJ', 7, 12, ['Ironclad Handling', 'Jungheinrich'], 'Pallet Jack'],
  ['Trolley', 'Vehicles', 'forklift', 'TRL', 8, 12, ['Ironclad Handling'], 'Platform Trolley'],
  ['Fire Pump', 'Safety & Security', 'droplets', 'FPM', 20, 24, ['Flameguard', 'Grundfos'], 'Fire Pump']
];

const TYPE_ALIAS: Record<string, string> = { AHU: 'Air Handling Unit' };

/** The asset types of the shared sample dataset (category / manufacturers from the dataset itself). */
const TYPE_SEEDS: TypeSeed[] = [...new Set(SAMPLE_ASSETS.map((a) => a.type))].map((name): TypeSeed => {
  const legacy = LEGACY_TYPE_SEEDS.find((t) => t[0] === (TYPE_ALIAS[name] ?? name))!;
  const mine = SAMPLE_ASSETS.filter((a) => a.type === name);
  return [name, mine[0].category, legacy[2], legacy[3], legacy[4], legacy[5], [...new Set(mine.map((a) => a.manufacturer))], legacy[7]];
});

export const ASSET_TYPES: AssetTypeInfo[] = TYPE_SEEDS.map(([name, category, icon, tagPrefix, lifecycleYears, warrantyMonths]) => ({
  name,
  category,
  icon,
  tagPrefix,
  lifecycleYears,
  warrantyMonths
}));

export const CATEGORIES = [...new Set(TYPE_SEEDS.map((t) => t[1]))];

export const MANUFACTURERS = [...new Set(TYPE_SEEDS.flatMap((t) => t[6]))].sort((a, b) => a.localeCompare(b));

// Default cost center for new models of each category
export const CATEGORY_COST_CENTERS: Record<string, string> = {
  'Power Generation': 'MFG-001',
  'Renewable Energy': 'ELE-001',
  'Material Handling': 'FLT-001',
  'IT Equipment': 'IT-001',
  'Network Equipment': 'NET-001',
  Machinery: 'MFG-001',
  Vehicles: 'FLT-001',
  HVAC: 'FM-001',
  Electrical: 'ELE-001',
  Facilities: 'FM-002',
  'Safety & Security': 'HSE-001',
  Security: 'SEC-001',
  Tools: 'TLS-001',
  Furniture: 'ADM-001'
};
export const MODEL_COST_CENTERS = Object.values(CATEGORY_COST_CENTERS);

export const PM_FREQUENCIES: PmFrequency[] = ['Monthly', 'Quarterly', 'Half-yearly', 'Yearly', 'None'];
export const CRITICALITIES: Criticality[] = ['Low', 'Medium', 'High', 'Critical'];
export const TRACKING_METHODS: TrackingMethod[] = ['RFID', 'BLE', 'QR Code', 'Barcode', 'GPS'];

// Price range in INR for each category, used for the generated rows
const PRICE_RANGE: Record<string, [number, number]> = {
  'Power Generation': [1_800_000, 3_000_000],
  'Renewable Energy': [30_000, 60_000],
  'Material Handling': [60_000, 1_800_000],
  'IT Equipment': [800, 12000],
  'Network Equipment': [1500, 45000],
  Machinery: [40000, 650000],
  Vehicles: [60000, 320000],
  HVAC: [4000, 480000],
  Electrical: [6000, 220000],
  Facilities: [3000, 380000],
  'Safety & Security': [250, 28000],
  Security: [400, 9000],
  Tools: [600, 15000],
  Furniture: [900, 6500]
};

const CODE_OVERRIDES: Record<string, string> = {
  Dell: 'DELL',
  Lenovo: 'LEN',
  Apple: 'APL',
  Samsung: 'SAM',
  Cisco: 'CIS',
  'Extreme Networks': 'EXT',
  Caterpillar: 'CAT',
  Toyota: 'TYT',
  Daikin: 'DAI'
};

export function manufacturerCode(name: string): string {
  return CODE_OVERRIDES[name] ?? name.replace(/[^A-Za-z]/g, '').slice(0, 3).toUpperCase();
}

export function typeInfo(name: string): AssetTypeInfo | undefined {
  return ASSET_TYPES.find((t) => t.name === name);
}

export function defaultTaggingFormat(type: AssetTypeInfo | undefined): string {
  return `${type?.tagPrefix ?? 'AST'}-(YY)-(0000)`;
}

/** LAP-(YY)-(0000) or LAP-{YY}-{0000} becomes LAP-26-0001 for the current year. */
export function sampleTag(format: string): string {
  const yy = String(new Date().getFullYear()).slice(-2);
  return format.replace(/[({]YY[)}]/g, yy).replace(/[({](0+)[)}]/, (_, zeros: string) => '1'.padStart(zeros.length, '0'));
}

/** A tagging format needs a running number such as (0000) or {0000}. */
export function hasRunningNumber(format: string): boolean {
  return /[({]0+[)}]/.test(format);
}

function pick<T>(list: T[], s: number, salt = 0): T {
  return list[(s + salt * 7) % list.length];
}

function spec(rows: [string, string][]): ModelSpec[] {
  return rows.map(([label, value]) => ({ label, value }));
}

/** Typical specification rows for an asset type; values vary with `s`. */
export function specsFor(type: Pick<AssetTypeInfo, 'name'>, s: number): ModelSpec[] {
  switch (type.name) {
    case 'Laptop':
    case 'Desktop': {
      const laptop = type.name === 'Laptop';
      return spec([
        ['Processor', pick(['Intel Core i5 (13th Gen)', 'Intel Core i7 (13th Gen)', 'AMD Ryzen 7 7840U', 'Intel Core Ultra 7'], s)],
        ['RAM', pick(['8 GB', '16 GB', '32 GB'], s, 1)],
        ['Storage', pick(['256 GB SSD', '512 GB SSD', '1 TB SSD'], s, 2)],
        ['Display', laptop ? pick(['14" FHD (1920 x 1080)', '15.6" FHD (1920 x 1080)', '13.3" QHD (2560 x 1600)'], s, 3) : 'External monitor'],
        ['Operating System', pick(['Windows 11 Pro', 'Windows 11 Pro', 'Ubuntu 22.04 LTS'], s, 4)],
        ['Weight', laptop ? `${(1.1 + (s % 9) / 10).toFixed(1)} kg` : `${5 + (s % 4)} kg`],
        ['Dimensions (mm)', laptop ? `${300 + (s % 60)} x ${200 + (s % 40)} x ${15 + (s % 6)}` : `${290 + (s % 30)} x ${95 + (s % 20)} x 293`],
        ['Color', pick(['Silver', 'Black', 'Grey'], s, 5)]
      ]);
    }
    case 'Mobile Device':
    case 'Tablet':
      return spec([
        ['Chipset', pick(['Apple A16 Bionic', 'Snapdragon 8 Gen 3', 'Kirin 9000S', 'Apple M2'], s)],
        ['RAM', pick(['6 GB', '8 GB', '12 GB'], s, 1)],
        ['Storage', pick(['128 GB', '256 GB', '512 GB'], s, 2)],
        ['Display', type.name === 'Tablet' ? pick(['11" LCD', '12.4" AMOLED', '13" OLED'], s, 3) : pick(['6.1" OLED', '6.2" AMOLED', '6.7" OLED'], s, 3)],
        ['Operating System', pick(['iOS 17', 'Android 14', 'HarmonyOS 4'], s, 4)],
        ['Weight', type.name === 'Tablet' ? `${450 + (s % 250)} g` : `${165 + (s % 60)} g`],
        ['Color', pick(['Black', 'Blue', 'Titanium', 'Silver'], s, 5)]
      ]);
    case 'Printer':
    case 'Scanner':
      return spec([
        ['Technology', type.name === 'Printer' ? pick(['Mono Laser', 'Colour Laser', 'Inkjet'], s) : 'Sheet-fed CIS'],
        ['Speed', type.name === 'Printer' ? `${30 + (s % 30)} ppm` : `${40 + (s % 40)} ppm`],
        ['Max Resolution', pick(['600 x 600 dpi', '1200 x 1200 dpi', '4800 x 1200 dpi'], s, 1)],
        ['Connectivity', pick(['USB, Ethernet, Wi-Fi', 'USB, Ethernet', 'Wi-Fi Direct'], s, 2)],
        ['Duty Cycle', `${(20 + (s % 80)) * 1000} pages / month`],
        ['Weight', `${8 + (s % 15)} kg`]
      ]);
    case 'Network Switch':
    case 'Router':
    case 'Firewall':
    case 'Wireless Controller':
    case 'Access Point':
      return spec([
        ['Ports', type.name === 'Access Point' ? '1 x 2.5GbE' : pick(['24 x 1GbE', '48 x 1GbE PoE+', '8 x 10GbE SFP+'], s)],
        ['Uplinks', type.name === 'Access Point' ? '-' : pick(['4 x 10G SFP+', '2 x 25G SFP28', '4 x 1G SFP'], s, 1)],
        ['Throughput', `${pick([10, 40, 176, 208], s, 2)} Gbps`],
        ['Wireless', type.name === 'Access Point' ? pick(['Wi-Fi 6 (802.11ax)', 'Wi-Fi 6E', 'Wi-Fi 7'], s, 3) : '-'],
        ['Power Supply', pick(['Single 350W', 'Dual 715W (redundant)', 'PoE powered'], s, 4)],
        ['Rack Units', type.name === 'Access Point' ? 'Ceiling mount' : `${1 + (s % 2)}U`]
      ]);
    case 'Generator':
    case 'Transformer':
    case 'UPS':
      return spec([
        ['Rating', type.name === 'UPS' ? `${pick([10, 20, 40, 80, 160], s)} kVA` : `${pick([250, 500, 1000, 1250, 2000], s)} kVA`],
        ['Input', type.name === 'Generator' ? pick(['Diesel', 'Diesel', 'Natural Gas'], s, 1) : '415 V, 3 phase'],
        ['Output', '400 / 230 V, 50 Hz'],
        [type.name === 'UPS' ? 'Battery Runtime' : 'Cooling', type.name === 'UPS' ? `${10 + (s % 20)} min at full load` : pick(['Radiator', 'ONAN', 'Air cooled'], s, 2)],
        ['Weight', `${(1 + (s % 12)) * (type.name === 'UPS' ? 45 : 650)} kg`]
      ]);
    case 'Forklift':
    case 'Reach Truck':
      return spec([
        ['Load Capacity', `${pick([1.5, 2, 2.5, 3, 3.5], s)} t`],
        ['Lift Height', `${(3 + (s % 8) * 0.5).toFixed(1)} m`],
        ['Power', pick(['Diesel', 'LPG', 'Electric 48V', 'Electric 80V'], s, 1)],
        ['Tyres', pick(['Pneumatic', 'Solid', 'Non-marking'], s, 2)],
        ['Service Weight', `${3000 + (s % 30) * 60} kg`]
      ]);
    case 'Pickup Truck':
    case 'Van':
    case 'Bus':
      return spec([
        ['Engine', pick(['2.4L Diesel', '2.8L Diesel', '3.0L Diesel', '2.7L Petrol'], s)],
        ['Transmission', pick(['6-speed Manual', '6-speed Automatic', '8-speed Automatic'], s, 1)],
        [type.name === 'Bus' ? 'Seating' : 'Payload', type.name === 'Bus' ? `${pick([26, 30, 40, 52], s, 2)} seats` : `${900 + (s % 12) * 50} kg`],
        ['Fuel Tank', `${70 + (s % 60)} L`],
        ['Gross Weight', `${type.name === 'Bus' ? 9000 + (s % 30) * 100 : 2800 + (s % 30) * 30} kg`]
      ]);
    case 'Air Conditioner':
    case 'Chiller':
    case 'Cooling Tower':
    case 'Fan Coil Unit':
      return spec([
        ['Cooling Capacity', type.name === 'Air Conditioner' || type.name === 'Fan Coil Unit' ? `${pick([1.5, 2, 3, 5, 10], s)} TR` : `${pick([150, 250, 400, 600], s)} TR`],
        ['Refrigerant', pick(['R-32', 'R-410A', 'R-134a', 'R-1234ze'], s, 1)],
        ['Power Supply', pick(['230 V, 1 phase', '415 V, 3 phase'], s, 2)],
        ['Airflow', `${(800 + (s % 40) * 100).toLocaleString('en-US')} CFM`],
        ['EER', (10 + (s % 30) / 10).toFixed(1)],
        ['Weight', `${40 + (s % 60) * 20} kg`]
      ]);
    case 'Office Chair':
      return spec([
        ['Material', pick(['Mesh back, fabric seat', 'Leather', 'Fabric'], s)],
        ['Adjustments', 'Height, tilt, armrests, lumbar'],
        ['Max Load', `${120 + (s % 4) * 10} kg`],
        ['Color', pick(['Black', 'Grey', 'Blue'], s, 1)]
      ]);
    default:
      return spec([
        ['Power', pick(['230 V, 1 phase', '415 V, 3 phase', '18 V battery', '-'], s)],
        ['Capacity', `${pick([5, 10, 22, 45, 75, 110], s, 1)} ${pick(['kW', 'L', 'kg'], s, 2)}`],
        ['Weight', `${2 + (s % 90) * 5} kg`],
        ['Dimensions (mm)', `${400 + (s % 40) * 20} x ${300 + (s % 30) * 15} x ${500 + (s % 25) * 30}`]
      ]);
  }
}

function base(type: AssetTypeInfo, manufacturer: string, s: number): Omit<AssetModelRecord, 'code' | 'name' | 'description' | 'specs' | 'status' | 'assetCount' | 'createdOn' | 'updatedOn'> {
  const [low, high] = PRICE_RANGE[type.category] ?? [1000, 10000];
  const price = Math.round((low + ((s % 997) / 997) * (high - low)) / 50) * 50;
  const heavy = ['Machinery', 'Vehicles', 'HVAC', 'Electrical', 'Facilities', 'Power Generation', 'Material Handling', 'Renewable Energy'].includes(type.category);
  return {
    manufacturer,
    assetType: type.name,
    category: type.category,
    image: null,
    lifecycleYears: type.lifecycleYears,
    warrantyMonths: type.warrantyMonths,
    pmFrequency: heavy ? pick<PmFrequency>(['Monthly', 'Quarterly', 'Half-yearly'], s) : pick<PmFrequency>(['Yearly', 'None', 'Half-yearly'], s),
    maintenanceStrategy: heavy ? pick<MaintenanceStrategy>(['Preventive', 'Predictive', 'Condition Based'], s, 1) : pick<MaintenanceStrategy>(['Preventive', 'Run to Failure'], s, 1),
    criticality: heavy ? pick<Criticality>(['High', 'Critical', 'Medium'], s, 2) : pick<Criticality>(['Low', 'Medium'], s, 2),
    calibrationRequired: type.category === 'Tools' || type.name === 'CNC Machine',
    costCenter: CATEGORY_COST_CENTERS[type.category] ?? '',
    currency: 'INR - Indian Rupee',
    purchasePrice: price,
    includeInDepreciation: price >= 1000,
    depreciationMethod: heavy ? 'Declining Balance' : 'Straight Line',
    salvagePercent: heavy ? 10 : 5,
    procurementType: price >= 1000 ? 'CAPEX' : 'OPEX',
    subcategories: [`${type.name}s`, pick(['Business Series', 'Standard', 'Heavy Duty', 'Premium'], s, 3)],
    taggingFormat: defaultTaggingFormat(type),
    trackingMethod: type.category === 'Vehicles' ? 'GPS' : heavy ? 'RFID' : pick<TrackingMethod>(['RFID', 'BLE', 'QR Code', 'Barcode'], s, 4),
    defaultCondition: 'New',
    serialRequired: type.category !== 'Furniture',
    assignable: ['IT Equipment', 'Tools'].includes(type.category)
  };
}




// Models per manufacturer in the approved Manufacturer design, counting the rows above

// Registered assets per manufacturer in the same design
const DESCRIPTIONS: Record<string, string> = {
  'IT Equipment': 'for office and remote users',
  'Network Equipment': 'for campus and branch networks',
  Machinery: 'for production lines',
  Vehicles: 'for site logistics and transport',
  HVAC: 'for building cooling and ventilation',
  Electrical: 'for power distribution and backup',
  Facilities: 'for building services',
  'Safety & Security': 'for fire and life safety',
  Security: 'for site surveillance',
  Tools: 'for maintenance teams',
  Furniture: 'for workstations and meeting rooms'
};

function stamp(day: number): string {
  return `${sampleDay(-Math.max(1, 900 - day))}T${String(8 + (day % 9)).padStart(2, '0')}:30`;
}

export function initialAssetModels(): AssetModelRecord[] {
  // One model per distinct (asset type, model) pair of the sample register; asset counts are the register's.
  const pairs = new Map<string, typeof SAMPLE_ASSETS>();
  for (const a of SAMPLE_ASSETS) pairs.set(`${a.type}|${a.model}`, [...(pairs.get(`${a.type}|${a.model}`) ?? []), a]);
  return [...pairs.values()].map((assets, i): AssetModelRecord => {
    const first = assets[0];
    const type = typeInfo(first.type)!;
    const s = i * 131 + 17;
    const avgCost = Math.round(assets.reduce((sum, a) => sum + a.cost, 0) / assets.length / 1000) * 1000;
    return {
      ...base(type, first.manufacturer, s),
      code: `MOD-${manufacturerCode(first.manufacturer)}-${first.model.replace(/[^A-Za-z0-9]/g, '').toUpperCase()}`,
      name: first.model,
      description: `${first.name} supplied by ${first.manufacturer}.`,
      specs: specsFor(type, s),
      status: 'Active',
      purchasePrice: avgCost,
      subcategories: [first.subCategory],
      assetCount: assets.length,
      createdOn: `${sampleDay(-700 + i * 9)}T10:30`,
      updatedOn: `${sampleDay(-40 + i)}T14:45`
    };
  });
}

export function blankAssetModel(): AssetModelRecord {
  return {
    code: '',
    name: '',
    manufacturer: '',
    assetType: '',
    category: '',
    description: '',
    image: null,
    status: 'Active',
    specs: [],
    lifecycleYears: 5,
    warrantyMonths: 12,
    pmFrequency: 'Yearly',
    maintenanceStrategy: 'Preventive',
    criticality: 'Medium',
    calibrationRequired: false,
    costCenter: '',
    currency: 'INR - Indian Rupee',
    purchasePrice: null,
    includeInDepreciation: true,
    depreciationMethod: 'Straight Line',
    salvagePercent: 5,
    procurementType: 'CAPEX',
    subcategories: [],
    taggingFormat: '',
    trackingMethod: 'RFID',
    defaultCondition: 'New',
    serialRequired: true,
    assignable: false,
    assetCount: 0,
    createdOn: '',
    updatedOn: ''
  };
}
