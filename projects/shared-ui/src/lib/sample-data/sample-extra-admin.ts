/** Extra sample data for the admin pages (pass 2). Additive; reads must go through mockOnly(). */
import { SAMPLE_ASSETS, SAMPLE_SITES, SAMPLE_PEOPLE, SAMPLE_VENDORS, sampleDay, sampleNoise } from './sample-data';
void [SAMPLE_ASSETS, SAMPLE_SITES, SAMPLE_PEOPLE, SAMPLE_VENDORS, sampleDay, sampleNoise];
export {};

// ---------------------------------------------------------------- master data: suppliers, service providers, staff

/** [name, category, city, contact, phone, email local part, rating, brand names] — suppliers (the 4 sample vendors + fictional Indian ones). */
export const SAMPLE_SUPPLIER_ROWS: [string, string, string, string, string, string, number, string[]][] = [
  ['Apex Industrial Supplies', 'Spare Parts', 'Pune', 'Rahul Bhatt', '+91 20 4100 2101', 'sales', 4.6, ['Meridian Power', 'Ironclad Handling']],
  ['Northwind Equipment Co.', 'Electrical Equipment', 'Bhiwandi', 'Sunita Naik', '+91 22 4100 2102', 'orders', 4.4, ['Altair Controls', 'Meridian Power']],
  ['Summit Service Partners', 'Tools & Hardware', 'Pune', 'Deepak Kale', '+91 20 4100 2103', 'info', 4.2, ['Ironclad Handling']],
  ['Orion Electricals', 'Electrical Equipment', 'Bengaluru', 'Lakshmi Hegde', '+91 80 4100 2104', 'sales', 4.7, ['Altair Controls', 'Helios Solar']],
  ['Bharat Tech Distribution', 'IT Hardware', 'Bengaluru', 'Manish Gupta', '+91 80 4100 2105', 'sales', 4.5, ['Quanta Devices']],
  ['Deccan Safety Products', 'Safety Equipment', 'Pune', 'Pooja Jadhav', '+91 20 4100 2106', 'info', 4.3, ['Flameguard', 'Sentinel Systems']],
  ['Kaveri Cooling Systems', 'HVAC Equipment', 'Pune', 'Suresh Pai', '+91 20 4100 2107', 'orders', 4.1, ['Vertex Climate']],
  ['Sahyadri Fasteners & Tools', 'Tools & Hardware', 'Pune', 'Amit Phadke', '+91 20 4100 2108', 'sales', 3.9, ['Ironclad Handling']],
  ['Narmada Office Supplies', 'Office Supplies', 'Bengaluru', 'Kavita Menon', '+91 80 4100 2109', 'orders', 4.0, []],
  ['Himalaya Lubricants', 'Consumables', 'Bhiwandi', 'Tarun Arora', '+91 22 4100 2110', 'sales', 4.2, ['Meridian Power']],
  ['Ganga Networks', 'Network Equipment', 'Bengaluru', 'Nitin Rao', '+91 80 4100 2111', 'info', 4.4, ['Quanta Devices', 'Sentinel Systems']],
  ['Yamuna Fleet Services', 'Vehicles & Fleet', 'Bhiwandi', 'Farah Sayyed', '+91 22 4100 2112', 'orders', 3.8, ['Ironclad Handling']],
];

/** [name, service type, city, contact, phone, email local part, rating, inactive] — service providers. */
export const SAMPLE_SERVICE_PROVIDER_ROWS: [string, string, string, string, string, string, number, boolean][] = [
  ['Summit Service Partners', 'Maintenance', 'Pune', 'Deepak Kale', '+91 20 4100 3101', 'support', 4.5, false],
  ['Apex Facility Services', 'Facilities Management', 'Pune', 'Rahul Bhatt', '+91 20 4100 3102', 'contact', 4.3, false],
  ['Meridian Field Engineering', 'Installation', 'Pune', 'Anil Deshpande', '+91 20 4100 3103', 'info', 4.7, false],
  ['Sentinel Inspection Services', 'Inspection', 'Bhiwandi', 'Rekha Shinde', '+91 22 4100 3104', 'info', 4.2, false],
  ['Calibrate India Labs', 'Calibration', 'Bengaluru', 'Vivek Nambiar', '+91 80 4100 3105', 'service', 4.6, false],
  ['Flameguard Fire Services', 'Testing & Commissioning', 'Pune', 'Meera Kulkarni', '+91 20 4100 3106', 'service', 4.4, false],
  ['Greenleaf Pest Control', 'Pest Control', 'Bengaluru', 'Ishaan Bose', '+91 80 4100 3107', 'info', 3.9, true],
  ['Clearview Cleaning Co.', 'Cleaning', 'Bengaluru', 'Shalini Reddy', '+91 80 4100 3108', 'contact', 4.0, false],
];

export interface SampleStaffRow {
  name: string;
  department: string;
  designation: string;
  site: string;
  skills: string[];
}

/** Master-data people: the 10 SAMPLE_PEOPLE first, then fictional Indian technicians / operators so the lists are not tiny. */
export const SAMPLE_STAFF: SampleStaffRow[] = [
  { name: 'Demo Admin', department: 'Administration', designation: 'Administrator', site: 'Tech Park Office', skills: ['Communication', 'CMMS Usage'] },
  { name: 'Aarav Mehta', department: 'Operations', designation: 'Manager', site: 'Riverside Plant', skills: ['Team Leadership', 'Permit to Work'] },
  { name: 'Isha Verma', department: 'Maintenance', designation: 'Planner', site: 'Riverside Plant', skills: ['Electrical', 'CMMS Usage'] },
  { name: 'Rohan Desai', department: 'Maintenance', designation: 'Technician', site: 'Riverside Plant', skills: ['Mechanical', 'HVAC'] },
  { name: 'Neha Kulkarni', department: 'Quality', designation: 'Inspector', site: 'Riverside Plant', skills: ['Asset Inspection', 'Report Writing'] },
  { name: 'Vikram Joshi', department: 'Stores', designation: 'Supervisor', site: 'Central Warehouse', skills: ['Team Leadership', 'Communication'] },
  { name: 'Ananya Rao', department: 'IT Support', designation: 'Administrator', site: 'Tech Park Office', skills: ['IT/Network', 'CMMS Usage'] },
  { name: 'Kabir Shah', department: 'Facilities', designation: 'Supervisor', site: 'Riverside Plant', skills: ['Plumbing', 'Civil'] },
  { name: 'Meera Iyer', department: 'Safety', designation: 'Officer', site: 'Riverside Plant', skills: ['Safety', 'Fire Protection', 'First Aid'] },
  { name: 'Sanjay Patil', department: 'Finance', designation: 'Manager', site: 'Tech Park Office', skills: ['Communication'] },
  { name: 'Pranav Kulkarni', department: 'Maintenance', designation: 'Senior Technician', site: 'Riverside Plant', skills: ['Electrical', 'Instrumentation'] },
  { name: 'Smita Bhosale', department: 'Maintenance', designation: 'Technician', site: 'Riverside Plant', skills: ['Mechanical', 'Welding'] },
  { name: 'Harish Nair', department: 'Maintenance', designation: 'Technician', site: 'Riverside Plant', skills: ['HVAC', 'Refrigeration'] },
  { name: 'Tanvi Gokhale', department: 'Maintenance', designation: 'Engineer', site: 'Riverside Plant', skills: ['Reliability Engineering', 'Electrical'] },
  { name: 'Yash Chavan', department: 'Operations', designation: 'Technician', site: 'Riverside Plant', skills: ['Mechanical', 'Asset Inspection'] },
  { name: 'Divya Pillai', department: 'Operations', designation: 'Coordinator', site: 'Riverside Plant', skills: ['Communication', 'CMMS Usage'] },
  { name: 'Mohit Agarwal', department: 'Stores', designation: 'Storekeeper', site: 'Central Warehouse', skills: ['Inventory Control'] },
  { name: 'Rekha Menon', department: 'Stores', designation: 'Storekeeper', site: 'Central Warehouse', skills: ['Inventory Control', 'Communication'] },
  { name: 'Ajay Thakur', department: 'Facilities', designation: 'Technician', site: 'Central Warehouse', skills: ['Electrical', 'Plumbing'] },
  { name: 'Lata Kamble', department: 'Facilities', designation: 'Technician', site: 'Tech Park Office', skills: ['HVAC', 'Plumbing'] },
  { name: 'Nikhil Rane', department: 'IT Support', designation: 'Technician', site: 'Tech Park Office', skills: ['IT/Network'] },
  { name: 'Shreya Dutta', department: 'Quality', designation: 'Inspector', site: 'Central Warehouse', skills: ['Asset Inspection', 'Safety'] },
  { name: 'Gaurav Sinha', department: 'Safety', designation: 'Officer', site: 'Central Warehouse', skills: ['Safety', 'Fire Protection'] },
  { name: 'Anjali Bhatt', department: 'Human Resources', designation: 'Coordinator', site: 'Tech Park Office', skills: ['Communication'] },
];

// ---------------------------------------------------------------- display dates relative to today (admin / platform seeds)

const MONTHS_SHORT = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

function sampleParts(offset: number): { d: string; m: string; y: number } {
  const [y, m, d] = sampleDay(offset).split('-').map(Number);
  return { d: String(d).padStart(2, '0'), m: MONTHS_SHORT[m - 1], y };
}

/** "27 Nov 2026" for today + offset days. */
export function sampleDMY(offset: number): string {
  const p = sampleParts(offset);
  return `${p.d} ${p.m} ${p.y}`;
}

/** "27 Nov" for today + offset days. */
export function sampleDM(offset: number): string {
  const p = sampleParts(offset);
  return `${p.d} ${p.m}`;
}

/** "Nov 2026" for today + offset days. */
export function sampleMonthYear(offset: number): string {
  const p = sampleParts(offset);
  return `${p.m} ${p.y}`;
}
