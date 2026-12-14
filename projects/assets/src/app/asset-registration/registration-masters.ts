/**
 * Static masters used by Asset Registration until the APIs are wired up (review §4.1):
 * data-source codes, Registration Templates (P0), the Model Master with its inherited specifications
 * and templates, category-specific mandatory fields, duplicate-check registry, identifiers, IoT devices,
 * Financial book value and the Nameplate OCR sample (P2).
 *
 * Sample data follows review §11: AST-0001 = Diesel Generator 250 kVA, Meridian Power MP-250D,
 * Machinery & Equipment -> Power Generation -> Generator (Generator / Transformer are asset TYPES).
 */

/** FE Frontend Input, LM Linked Master, BE Backend Processing, FD Field Device, EXT External Integration. */
export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export const DATA_SOURCES: { code: DataSource; label: string; hint: string }[] = [
  { code: 'FE', label: 'Frontend Input', hint: 'Entered or configured on this screen' },
  { code: 'LM', label: 'Linked Master', hint: "Selected from another module's master" },
  { code: 'BE', label: 'Backend Processing', hint: 'Generated, calculated or aggregated by the backend' },
  { code: 'FD', label: 'Field Device', hint: 'RFID / BLE / GPS / sensors / PLC' },
  { code: 'EXT', label: 'External Integration', hint: 'ERP / HRMS / MES / BMS' },
];

export interface TemplateRef {
  code: string;
  name: string;
}

export interface MeterConfig {
  name: string;
  unit: string;
  /** FD = read from a device, FE = entered manually. */
  source: 'FD' | 'FE';
  /** Opening reading at registration. */
  reading: string;
}

/** A record of the Model / Manufacturer Master (Asset Types & Models). */
export interface ModelMaster {
  model: string;
  version: string;
  manufacturer: string;
  category: string;
  subCategory: string;
  assetType: string;
  assetSubType: string;
  usefulLifeYears: string;
  /** Technical specification values keyed like the form's specs (powerRating, voltage, ...). */
  specs: Record<string, string>;
  componentTemplate: TemplateRef & { components: string[] };
  maintenanceTemplate: TemplateRef & { frequency: string; frequencyUnit: string };
  inspectionTemplate: TemplateRef & { frequency: string };
  meters: MeterConfig[];
}

const GENERATOR_METERS: MeterConfig[] = [
  { name: 'Run Hours', unit: 'h', source: 'FD', reading: '0' },
  { name: 'Fuel Level', unit: '%', source: 'FD', reading: '100' },
  { name: 'Energy Output', unit: 'kWh', source: 'FD', reading: '0' },
  { name: 'Load', unit: 'kW', source: 'FD', reading: '0' },
];

export const MODEL_MASTER: ModelMaster[] = [
  {
    model: 'C250D6E', version: 'v3', manufacturer: 'caterpillar',
    category: 'machinery', subCategory: 'power-generation', assetType: 'generator', assetSubType: 'diesel',
    usefulLifeYears: '20',
    specs: {
      powerRating: '250', powerUnit: 'kVA', voltage: '400', voltageUnit: 'V', frequency: '50', frequencyUnit: 'Hz',
      phase: '3-phase', fuelType: 'diesel', fuelTankCapacity: '500', fuelTankUnit: 'liters', length: '3200', width: '1100',
      height: '1800', dimensionUnit: 'mm', weight: '2500', weightUnit: 'kg', ipRating: 'IP23', noiseLevel: '75',
      noiseUnit: 'dBA', lifespan: '20', lifespanUnit: 'years',
    },
    componentTemplate: {
      code: 'CT-C250D6E', name: 'C250D6E Generator Set',
      components: ['Engine - Cat C9', 'Alternator 250 kVA', 'Control Panel EMCP 4.2', 'Radiator & Cooling Fan', 'Base Fuel Tank 500 L', 'Starter Battery & Charger'],
    },
    maintenanceTemplate: { code: 'PM-GEN-250', name: 'Diesel Generator PM - 500 h Service', frequency: '500', frequencyUnit: 'hours' },
    inspectionTemplate: { code: 'INSP-GEN-M', name: 'Generator Monthly Inspection', frequency: 'Monthly' },
    meters: GENERATOR_METERS,
  },
  {
    model: 'C500D6', version: 'v2', manufacturer: 'caterpillar',
    category: 'machinery', subCategory: 'power-generation', assetType: 'generator', assetSubType: 'diesel',
    usefulLifeYears: '20',
    specs: {
      powerRating: '500', powerUnit: 'kVA', voltage: '400', voltageUnit: 'V', frequency: '50', frequencyUnit: 'Hz',
      phase: '3-phase', fuelType: 'diesel', fuelTankCapacity: '1000', fuelTankUnit: 'liters', weight: '4300', weightUnit: 'kg',
      ipRating: 'IP23', noiseLevel: '78', noiseUnit: 'dBA', lifespan: '20', lifespanUnit: 'years',
    },
    componentTemplate: {
      code: 'CT-C500D6', name: 'C500D6 Generator Set',
      components: ['Engine - Cat C15', 'Alternator 500 kVA', 'Control Panel EMCP 4.4', 'Radiator & Cooling Fan', 'Base Fuel Tank 1000 L'],
    },
    maintenanceTemplate: { code: 'PM-GEN-500', name: 'Diesel Generator PM - 500 h Service (Large)', frequency: '500', frequencyUnit: 'hours' },
    inspectionTemplate: { code: 'INSP-GEN-M', name: 'Generator Monthly Inspection', frequency: 'Monthly' },
    meters: GENERATOR_METERS,
  },
  {
    model: 'C275D5', version: 'v1', manufacturer: 'caterpillar',
    category: 'machinery', subCategory: 'power-generation', assetType: 'generator', assetSubType: 'diesel',
    usefulLifeYears: '20',
    specs: {
      powerRating: '275', powerUnit: 'kVA', voltage: '400', voltageUnit: 'V', frequency: '50', frequencyUnit: 'Hz',
      phase: '3-phase', fuelType: 'diesel', fuelTankCapacity: '600', fuelTankUnit: 'liters', ipRating: 'IP23',
      lifespan: '20', lifespanUnit: 'years',
    },
    componentTemplate: {
      code: 'CT-C275D5', name: 'C275D5 Generator Set',
      components: ['Engine - Cat C9', 'Alternator 275 kVA', 'Control Panel EMCP 4.2', 'Radiator & Cooling Fan'],
    },
    maintenanceTemplate: { code: 'PM-GEN-250', name: 'Diesel Generator PM - 500 h Service', frequency: '500', frequencyUnit: 'hours' },
    inspectionTemplate: { code: 'INSP-GEN-M', name: 'Generator Monthly Inspection', frequency: 'Monthly' },
    meters: GENERATOR_METERS,
  },
  {
    model: 'KD500', version: 'v1', manufacturer: 'kohler',
    category: 'machinery', subCategory: 'power-generation', assetType: 'generator', assetSubType: 'diesel',
    usefulLifeYears: '18',
    specs: {
      powerRating: '500', powerUnit: 'kVA', voltage: '400', voltageUnit: 'V', frequency: '50', frequencyUnit: 'Hz',
      phase: '3-phase', fuelType: 'diesel', ipRating: 'IP44', lifespan: '18', lifespanUnit: 'years',
    },
    componentTemplate: { code: 'CT-KD500', name: 'KD500 Generator Set', components: ['Engine - KD Series', 'Alternator 500 kVA', 'Controller APM603'] },
    maintenanceTemplate: { code: 'PM-GEN-500', name: 'Diesel Generator PM - 500 h Service (Large)', frequency: '500', frequencyUnit: 'hours' },
    inspectionTemplate: { code: 'INSP-GEN-M', name: 'Generator Monthly Inspection', frequency: 'Monthly' },
    meters: GENERATOR_METERS,
  },
  {
    model: 'SGT-100', version: 'v1', manufacturer: 'siemens',
    category: 'machinery', subCategory: 'power-generation', assetType: 'generator', assetSubType: 'gas',
    usefulLifeYears: '25',
    specs: { powerRating: '5400', powerUnit: 'kW', voltage: '11', voltageUnit: 'kV', frequency: '50', frequencyUnit: 'Hz', phase: '3-phase', fuelType: 'gas', lifespan: '25', lifespanUnit: 'years' },
    componentTemplate: { code: 'CT-SGT100', name: 'SGT-100 Gas Turbine Package', components: ['Gas Turbine Core', 'Gearbox', 'Generator', 'Lube Oil System'] },
    maintenanceTemplate: { code: 'PM-GT-4000', name: 'Gas Turbine PM - 4000 h Inspection', frequency: '4000', frequencyUnit: 'hours' },
    inspectionTemplate: { code: 'INSP-GT-Q', name: 'Gas Turbine Quarterly Inspection', frequency: 'Quarterly' },
    meters: [{ name: 'Run Hours', unit: 'h', source: 'FD', reading: '0' }, { name: 'Starts', unit: 'count', source: 'FD', reading: '0' }],
  },
];

export const MAINTENANCE_TEMPLATES: TemplateRef[] = [
  { code: 'PM-GEN-250', name: 'Diesel Generator PM - 500 h Service' },
  { code: 'PM-GEN-500', name: 'Diesel Generator PM - 500 h Service (Large)' },
  { code: 'PM-GT-4000', name: 'Gas Turbine PM - 4000 h Inspection' },
  { code: 'PM-TRF-Y', name: 'Transformer Annual PM' },
  { code: 'PM-HVAC-Q', name: 'HVAC Quarterly PM' },
];

export const INSPECTION_TEMPLATES: TemplateRef[] = [
  { code: 'INSP-GEN-M', name: 'Generator Monthly Inspection' },
  { code: 'INSP-GT-Q', name: 'Gas Turbine Quarterly Inspection' },
  { code: 'INSP-TRF-Q', name: 'Transformer Quarterly Inspection' },
  { code: 'INSP-SAFE-M', name: 'Monthly Safety Walkdown' },
];

/** Registration Templates (P0): pre-set classification, model and defaults for a kind of asset. */
export interface RegistrationTemplate {
  code: string;
  name: string;
  version: string;
  description: string;
  category: string;
  subCategory: string;
  assetType: string;
  assetSubType: string;
  model: string;
  criticality: string;
  functionPurpose: string;
  taggingMethod: string;
  complianceCategory: string;
  assetClass: string;
  maintenanceTemplate: string;
  inspectionTemplate: string;
}

export const REGISTRATION_TEMPLATES: RegistrationTemplate[] = [
  {
    code: 'RT-GEN-DSL', name: 'Diesel Generator (Power Generation)', version: 'v2',
    description: 'Machinery & Equipment > Power Generation > Generator, model C250D6E, PM & inspection templates',
    category: 'machinery', subCategory: 'power-generation', assetType: 'generator', assetSubType: 'diesel', model: 'C250D6E',
    criticality: 'critical', functionPurpose: 'backup-power', taggingMethod: 'barcode', complianceCategory: 'safety-critical',
    assetClass: 'ppe-plant', maintenanceTemplate: 'PM-GEN-250', inspectionTemplate: 'INSP-GEN-M',
  },
  {
    code: 'RT-TRF', name: 'Transformer (Power Generation)', version: 'v1',
    description: 'Machinery & Equipment > Power Generation > Transformer, annual PM',
    category: 'machinery', subCategory: 'power-generation', assetType: 'transformer', assetSubType: 'step-down', model: '',
    criticality: 'high', functionPurpose: 'primary-power', taggingMethod: 'rfid', complianceCategory: 'safety-critical',
    assetClass: 'ppe-plant', maintenanceTemplate: 'PM-TRF-Y', inspectionTemplate: 'INSP-TRF-Q',
  },
  {
    code: 'RT-CHL', name: 'Chiller (HVAC)', version: 'v1',
    description: 'Machinery & Equipment > HVAC > Chiller, quarterly PM',
    category: 'machinery', subCategory: 'hvac', assetType: 'chiller', assetSubType: '', model: '',
    criticality: 'high', functionPurpose: 'utility', taggingMethod: 'qr', complianceCategory: 'environmental',
    assetClass: 'ppe-plant', maintenanceTemplate: 'PM-HVAC-Q', inspectionTemplate: 'INSP-SAFE-M',
  },
  {
    code: 'RT-LAP', name: 'Laptop (IT & Electronics)', version: 'v1',
    description: 'IT & Electronics > Laptops > Laptop, no PM',
    category: 'it', subCategory: 'laptops', assetType: 'laptop', assetSubType: '', model: '',
    criticality: 'low', functionPurpose: 'utility', taggingMethod: 'barcode', complianceCategory: 'none',
    assetClass: 'ppe-it', maintenanceTemplate: '', inspectionTemplate: '',
  },
];

/** Category-specific mandatory fields: by category value and by asset type value. Field = AssetForm key. */
export interface MandatoryRule {
  field: string;
  label: string;
  step: number;
}

export const CATEGORY_MANDATORY: Record<string, MandatoryRule[]> = {
  machinery: [
    { field: 'serialNumber', label: 'Serial Number', step: 0 },
    { field: 'manufacturer', label: 'Manufacturer', step: 0 },
    { field: 'model', label: 'Model', step: 0 },
    { field: 'installationDate', label: 'Installation Date', step: 3 },
  ],
  it: [{ field: 'serialNumber', label: 'Serial Number', step: 0 }],
  vehicles: [
    { field: 'serialNumber', label: 'Serial Number (VIN)', step: 0 },
    { field: 'manufacturer', label: 'Manufacturer', step: 0 },
  ],
};

export const TYPE_MANDATORY: Record<string, MandatoryRule[]> = {
  generator: [
    { field: 'usefulLife', label: 'Useful Life', step: 1 },
    { field: 'maintenanceTemplate', label: 'Maintenance Template', step: 4 },
    { field: 'inspectionTemplate', label: 'Inspection Template', step: 4 },
  ],
  transformer: [{ field: 'maintenanceTemplate', label: 'Maintenance Template', step: 4 }],
};

/** Records already in the Asset Master, used by the duplicate check (tag, serial, identifiers). */
export const EXISTING_REGISTRY: { tag: string; name: string; serial: string; identifiers: string[] }[] = [
  { tag: 'AST-0001', name: 'Diesel Generator 250 kVA', serial: 'MER2026G45001', identifiers: ['DG250-2026-00045', 'E28011606000020B3C4F8E9A'] },
  { tag: 'AST-0002', name: 'Diesel Generator 500 kVA', serial: 'CAT2025G31007', identifiers: ['DG500-2025-00031'] },
  { tag: 'AST-0008', name: 'Transformer 1 MVA', serial: 'SIE-TR-2024-0012', identifiers: ['TRF-1000-2024-00012'] },
];

export type IdentifierType = 'Barcode' | 'QR Code' | 'RFID' | 'NFC';

/** Extra identifiers (beyond the primary barcode / QR / RFID) linked to the same asset; owned by Tag Management. */
export interface AssetIdentifier {
  type: IdentifierType;
  value: string;
  label: string;
  source: 'FE' | 'FD';
  status: 'Active' | 'Pending print' | 'Unverified';
}

export const SAMPLE_IDENTIFIERS: AssetIdentifier[] = [
  { type: 'RFID', value: 'E28011606000020B3C4F8E9B', label: 'Canopy rear (secondary)', source: 'FD', status: 'Active' },
  { type: 'QR Code', value: 'QR-AST-0001-CP', label: 'Control panel door', source: 'FE', status: 'Pending print' },
];

/** Devices known to Tracking & IoT; mapping one links its telemetry to this asset. */
export interface IotDevice {
  deviceId: string;
  type: string;
  protocol: string;
  signals: string;
  status: 'Online' | 'Offline' | 'Pending';
}

export const IOT_DEVICES: IotDevice[] = [
  { deviceId: 'GW-PLC-0045', type: 'Generator Controller Gateway', protocol: 'Modbus TCP', signals: 'Run hours, load, alarms', status: 'Online' },
  { deviceId: 'BLE-AC23-0045', type: 'BLE Beacon', protocol: 'BLE', signals: 'Observed location', status: 'Online' },
  { deviceId: 'SNS-FUEL-0112', type: 'Fuel Level Sensor', protocol: 'LoRaWAN', signals: 'Fuel level %', status: 'Pending' },
  { deviceId: 'SNS-VIB-0331', type: 'Vibration Sensor', protocol: 'MQTT', signals: 'Vibration RMS', status: 'Offline' },
];

/** Read-only Financial / ERP view of the asset (straight-line, 250,000 over 20 years, Jul-Nov 2026). */
export const FINANCIAL_BOOK_VALUE = {
  bookValue: 244791.67,
  accumulatedDepreciation: 5208.33,
  asOf: '2026-11-30',
  method: 'Straight-line',
  source: 'Financial / ERP (FI-AA)',
};

export const ASSET_CLASSES = [
  { label: 'PPE - Plant & Machinery', value: 'ppe-plant' },
  { label: 'PPE - IT Equipment', value: 'ppe-it' },
  { label: 'PPE - Vehicles', value: 'ppe-vehicles' },
  { label: 'PPE - Furniture & Fixtures', value: 'ppe-furniture' },
];

export const PARENT_ASSETS = [
  { label: 'PWR-SYS-001 - Main Plant Power System', value: 'PWR-SYS-001' },
  { label: 'PWR-SYS-002 - Production Block 1 Emergency Power', value: 'PWR-SYS-002' },
  { label: 'HVAC-SYS-001 - Central Cooling Plant', value: 'HVAC-SYS-001' },
];

export const ORGANIZATIONS = [
  { label: 'Assets360 Industries LLC', value: 'a360-llc' },
  { label: 'Assets360 Facilities Services', value: 'a360-fs' },
];

/** Nameplate OCR (P2): suggestions must be verified before they are applied to the form. */
export interface OcrSuggestion {
  /** AssetForm key, or "specs.<key>" for a technical specification. */
  field: string;
  label: string;
  /** Text as read from the nameplate. */
  read: string;
  /** Value that would be written to the form. */
  value: string;
  confidence: number;
  verified: boolean;
}

export const OCR_SAMPLE: OcrSuggestion[] = [
  { field: 'manufacturer', label: 'Manufacturer', read: 'CATERPILLAR', value: 'caterpillar', confidence: 98, verified: false },
  { field: 'model', label: 'Model', read: 'C250 D6E', value: 'C250D6E', confidence: 95, verified: false },
  { field: 'serialNumber', label: 'Serial Number', read: 'CAT2026G4500I', value: 'CAT2026G4500I', confidence: 71, verified: false },
  { field: 'specs.powerRating', label: 'Rated Power (kVA)', read: '250 kVA', value: '250', confidence: 94, verified: false },
  { field: 'specs.voltage', label: 'Voltage (V)', read: '400/230 V', value: '400', confidence: 90, verified: false },
];
