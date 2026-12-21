// Static demo data for the Inspection module. Every resource the pages request is seeded here; the in-memory
// stores in inspection-api.ts copy these rows and apply creates / updates / deletes to that copy.
// Dates are relative to today so overdue / due-soon states stay meaningful whenever the demo is opened.
import { SAMPLE_ASSETS, SAMPLE_INSPECTIONS, SAMPLE_WORK_ORDERS, mockOnly, sampleAssetByTag } from 'shared-ui';
import {
  CalibrationInstrument,
  Checklist,
  ChecklistSection,
  Inspection,
  InspectionAudit,
  InspectionFinding,
  InspectionPlan,
  InspectionResponse,
  InspectionTask,
  InspectionType,
  NotificationTemplate,
  NumberingSequence,
  ReportTemplate,
  SignatureAndStamp,
  SignOffStep,
  TaskCategory,
  WorkingCalendar,
  WorkingDay
} from './inspection.models';

const CLIENT_ID = 'demo-client';
const TENANT_ID = 'demo-tenant';
const YEAR = new Date().getFullYear();

const pad = (n: number) => String(n).padStart(2, '0');

/** Local 'YYYY-MM-DD', `offset` days from today. */
function day(offset: number): string {
  const d = new Date();
  d.setDate(d.getDate() + offset);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/** ISO date-time `offset` days from today at local `hh:mm`. */
function at(offset: number, time = '09:00'): string {
  const [h, m] = time.split(':').map(Number);
  const d = new Date();
  d.setDate(d.getDate() + offset);
  d.setHours(h!, m!, 0, 0);
  return d.toISOString();
}

function audit(id: string, status: string, createdDaysAgo: number, by = 'demo.admin@example.com', updatedDaysAgo?: number): InspectionAudit {
  return {
    id,
    status,
    createdBy: by,
    createdAt: at(-createdDaysAgo, '10:15'),
    updatedBy: updatedDaysAgo !== undefined ? by : null,
    updatedAt: updatedDaysAgo !== undefined ? at(-updatedDaysAgo, '16:40') : null,
    clientId: CLIENT_ID,
    tenantId: TENANT_ID
  };
}

/** Placeholder evidence photo (inline SVG, so the demo needs no image host). */
function photo(caption: string): string {
  const svg =
    `<svg xmlns="http://www.w3.org/2000/svg" width="640" height="480" viewBox="0 0 640 480">` +
    `<rect width="640" height="480" fill="#475569"/><circle cx="320" cy="200" r="70" fill="#64748b"/>` +
    `<text x="320" y="340" text-anchor="middle" font-family="Arial" font-size="22" fill="#f8fafc">${caption.replace(/[<&>]/g, '')}</text></svg>`;
  return `data:image/svg+xml;utf8,${encodeURIComponent(svg)}`;
}

// ===== People =====
const PLANNER = 'Isha Verma';
const FACILITIES = 'Kabir Shah';
const TECH = 'Rohan Desai';
const SAFETY = 'Meera Iyer';
const LOGISTICS = 'Vikram Joshi';
const QUALITY = 'Neha Kulkarni';

// ===== Task categories =====
export const TASK_CATEGORIES: TaskCategory[] = [
  ['Safety', 'Life-safety and protective system checks'],
  ['Mechanical', 'Moving parts, leaks, fluids and mounting'],
  ['Electrical', 'Voltages, insulation, terminations and protection'],
  ['Condition', 'Visual condition, vibration and thermography'],
  ['Instrumentation', 'Gauges, sensors and control readings']
].map(([name, description], i) => ({
  ...audit(`tc-${i + 1}`, 'Active', 220),
  categoryCode: `TC-${String(i + 1).padStart(3, '0')}`,
  categoryName: name!,
  description: description!,
  displayOrder: i + 1
}));

// ===== Inspection tasks =====
type TaskSeed = [
  code: string,
  title: string,
  category: string,
  responseType: string,
  unit: string,
  min: number | null,
  max: number | null,
  minutes: number,
  severity: string,
  critical: boolean,
  procedure: string
];

const TASK_SEEDS: TaskSeed[] = [
  ['ITK-001', 'Fire pump discharge pressure', 'Instrumentation', 'Numeric', 'bar', 7, 10, 10, 'Critical', true, 'Start the pump on test line and read the discharge gauge once pressure stabilises.'],
  ['ITK-002', 'Pump casing and gland leak check', 'Mechanical', 'Pass / Fail', '', null, null, 5, 'High', false, 'Inspect casing, gland packing and flanges for drips or wet patches.'],
  ['ITK-003', 'Jockey pump auto-start on pressure drop', 'Safety', 'Yes / No', '', null, null, 8, 'Critical', true, 'Open the test drain and confirm the jockey pump starts at the set cut-in pressure.'],
  ['ITK-004', 'Engine coolant level', 'Mechanical', 'Pass / Fail', '', null, null, 3, 'Medium', false, 'With the engine cold, confirm coolant is between MIN and MAX marks.'],
  ['ITK-005', 'Starter battery voltage', 'Electrical', 'Numeric', 'V', 24, 28.5, 5, 'High', false, 'Measure across battery terminals with the charger connected.'],
  ['ITK-006', 'Output voltage under load', 'Electrical', 'Numeric', 'V', 380, 420, 20, 'High', true, 'Run on load bank at 75% and record line-to-line voltage.'],
  ['ITK-007', 'Exhaust and fuel line leak check', 'Safety', 'Pass / Fail', '', null, null, 5, 'Critical', true, 'Inspect fuel lines, filters and exhaust joints for leaks or soot marks.'],
  ['ITK-008', 'Chilled water leaving temperature', 'Instrumentation', 'Numeric', '°C', 5, 8, 5, 'Medium', false, 'Read leaving water temperature on the chiller controller.'],
  ['ITK-009', 'Compressor vibration (overall velocity)', 'Condition', 'Numeric', 'mm/s', 0, 4.5, 10, 'High', false, 'Measure RMS velocity on the compressor drive-end bearing.'],
  ['ITK-010', 'Condenser coil condition', 'Condition', 'Pass / Fail', '', null, null, 5, 'Low', false, 'Check fins for fouling, corrosion or damage.'],
  ['ITK-011', 'Battery string internal resistance', 'Electrical', 'Numeric', 'mΩ', 0, 6, 25, 'High', false, 'Measure each block with the battery analyser; record the highest value.'],
  ['ITK-012', 'Transformer top oil temperature', 'Electrical', 'Numeric', '°C', 0, 85, 5, 'Critical', true, 'Read the oil temperature indicator; note the maximum pointer.'],
  ['ITK-013', 'Thermographic scan of terminations', 'Condition', 'Numeric', '°C rise', 0, 15, 15, 'High', false, 'Scan LV/HV terminations under load; record the hottest rise above ambient.'],
  ['ITK-014', 'Fire alarm panel fault indications', 'Safety', 'Pass / Fail', '', null, null, 5, 'Critical', true, 'Confirm no active fault or disablement LEDs on the panel.'],
  ['ITK-015', 'Brakes, horn and lights functional', 'Safety', 'Pass / Fail', '', null, null, 5, 'Critical', true, 'Test service brake, parking brake, horn, beacon and reverse alarm.'],
  ['ITK-016', 'General condition remarks', 'Condition', 'Text', '', null, null, 5, 'Low', false, 'Record any other observations about the asset or its surroundings.']
];

export const INSPECTION_TASKS: InspectionTask[] = TASK_SEEDS.map(([code, title, category, responseType, unit, min, max, minutes, severity, critical, procedure], i) => ({
  ...audit(`itk-${i + 1}`, 'Active', 200 - i, PLANNER, 40),
  taskCode: code,
  taskTitle: title,
  taskCategory: category,
  taskDescription: procedure.split(';')[0]!,
  responseType,
  unit,
  estimatedDurationMinutes: minutes,
  minValue: min,
  maxValue: max,
  procedure,
  readingRequired: responseType === 'Numeric',
  photoRequiredOnFailure: severity === 'Critical' || severity === 'High',
  createFindingOutsideLimits: responseType === 'Numeric',
  defaultSeverity: severity,
  isCriticalTask: critical,
  isMandatory: responseType !== 'Text',
  isActive: true
}));

const taskByCode = new Map(INSPECTION_TASKS.map((t) => [t.taskCode, t]));

// ===== Checklists =====
function sections(spec: [string, string[]][]): ChecklistSection[] {
  return spec.map(([sectionName, codes], s) => ({
    sectionName,
    order: s + 1,
    tasks: codes.map((code, i) => {
      const t = taskByCode.get(code)!;
      const limits =
        t.minValue != null || t.maxValue != null ? `${t.minValue ?? '—'} to ${t.maxValue ?? '—'} ${t.unit}`.trim() : t.responseType === 'Text' ? 'Recorded' : 'Pass';
      return {
        taskId: t.id,
        taskCode: t.taskCode,
        taskTitle: t.taskTitle,
        responseType: t.responseType,
        weight: t.isCriticalTask ? 3 : t.isMandatory ? 2 : 1,
        isMandatory: t.isMandatory,
        acceptanceCriteria: limits,
        order: i + 1
      };
    })
  }));
}

type ChecklistSeed = [code: string, name: string, typeIdx: number, category: string, assetType: string, modules: string[], version: number, status: string, spec: [string, string[]][]];

const CHECKLIST_SEEDS: ChecklistSeed[] = [
  ['CHK-001', 'Fire Pump Monthly Inspection', 0, 'Fire Safety', 'Fire Pump', ['Inspection', 'Maintenance'], 3, 'Published', [
    ['Pre-start checks', ['ITK-002', 'ITK-014']],
    ['Run test', ['ITK-001', 'ITK-003']],
    ['Close-out', ['ITK-016']]
  ]],
  ['CHK-002', 'Diesel Generator Condition Checklist', 1, 'Power Generation', 'Diesel Generator', ['Inspection', 'Maintenance'], 2, 'Published', [
    ['Static checks', ['ITK-004', 'ITK-005', 'ITK-007']],
    ['Load test', ['ITK-006', 'ITK-013']],
    ['Close-out', ['ITK-016']]
  ]],
  ['CHK-003', 'Chiller & AHU Quarterly PM Checklist', 2, 'HVAC', 'Chiller', ['Inspection', 'Maintenance'], 2, 'Published', [
    ['Performance', ['ITK-008', 'ITK-009']],
    ['Visual', ['ITK-010', 'ITK-002']],
    ['Close-out', ['ITK-016']]
  ]],
  ['CHK-004', 'Transformer & UPS Statutory Inspection', 3, 'Electrical', 'Transformer', ['Inspection', 'Audit'], 1, 'Published', [
    ['Transformer', ['ITK-012', 'ITK-013']],
    ['UPS', ['ITK-011', 'ITK-005']],
    ['Close-out', ['ITK-016']]
  ]],
  ['CHK-005', 'Forklift Daily Pre-use Check', 4, 'Material Handling', 'Forklift', ['Inspection', 'WIP'], 1, 'Published', [
    ['Safety devices', ['ITK-015']],
    ['Power & fluids', ['ITK-005', 'ITK-002']],
    ['Remarks', ['ITK-016']]
  ]],
  ['CHK-006', 'Solar Array Condition Survey', 2, 'Renewable Energy', 'Solar Panel', ['Inspection'], 1, 'Draft', [
    ['Array', ['ITK-010', 'ITK-013']],
    ['Remarks', ['ITK-016']]
  ]]
];

// ===== Inspection types =====
type TypeSeed = [code: string, name: string, category: string, description: string, checklist: string, priority: string, frequency: string, assets: string, role: string, permit: boolean];

const TYPE_SEEDS: TypeSeed[] = [
  ['IT-001', 'Fire Safety Inspection', 'Safety', 'Monthly functional inspection of fire pumps, alarm panels and suppression equipment (NFPA 25).', 'CHK-001', 'Critical', 'Monthly', 'Fire Pump, Fire Alarm Panel', 'Fire Safety Officer', false],
  ['IT-002', 'Generator Condition Inspection', 'Condition', 'Static and load-test inspection of standby generators.', 'CHK-002', 'High', 'Monthly', 'Diesel Generator, Gas Generator', 'Electrical Technician', false],
  ['IT-003', 'HVAC Preventive Inspection', 'Operational', 'Quarterly performance and condition checks of chillers and air handling units.', 'CHK-003', 'Medium', 'Quarterly', 'Chiller, Air Handling Unit, Split AC', 'HVAC Technician', false],
  ['IT-004', 'Electrical Statutory Inspection', 'Regulatory', 'Annual statutory inspection of transformers and UPS systems as required by the utility authority.', 'CHK-004', 'High', 'Annually', 'Transformer, UPS', 'Licensed Electrical Engineer', true],
  ['IT-005', 'Forklift Pre-use Check', 'Safety', 'Daily operator check of forklifts and powered pallet trucks before the first shift.', 'CHK-005', 'High', 'Daily', 'Forklift, Pallet Jack', 'Equipment Operator', false]
];

export const INSPECTION_TYPES: InspectionType[] = TYPE_SEEDS.map(([code, name, category, description, chk, priority, frequency, assets, role, permit], i) => ({
  ...audit(`it-${i + 1}`, 'Active', 210 - i * 3, PLANNER, 30 + i),
  inspectionTypeCode: code,
  inspectionTypeName: name,
  category,
  description,
  defaultChecklistCode: chk,
  defaultChecklistName: CHECKLIST_SEEDS.find((c) => c[0] === chk)![1],
  defaultPriority: priority,
  defaultFrequency: frequency,
  applicableAssets: assets,
  responsibleRole: role,
  photoEvidenceOnFailure: true,
  signatureRequired: category !== 'Operational',
  correctiveActionOnFailure: true,
  permitRequired: permit,
  isActive: true
}));

export const CHECKLISTS: Checklist[] = CHECKLIST_SEEDS.map(([code, name, typeIdx, category, assetType, modules, version, status, spec], i) => {
  const type = INSPECTION_TYPES[typeIdx]!;
  return {
    ...audit(`chk-${i + 1}`, status, 180 - i * 10, FACILITIES, status === 'Draft' ? 2 : 25 + i),
    checklistCode: code,
    templateName: name,
    inspectionTypeId: type.id,
    inspectionTypeName: type.inspectionTypeName,
    assetCategory: category,
    assetType,
    modules,
    scoring: 'Weighted',
    owner: i % 2 ? FACILITIES : PLANNER,
    version,
    versionLabel: `${version}.0`,
    effectiveDate: status === 'Draft' ? null : day(-150 + i * 12),
    sections: sections(spec),
    allMandatoryRequired: true,
    photoOnFailedItems: true,
    inspectorSignatureRequired: type.signatureRequired,
    criticalFailureOverridesScore: true,
    createFindingOnFailure: true,
    routeCorrectiveAction: true,
    isActive: status !== 'Draft'
  };
});

const checklistByCode = new Map(CHECKLISTS.map((c) => [c.checklistCode, c]));

// ===== Plans =====
type PlanSeed = [code: string, name: string, typeIdx: number, frequency: string, assets: number, nextDue: number, inspector: string, lead: number, active: boolean];

// asset counts come from the register: plan -> asset types it covers
const countTypes = (...keys: string[]) => SAMPLE_ASSETS.filter((x) => keys.includes(x.typeKey) && x.status !== 'Disposed').length;

const PLAN_SEEDS: PlanSeed[] = [
  ['PLN-001', 'Monthly Fire Pump Testing', 0, 'Monthly', countTypes('fpm'), 6, SAFETY, 3, true],
  ['PLN-002', 'Standby Generator Monthly Run Test', 1, 'Monthly', countTypes('gen'), 9, TECH, 5, true],
  ['PLN-003', 'Quarterly HVAC Preventive Inspection', 2, 'Quarterly', countTypes('chl', 'ahu', 'ac'), 21, FACILITIES, 7, true],
  ['PLN-004', 'Annual Electrical Statutory Inspection', 3, 'Annually', countTypes('trf', 'ups'), 34, PLANNER, 14, true],
  ['PLN-005', 'Forklift Daily Pre-use Checks', 4, 'Daily', countTypes('flt', 'pjk'), 1, LOGISTICS, 0, true],
  ['PLN-006', 'Fire Alarm Panel Weekly Test', 0, 'Weekly', countTypes('fap'), 4, SAFETY, 1, false]
];

/** Sites the sample plans run at (Riverside Plant first: most plans are there). */
const PLAN_SITES = ['Riverside Plant', 'Riverside Plant', 'Central Warehouse', 'Tech Park Office'];

export const INSPECTION_PLANS: InspectionPlan[] = mockOnly(() => PLAN_SEEDS.map(([code, name, typeIdx, frequency, assets, nextDue, inspector, lead, active], i) => {
  const type = INSPECTION_TYPES[typeIdx]!;
  return {
    ...audit(`pln-${i + 1}`, active ? 'Active' : 'Inactive', 160 - i * 9, PLANNER, 12 + i),
    planCode: code,
    planName: name,
    inspectionTypeName: type.inspectionTypeName,
    category: type.category,
    frequency,
    assetCount: assets,
    siteName: PLAN_SITES[i % PLAN_SITES.length],
    nextDueDate: active ? day(nextDue) : null,
    inspectorName: inspector,
    checklistCode: type.defaultChecklistCode,
    checklistName: type.defaultChecklistName,
    leadTimeDays: lead,
    autoGenerate: active,
    isActive: active
  };
}), []);

// ===== Inspections =====
/** Responses for a checklist; `answers` maps task code -> [reading, result, notes] (missing = pending). */
function responsesFor(checklistCode: string, answers: Record<string, [string, string, string?]> = {}): InspectionResponse[] {
  const chk = checklistByCode.get(checklistCode)!;
  return chk.sections.flatMap((s) =>
    s.tasks.map((ct) => {
      const t = taskByCode.get(ct.taskCode)!;
      const a = answers[ct.taskCode];
      return {
        sectionName: s.sectionName,
        taskCode: t.taskCode,
        taskTitle: t.taskTitle,
        responseType: t.responseType,
        unit: t.unit,
        minValue: t.minValue,
        maxValue: t.maxValue,
        procedure: t.procedure,
        required: t.isMandatory,
        reading: a?.[0] ?? '',
        result: a?.[1] ?? '',
        notes: a?.[2] ?? '',
        evidence: a?.[1] === 'Fail' ? [photo(t.taskTitle)] : []
      };
    })
  );
}

function signOff(state: 'done' | 'review' | 'pending', inspector: string, signedOffset: number): SignOffStep[] {
  return [
    { role: 'Inspector', name: inspector, state: state === 'pending' ? 'Pending' : 'Signed', signedAt: state === 'pending' ? null : at(signedOffset, '15:30') },
    { role: 'Supervisor', name: PLANNER, state: state === 'done' ? 'Signed' : state === 'review' ? 'Awaiting review' : 'Pending', signedAt: state === 'done' ? at(signedOffset + 1, '10:05') : null },
    { role: 'Quality Approver', name: QUALITY, state: state === 'done' ? 'Signed' : 'Pending', signedAt: state === 'done' ? at(signedOffset + 1, '14:20') : null }
  ];
}

/** Inspector names in the sample data are SAMPLE_PEOPLE names already; kept as a map in case a page needs a different display name. */
const SAMPLE_INSPECTION_INSPECTORS: Record<string, string> = {};

interface InspSeed {
  seq: number;
  title: string;
  plan: number | null;
  status: string;
  priority: string;
  asset: [string, string, string];
  site: string;
  dueOffset: number;
  startTime?: string;
  inspector: string;
  team: string;
  department: string;
  trigger: string;
  answers?: Record<string, [string, string, string?]>;
  findings: number;
  typeIdx: number;
  checklist: string;
  result: string | null;
}

const TYPE_SHORT = ['Safety', 'Condition', 'Preventive', 'Statutory', 'Pre-use'];

/** Inspection type (index into INSPECTION_TYPES) and the team per asset type. */
const INSPECTION_KIND: Record<string, { type: number; team: string; department: string; plan: number | null }> = {
  fpm: { type: 0, team: 'Fire Safety Team', department: 'Safety', plan: 0 },
  fap: { type: 0, team: 'Fire Safety Team', department: 'Safety', plan: 5 },
  gen: { type: 1, team: 'Electrical Team', department: 'Maintenance', plan: 1 },
  chl: { type: 2, team: 'HVAC Team', department: 'Facilities', plan: 2 },
  ahu: { type: 2, team: 'HVAC Team', department: 'Facilities', plan: 2 },
  ac: { type: 2, team: 'HVAC Team', department: 'Facilities', plan: 2 },
  trf: { type: 3, team: 'Electrical Team', department: 'Maintenance', plan: 3 },
  ups: { type: 3, team: 'Electrical Team', department: 'Maintenance', plan: 3 },
  flt: { type: 4, team: 'Warehouse Operations', department: 'Logistics', plan: 4 },
  pjk: { type: 4, team: 'Warehouse Operations', department: 'Logistics', plan: 4 },
  trl: { type: 4, team: 'Warehouse Operations', department: 'Logistics', plan: null }
};
const GENERIC_KIND = { type: 2, team: 'Facilities Team', department: 'Facilities', plan: null as number | null };

/** Checklist per asset type (CHK-006, the generic condition survey, for types without their own). */
const CHECKLIST_OF_TYPE: Record<string, string> = { fpm: 'CHK-001', fap: 'CHK-001', gen: 'CHK-002', chl: 'CHK-003', ahu: 'CHK-003', ac: 'CHK-003', trf: 'CHK-004', ups: 'CHK-004', flt: 'CHK-005', pjk: 'CHK-005', trl: 'CHK-005' };

/** A reading inside the acceptance range (or a pass) for every task of a checklist; `failTask` gets an out-of-limits reading. */
function answersFor(checklistCode: string, upTo: number, failTask: number, remarks = false): Record<string, [string, string, string?]> {
  const out: Record<string, [string, string, string?]> = {};
  const tasks = checklistByCode.get(checklistCode)!.sections.flatMap((sec) => sec.tasks);
  tasks.slice(0, upTo).forEach((ct, i) => {
    const t = taskByCode.get(ct.taskCode)!;
    if (i === failTask) {
      out[t.taskCode] = t.responseType === 'Numeric' ? [String(Math.round(((t.maxValue ?? 10) * 1.25) * 10) / 10), 'Fail', 'Reading outside the acceptance limits.'] : ['', 'Fail', 'Does not meet the acceptance criteria.'];
    } else if (t.responseType === 'Numeric') {
      out[t.taskCode] = [String(Math.round((((t.minValue ?? 0) + (t.maxValue ?? 10)) / 2) * 10) / 10), 'Pass'];
    } else if (t.responseType === 'Text') {
      out[t.taskCode] = ['No further observations.', 'Pass'];
    } else {
      out[t.taskCode] = ['', 'Pass'];
    }
  });
  if (remarks) out[tasks[tasks.length - 1]!.taskCode] = ['Minor wear noted; monitor at the next inspection.', 'Pass'];
  return out;
}

const INSPECTION_SEEDS: InspSeed[] = SAMPLE_INSPECTIONS.map((x, i) => {
  const a = sampleAssetByTag(x.assetTag)!;
  const kind = INSPECTION_KIND[a.typeKey] ?? GENERIC_KIND;
  const checklist = CHECKLIST_OF_TYPE[a.typeKey] ?? 'CHK-006';
  const tasks = checklistByCode.get(checklist)!.sections.flatMap((sec) => sec.tasks).length;
  const failing = x.result === 'Fail';
  const remarks = x.result === 'Pass with remarks';
  const inspector = SAMPLE_INSPECTION_INSPECTORS[x.inspector] ?? x.inspector;
  return {
    seq: i + 1,
    title: x.title,
    plan: kind.plan,
    status: x.status,
    priority: a.criticality,
    asset: [a.tag, a.name, `${a.building} - ${a.zone}`],
    site: a.siteName,
    dueOffset: x.dayOffset,
    startTime: ['08:00', '09:00', '10:30', '13:00', '14:30'][i % 5],
    inspector,
    team: kind.team,
    department: kind.department,
    trigger: kind.plan === null ? 'Manual' : 'Scheduled',
    findings: failing || remarks ? 1 : 0,
    answers: x.status === 'Completed' ? answersFor(checklist, tasks, failing ? 0 : -1, remarks) : x.status === 'In Progress' ? answersFor(checklist, 1, -1) : undefined,
    typeIdx: kind.type,
    checklist,
    result: x.result
  };
});

export const INSPECTIONS: Inspection[] = mockOnly(() => INSPECTION_SEEDS.map((s, i) => {
  const plan = s.plan !== null ? INSPECTION_PLANS[s.plan]! : null;
  const typeIdx = s.typeIdx;
  const type = INSPECTION_TYPES[typeIdx]!;
  const checklistCode = s.checklist;
  const chk = checklistByCode.get(checklistCode)!;
  const completed = s.status === 'Completed';
  const started = completed || s.status === 'In Progress';
  const start = s.startTime ?? '09:00';
  const [h, m] = start.split(':').map(Number);
  const end = `${pad(Math.min(h! + 2, 23))}:${pad(m!)}`;
  return {
    ...audit(`ins-${s.seq}`, s.status, Math.max(4, -s.dueOffset + 10), PLANNER, completed ? -s.dueOffset - 1 : s.status === 'In Progress' ? 0 : undefined),
    inspectionCode: `INS-${YEAR}-${String(s.seq).padStart(4, '0')}`,
    title: s.title,
    inspectionTypeName: type.inspectionTypeName,
    typeShort: TYPE_SHORT[typeIdx]!,
    priority: s.priority,
    siteName: s.site,
    department: s.department,
    planCode: plan?.planCode ?? '',
    planName: plan?.planName ?? '',
    trigger: s.trigger,
    description: `${type.inspectionTypeName} of ${s.asset[1]} (${s.asset[0]}) at ${s.site}, ${s.asset[2]}.`,
    scope: 'Asset-based',
    category: type.category,
    referenceStandard: ['NFPA 25', 'ISO 8528', 'ASHRAE 180', 'IEC 60076', 'ISO 3691'][typeIdx]!,
    permitRequired: type.permitRequired,
    evidenceRequired: type.photoEvidenceOnFailure,
    assetCode: s.asset[0],
    assetName: s.asset[1],
    location: `${s.site} - ${s.asset[2]}`,
    assignedTo: s.inspector,
    assignedTeam: s.team,
    dueDate: day(s.dueOffset),
    scheduledStart: s.status === 'Draft' ? null : at(s.dueOffset, start),
    scheduledEnd: s.status === 'Draft' ? null : at(s.dueOffset, end),
    startedAt: started ? at(s.dueOffset, start) : null,
    completedAt: completed ? at(s.dueOffset, end) : null,
    findingsCount: s.findings,
    checklistCode: chk.checklistCode,
    checklistName: chk.templateName,
    responses: responsesFor(chk.checklistCode, s.answers),
    signOff: signOff(completed ? (s.dueOffset < -5 ? 'done' : 'review') : 'pending', s.inspector, s.dueOffset)
  };
}), []);

const inspByCode = new Map(INSPECTIONS.map((i) => [i.inspectionCode, i]));
const insCode = (seq: number) => `INS-${YEAR}-${String(seq).padStart(4, '0')}`;

// ===== Findings =====
interface FindingSeed {
  seq: number;
  ins: number;
  task: string;
  title: string;
  severity: string;
  step: 'Open' | 'Action' | 'Verify' | 'Closed';
  overdue?: boolean;
  dueOffset: number;
  owner: string;
  recorded: string;
  acceptance: string;
  observation: string;
  action: string;
  wo: string;
  woStatus: string;
}

const STEP_STATUS = { Open: 'Open', Action: 'In Progress', Verify: 'Pending Verification', Closed: 'Closed' } as const;

const STEPS: FindingSeed['step'][] = ['Action', 'Closed', 'Verify', 'Open'];

/** One finding per inspection that failed or passed with remarks (4 in the sample dataset). */
const FINDING_SEEDS: FindingSeed[] = INSPECTION_SEEDS.filter((x) => x.findings > 0).map((x, k) => {
  const failing = x.result === 'Fail';
  const ins = INSPECTION_SEEDS.indexOf(x);
  const checklistTasks = checklistByCode.get(x.checklist)!.sections.flatMap((sec) => sec.tasks);
  const task = failing ? checklistTasks[0]! : checklistTasks[checklistTasks.length - 1]!;
  const t = taskByCode.get(task.taskCode)!;
  const wo = SAMPLE_WORK_ORDERS.find((w) => w.assetTag === x.asset[0]);
  const step = STEPS[k % STEPS.length]!;
  const reading = failing && t.responseType === 'Numeric' ? `${Math.round((t.maxValue ?? 10) * 1.25 * 10) / 10} ${t.unit}`.trim() : failing ? 'Fail' : 'Observation';
  return {
    seq: 80 + k,
    ins: ins + 1,
    task: task.taskCode,
    title: failing ? `${t.taskTitle} outside limits - ${x.asset[1]}` : `Minor wear noted - ${x.asset[1]}`,
    severity: failing ? (x.priority === 'Critical' ? 'Critical' : 'High') : 'Low',
    step,
    overdue: k === 0,
    dueOffset: step === 'Closed' ? x.dueOffset + 6 : k === 0 ? -2 : 3 + k * 5,
    owner: x.inspector,
    recorded: reading,
    acceptance: failing && t.responseType === 'Numeric' ? `${t.minValue ?? 0} to ${t.maxValue} ${t.unit}`.trim() : 'Pass',
    observation: failing ? `${t.taskTitle} did not meet the acceptance criteria on ${x.asset[0]} (${x.asset[2]}).` : `Minor wear observed on ${x.asset[0]}; no immediate action needed.`,
    action: failing ? `Investigate and correct, then re-inspect ${x.asset[1]}.` : 'Monitor and re-check at the next scheduled inspection.',
    wo: wo && step !== 'Open' ? wo.code : '',
    woStatus: wo && step !== 'Open' ? wo.status : ''
  };
});

export const INSPECTION_FINDINGS: InspectionFinding[] = mockOnly(() => FINDING_SEEDS.map((f) => {
  const ins = inspByCode.get(insCode(f.ins))!;
  const task = taskByCode.get(f.task)!;
  const raised = ins.completedAt ?? ins.startedAt ?? at(-1);
  const status = f.overdue ? 'Overdue' : STEP_STATUS[f.step];
  const activity = [{ at: raised, by: ins.assignedTo, text: `Finding raised from ${ins.inspectionCode} (${task.taskCode}).` }];
  if (f.step !== 'Open') activity.push({ at: at(Math.min(-1, f.dueOffset - 6), '11:20'), by: f.owner, text: `Corrective action started${f.wo ? `, work order ${f.wo} raised` : ''}.` });
  if (f.step === 'Verify' || f.step === 'Closed') activity.push({ at: at(Math.min(-1, f.dueOffset - 2), '15:45'), by: f.owner, text: 'Submitted for verification.' });
  if (f.step === 'Closed') activity.push({ at: at(f.dueOffset, '10:30'), by: PLANNER, text: 'Verified and closed.' });
  return {
    ...audit(`fnd-${f.seq}`, status, 30, ins.assignedTo, 1),
    createdAt: raised,
    findingCode: `FND-${YEAR}-${String(f.seq).padStart(4, '0')}`,
    title: f.title,
    inspectionCode: ins.inspectionCode,
    assetCode: ins.assetCode,
    assetName: ins.assetName,
    sourceTask: task.taskTitle,
    severity: f.severity,
    owner: f.owner,
    dueDate: day(f.dueOffset),
    recordedValue: f.recorded,
    acceptance: f.acceptance,
    observation: f.observation,
    evidence: [photo(f.title)],
    correctiveAction: f.action,
    assignedTo: f.owner,
    workOrder: f.wo,
    workOrderStatus: f.woStatus,
    workflowStep: f.step,
    activity,
    inspectorName: ins.assignedTo,
    inspectorRole: 'Inspector',
    inspectorSignedAt: f.step === 'Open' ? null : at(Math.min(-1, f.dueOffset - 2), '15:45'),
    verifierName: f.step === 'Closed' ? PLANNER : '',
    verifierRole: f.step === 'Closed' ? 'Maintenance Manager' : '',
    verifierSignedAt: f.step === 'Closed' ? at(f.dueOffset, '10:30') : null,
    stampName: f.step === 'Closed' ? 'Facilities Management' : '',
    stampedAt: f.step === 'Closed' ? at(f.dueOffset, '10:35') : null,
    signRemarks: f.step === 'Closed' ? 'Corrective action verified and closed. Finding resolved as per procedure.' : ''
  };
}), []);

// ===== Calibration instruments =====
type InstrumentSeed = [code: string, name: string, serial: string, location: string, range: string, unit: string, tolerance: string, months: number, provider: string, providerType: string, assignedTo: string, lastOffset: number, result: string, ref: number[]];

const INSTRUMENT_SEEDS: InstrumentSeed[] = [
  ['PG-001', 'Digital Pressure Gauge', 'WK-PG-22814', 'Riverside Plant - Utility Block', '0 - 16', 'bar', '±0.05 bar', 12, 'Apex Calibration Lab', 'Service Provider', SAFETY, -300, 'Pass', [0, 4, 8, 12, 16]],
  ['MM-002', 'True RMS Multimeter Fluke 87V', 'FL-87V-55102', 'Riverside Plant - Electrical Room', '0 - 1000', 'V', '±0.5 %', 12, 'Apex Calibration Lab', 'Service Provider', TECH, -350, 'Pass', [10, 100, 230, 400, 750]],
  ['TC-003', 'Thermal Imaging Camera FLIR E8', 'FLIR-E8-90311', 'Riverside Plant - Tool Store', '-20 - 250', '°C', '±2 °C', 12, 'Summit Test Services', 'Service Provider', PLANNER, -100, 'Pass', [0, 50, 100, 150]],
  ['VA-004', 'Vibration Analyser SKF Microlog', 'SKF-CMXA-4471', 'Riverside Plant - Plant Room', '0 - 50', 'mm/s', '±5 %', 6, 'In-house Reliability Lab', 'In-house', FACILITIES, -200, 'Pass', [1, 5, 10, 25]],
  ['IR-005', 'Insulation Resistance Tester Megger MIT525', 'MEG-525-1180', 'Tech Park Office - Server Room', '0 - 10000', 'MΩ', '±5 %', 12, 'Apex Calibration Lab', 'Service Provider', PLANNER, -380, 'Pass', [10, 100, 1000, 5000]],
  ['BA-006', 'Battery Impedance Analyser', 'HIO-BT3554-772', 'Tech Park Office - Server Room', '0 - 3000', 'mΩ', '±1 %', 12, 'In-house Reliability Lab', 'In-house', PLANNER, -90, 'Fail', [1, 10, 100]],
  ['TP-007', 'Reference Temperature Probe', 'TP-PT100-3309', 'Riverside Plant - Roof', '-50 - 200', '°C', '±0.3 °C', 6, 'In-house Reliability Lab', 'In-house', FACILITIES, -40, 'Pass', [0, 25, 100]]
];

function addMonths(offsetDays: number, months: number): number {
  const d = new Date();
  d.setDate(d.getDate() + offsetDays);
  const target = new Date(d);
  target.setMonth(target.getMonth() + months);
  return Math.round((target.getTime() - Date.now()) / 86400000);
}

const CAL_META: Record<string, [category: string, manufacturer: string, model: string, department: string, asset: string]> = {
  'PG-001': ['Pressure', 'WIKA', 'CPG1500', 'Maintenance', 'TL-0001'],
  'MM-002': ['Electrical', 'Fluke', '87V', 'Maintenance', 'TL-0002'],
  'TC-003': ['Temperature', 'FLIR', 'E8', 'Reliability', 'TL-0003'],
  'VA-004': ['Vibration', 'SKF', 'Microlog CMXA', 'Reliability', 'TL-0004'],
  'IR-005': ['Electrical', 'Megger', 'MIT525', 'Maintenance', 'TL-0005'],
  'BA-006': ['Electrical', 'Hioki', 'BT3554', 'IT', 'TL-0006'],
  'TP-007': ['Temperature', 'Fluke', 'PT100', 'Reliability', 'TL-0007']
};

export const CALIBRATION_INSTRUMENTS: CalibrationInstrument[] = mockOnly(() => INSTRUMENT_SEEDS.map(
  ([code, name, serial, location, range, unit, tolerance, months, provider, providerType, assignedTo, lastOffset, result, refs], i) => {
    const nextOffset = addMonths(lastOffset, months);
    const status = code === 'TP-007' ? 'Under Calibration' : result === 'Fail' ? 'Out of Tolerance' : nextOffset < 0 ? 'Overdue' : nextOffset <= 30 ? 'Due Soon' : 'Valid';
    const meta = CAL_META[code] ?? ['General', '', '', '', ''];
    const cert = `CAL-${YEAR}-${String(310 + i * 7).padStart(4, '0')}`;
    const drift = (r: number, k: number) => Math.round((r + (r || 1) * 0.004 * (k % 2 ? 1 : -1)) * 1000) / 1000;
    return {
      ...audit(`cal-${i + 1}`, status, 400, PLANNER, -lastOffset),
      instrumentCode: code,
      instrumentName: name,
      category: meta[0],
      manufacturer: meta[1],
      model: meta[2],
      department: meta[3],
      linkedAsset: meta[4],
      serialNumber: serial,
      location,
      range: `${range} ${unit}`,
      unit,
      tolerance,
      intervalMonths: months,
      provider,
      providerType,
      assignedTo,
      lastCalibration: day(lastOffset),
      nextDue: day(nextOffset),
      certificate: cert,
      lastResult: result,
      results: refs.map((r, k) => {
        const failed = result === 'Fail' && k === refs.length - 1;
        return { reference: r, asFound: failed ? Math.round(r * 1.034 * 100) / 100 : drift(r, k), asLeft: failed ? Math.round(r * 1.021 * 100) / 100 : r, result: failed ? 'Fail' : 'Pass' };
      }),
      referenceStandard: providerType === 'In-house' ? 'Fluke 5522A Multi-product Calibrator' : 'Accredited lab reference set (ISO/IEC 17025)',
      referenceCertificate: providerType === 'In-house' ? `REF-${YEAR - 1}-0088` : `ENAS-CL-${1040 + i}`,
      validAtCalibration: true,
      history: [
        { date: day(lastOffset), result, certificate: cert, performedBy: providerType === 'In-house' ? FACILITIES : provider },
        { date: day(lastOffset - months * 30), result: 'Pass', certificate: `CAL-${YEAR - 1}-${String(280 + i * 7).padStart(4, '0')}`, performedBy: providerType === 'In-house' ? FACILITIES : provider }
      ]
    };
  }
), []);

// ===== Signatures & stamps =====
function signatureSvg(name: string): string {
  const svg =
    `<svg xmlns="http://www.w3.org/2000/svg" width="320" height="110" viewBox="0 0 320 110">` +
    `<text x="16" y="70" font-family="'Brush Script MT','Segoe Script',cursive" font-size="44" fill="#1e3a8a">${name}</text>` +
    `<path d="M18 84 C 90 96, 180 74, 300 86" stroke="#1e3a8a" stroke-width="2" fill="none"/></svg>`;
  return `data:image/svg+xml;utf8,${encodeURIComponent(svg)}`;
}

type SignatureSeed = [code: string, kind: string, user: string, name: string, role: string, department: string, authorizedRole: string, stamp: string, active: boolean];

const SIGNATURE_SEEDS: SignatureSeed[] = [
  ['SIG-001', 'Signature', PLANNER, PLANNER, 'Maintenance Planner', 'Maintenance', 'Supervisor', 'STP-001', true],
  ['SIG-002', 'Signature', SAFETY, SAFETY, 'Fire Safety Officer', 'Safety', 'Inspector', 'STP-002', true],
  ['SIG-003', 'Signature', FACILITIES, FACILITIES, 'HVAC Engineer', 'Facilities', 'Inspector', '', true],
  ['SIG-004', 'Signature', QUALITY, QUALITY, 'Quality Manager', 'Quality', 'Quality Approver', 'STP-001', true],
  ['SIG-005', 'Signature', TECH, TECH, 'Electrical Technician', 'Maintenance', 'Inspector', '', false],
  ['STP-001', 'Stamp', '', 'Purple IQ Engineering - Approved', 'Company Stamp', 'Maintenance', 'Supervisor', '', true],
  ['STP-002', 'Stamp', '', 'Purple IQ EHS - Fire Safety', 'Department Stamp', 'Safety', 'Inspector', '', true]
];

export const SIGNATURES_AND_STAMPS: SignatureAndStamp[] = SIGNATURE_SEEDS.map(([code, kind, user, name, role, department, authorizedRole, stamp, active], i) => ({
  ...audit(`sig-${i + 1}`, active ? 'Active' : 'Inactive', 190 - i * 5, PLANNER, 20 + i),
  signatureCode: code,
  kind,
  user,
  signatureName: name,
  role,
  department,
  authorizedRole,
  signatureImage: kind === 'Signature' ? signatureSvg(name.split(' ')[0]! + ' ' + name.split(' ').slice(-1)[0]!.charAt(0) + '.') : '',
  stampImage: '',
  assignedStampCode: stamp,
  effectiveDate: day(-180 + i * 5),
  expiryDate: active ? day(185 + i * 30) : day(-10),
  signaturePosition: 'Bottom right',
  stampPosition: 'Bottom left',
  includeSignerNameDate: true,
  requirePasswordConfirmationBeforeSigning: authorizedRole !== 'Inspector',
  isActive: active
}));

// ===== Notification templates =====
type NotifSeed = [code: string, name: string, event: string, channels: string[], subject: string, body: string, recipients: string[], cc: string[], button: string, timing: string, active: boolean];

const NOTIF_SEEDS: NotifSeed[] = [
  ['NT-001', 'Inspection Assigned', 'Inspection assigned', ['Email', 'In-app', 'Push'], 'New inspection assigned: {{inspection_id}} - {{inspection_title}}',
    'Hello {{inspector_name}},\n\nYou have been assigned inspection {{inspection_id}} for {{asset_name}} at {{location}}.\nPlease complete it by {{due_date}}.\n\nOpen the inspection: {{inspection_url}}', ['Assigned inspector'], ['Supervisor'], 'Open inspection', 'Send immediately on assignment', true],
  ['NT-002', 'Upcoming Inspection Reminder', 'Upcoming inspection reminder', ['Email', 'Push'], 'Reminder: {{inspection_id}} is due on {{due_date}}',
    'Hi {{inspector_name}},\n\nThis is a reminder that {{inspection_title}} ({{inspection_id}}) for {{asset_name}} is due on {{due_date}}.\n\n{{inspection_url}}', ['Assigned inspector'], [], 'View details', '1 day before due date', true],
  ['NT-003', 'Inspection Overdue Escalation', 'Inspection overdue', ['Email', 'In-app'], 'OVERDUE: {{inspection_id}} - {{asset_name}}',
    'Inspection {{inspection_id}} ({{inspection_title}}) at {{location}} was due on {{due_date}} and has not been completed.\nAssigned to: {{inspector_name}}.\n\n{{inspection_url}}', ['Assigned inspector', 'Supervisor'], ['Site manager'], 'Review now', '1 day after due date', true],
  ['NT-004', 'Critical Finding Alert', 'Critical finding raised', ['Email', 'In-app', 'Push'], 'Critical finding on {{asset_name}} ({{inspection_id}})',
    'A critical finding was raised by {{inspector_name}} during {{inspection_id}} on {{asset_name}} at {{location}}.\nImmediate corrective action is required.\n\n{{inspection_url}}', ['Supervisor', 'Asset owner'], ['Quality team', 'Site manager'], 'Open finding', 'Send immediately', true],
  ['NT-005', 'Corrective Action Due', 'Corrective action due', ['Email'], 'Corrective action due {{due_date}} - {{asset_name}}',
    'The corrective action raised from {{inspection_id}} for {{asset_name}} is due on {{due_date}}.\n\n{{inspection_url}}', ['Asset owner'], ['Supervisor'], 'View action', '3 days before due date', true],
  ['NT-006', 'Inspection Completed Summary', 'Inspection completed', ['Email', 'In-app'], 'Completed: {{inspection_id}} - {{inspection_title}}',
    '{{inspector_name}} completed {{inspection_title}} ({{inspection_id}}) on {{asset_name}} at {{location}}.\nThe report is ready for review.\n\n{{inspection_url}}', ['Supervisor', 'Approver'], [], 'Review report', 'Send immediately', false]
];

export const NOTIFICATION_TEMPLATES: NotificationTemplate[] = NOTIF_SEEDS.map(([code, name, event, channels, subject, body, recipients, cc, button, timing, active], i) => ({
  ...audit(`nt-${i + 1}`, active ? 'Active' : 'Draft', 150 - i * 6, QUALITY, 8 + i * 2),
  templateCode: code,
  templateName: name,
  event,
  channels,
  subject,
  messageBody: body,
  recipients,
  ccRecipients: cc,
  buttonLabel: button,
  timing,
  respectUserLocale: true,
  preventDuplicates: true,
  isActive: active
}));

// ===== Report templates =====
const REPORT_SECTIONS = [
  'Header & Branding',
  'Inspection Summary',
  'Asset Details',
  'Checklist Results',
  'Findings & Corrective Actions',
  'Evidence Gallery',
  'Signatures & Stamp',
  'Footer & Page Numbers'
];

type ReportSeed = [code: string, title: string, typeIdx: number, format: string, size: string, orientation: string, color: string, version: string, status: string, photos: boolean];

const REPORT_SEEDS: ReportSeed[] = [
  ['RT-001', 'Fire Safety Inspection Report', 0, 'PDF', 'A4', 'Portrait', '#DC2626', '2.0', 'Published', true],
  ['RT-002', 'Generator Condition Report', 1, 'PDF', 'A4', 'Portrait', '#6D28D9', '1.0', 'Published', true],
  ['RT-003', 'Electrical Statutory Inspection Certificate', 3, 'PDF', 'A4', 'Portrait', '#0F766E', '1.0', 'Published', false],
  ['RT-004', 'HVAC Preventive Inspection Report', 2, 'DOCX', 'A4', 'Landscape', '#2563EB', '1.1', 'Draft', true]
];

export const REPORT_TEMPLATES: ReportTemplate[] = REPORT_SEEDS.map(([code, title, typeIdx, format, size, orientation, color, version, status, photos], i) => ({
  ...audit(`rt-${i + 1}`, status, 140 - i * 15, QUALITY, 5 + i * 3),
  reportTemplateCode: code,
  reportTitle: title,
  inspectionTypeName: INSPECTION_TYPES[typeIdx]!.inspectionTypeName,
  format,
  pageSize: size,
  orientation,
  language: 'English',
  accentColor: color,
  versionLabel: version,
  reportNumberFormat: 'INSR-{YYYY}-{SEQ}',
  sections: REPORT_SECTIONS.map((name, k) => ({ name, enabled: photos || name !== 'Evidence Gallery', order: k + 1 })),
  includePassedItems: true,
  includePhotos: photos,
  showAcceptanceCriteria: true,
  showFindingStatus: true,
  includeSignatures: true,
  includeInternalNotes: false,
  isActive: true
}));

// ===== Numbering sequences =====
type SeqSeed = [code: string, name: string, type: string, prefix: string, digits: number, running: number, reset: string, scope: string, active: boolean, records: [string, string][]];

const SEQ_SEEDS: SeqSeed[] = [
  ['NS-001', 'Inspection Number', 'Inspection', 'INS', 4, INSPECTIONS.length + 1, 'Annually', 'Tenant-wide', true, INSPECTIONS.slice().sort((a, b) => b.inspectionCode.localeCompare(a.inspectionCode)).slice(0, 5).map((i) => [i.inspectionCode, i.title])],
  ['NS-002', 'Inspection Plan Number', 'Plan', 'PLN', 3, INSPECTION_PLANS.length + 1, 'Never', 'Tenant-wide', true, INSPECTION_PLANS.slice().reverse().slice(0, 4).map((p) => [p.planCode, p.planName])],
  ['NS-003', 'Finding Number', 'Finding', 'FND', 4, INSPECTION_FINDINGS.length + 1, 'Annually', 'Tenant-wide', true, INSPECTION_FINDINGS.slice().sort((a, b) => b.findingCode.localeCompare(a.findingCode)).slice(0, 5).map((f) => [f.findingCode, f.title])],
  ['NS-004', 'Inspection Report Number', 'Report', 'INSR', 4, INSPECTIONS.filter((x) => x.status === 'Completed').length + 1, 'Annually', 'Tenant-wide', true, INSPECTIONS.filter((x) => x.status === 'Completed').slice(0, 2).map((x, k) => [`INSR-${YEAR}-${String(INSPECTIONS.filter((y) => y.status === 'Completed').length - k).padStart(4, '0')}`, x.title])],
  ['NS-005', 'Calibration Certificate Number', 'Calibration', 'CAL', 4, 353, 'Annually', 'Site-wide', false, [[`CAL-${YEAR}-0352`, 'Battery Impedance Analyser']]]
];

export const NUMBERING_SEQUENCES: NumberingSequence[] = SEQ_SEEDS.map(([code, name, type, prefix, digits, running, reset, scope, active, records], i) => {
  const yearFormat = reset === 'Never' ? '' : 'YYYY';
  const format = yearFormat ? `${prefix}-{YYYY}-{SEQ}` : `${prefix}-{SEQ}`;
  const allocations = records.map(([reference, record], k) => ({ reference, record, allocatedAt: at(-(k * 3 + 1), '10:00'), state: k === 3 && type === 'Inspection' ? 'Cancelled' : 'Created' }));
  return {
    ...audit(`ns-${i + 1}`, active ? 'Active' : 'Inactive', 300, PLANNER, 1),
    sequenceCode: code,
    sequenceName: name,
    numberType: type,
    prefix,
    separator: '-',
    yearFormat,
    sequenceDigits: digits,
    startingNumber: 1,
    runningNumber: running,
    resetFrequency: reset,
    scope,
    timezone: 'Asia/Kolkata',
    format,
    generateOnFinalCreation: true,
    doNotReuse: true,
    allowManualOverride: type === 'Calibration',
    lastAllocated: allocations[0]?.reference ?? '',
    assignedThisYear: running - 1,
    allocations,
    isActive: active
  };
});

// ===== Working calendars =====
const WEEK = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

function week(workingDays: string[], start: string, end: string): WorkingDay[] {
  return WEEK.map((d) => ({ day: d, working: workingDays.includes(d), start: workingDays.includes(d) ? start : '', end: workingDays.includes(d) ? end : '' }));
}

const NATIONAL_HOLIDAYS: [string, string][] = [
  [`${YEAR + 1}-01-01`, "New Year's Day"],
  [`${YEAR + 1}-01-26`, 'Republic Day'],
  [`${YEAR}-12-25`, 'Christmas Day']
];

const PLANT_HOLIDAYS: [string, string, string][] = [
  [`${YEAR}-01-01`, "New Year's Day", 'Public'],
  [`${YEAR}-01-26`, 'Republic Day', 'National'],
  [`${YEAR}-05-01`, 'Founders Day', 'Company'],
  [`${YEAR}-08-15`, 'Independence Day', 'National'],
  [`${YEAR}-10-02`, 'Gandhi Jayanti', 'National'],
  [`${YEAR}-12-25`, 'Christmas Day', 'Public']
];

const [SITE_PLANT, SITE_WAREHOUSE, SITE_OFFICE] = ['Riverside Plant', 'Central Warehouse', 'Tech Park Office'];

export const WORKING_CALENDARS: WorkingCalendar[] = [
  {
    ...audit('cal-ho', 'Active', 260, PLANNER, 6),
    calendarCode: 'CAL-001',
    calendarName: 'Riverside Plant Standard Calendar',
    siteName: SITE_PLANT,
    timezone: 'Asia/Kolkata',
    effectiveFrom: `${YEAR}-01-01`,
    workingWeek: week(['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'], '08:00', '17:00'),
    breakPeriod: '13:00 - 14:00',
    exceptions: [
      ...PLANT_HOLIDAYS.map(([date, description, category]) => ({ date, description, duration: 'Full day', type: 'Holiday', category })),
      { date: day(10), description: 'Fire drill - inspections paused', duration: '09:00 - 11:00', type: 'Site exception' },
      { date: day(4), description: 'Saturday shutdown inspections', duration: 'Full day', type: 'Working override' }
    ],
    nonWorkingDayRule: 'Move to next working day',
    dueDateCalculation: 'Working days',
    slaCalendar: 'Standard SLA',
    skipHolidays: true,
    respectInspectorShift: true,
    allowManualOverride: true,
    assignedPlans: 4,
    assignedInspectors: 5,
    assignedSites: 1,
    appliesTo: 'All Inspections',
    isActive: true
  },
  {
    ...audit('cal-dc', 'Active', 240, PLANNER, 15),
    calendarCode: 'CAL-002',
    calendarName: 'Tech Park Service Desk 24x7 Calendar',
    siteName: SITE_OFFICE,
    timezone: 'Asia/Kolkata',
    effectiveFrom: `${YEAR}-01-01`,
    workingWeek: week(WEEK, '00:00', '23:59'),
    breakPeriod: '',
    exceptions: [{ date: day(14), description: 'Planned UPS maintenance window', duration: '22:00 - 04:00', type: 'Site exception' }],
    nonWorkingDayRule: 'Keep date',
    dueDateCalculation: 'Calendar days',
    slaCalendar: 'Critical 24x7 SLA',
    skipHolidays: false,
    respectInspectorShift: true,
    allowManualOverride: false,
    assignedPlans: 2,
    assignedInspectors: 2,
    assignedSites: 1,
    isActive: true
  },
  {
    ...audit('cal-wh', 'Active', 200, LOGISTICS, 30),
    calendarCode: 'CAL-003',
    calendarName: 'Central Warehouse Shift Calendar',
    siteName: SITE_WAREHOUSE,
    timezone: 'Asia/Kolkata',
    effectiveFrom: `${YEAR}-03-01`,
    workingWeek: week(['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'], '06:00', '22:00'),
    breakPeriod: '12:30 - 13:00',
    exceptions: NATIONAL_HOLIDAYS.map(([date, description]) => ({ date, description, duration: 'Full day', type: 'Holiday', category: 'National' })),
    nonWorkingDayRule: 'Move to previous working day',
    dueDateCalculation: 'Working days',
    slaCalendar: 'Standard SLA',
    skipHolidays: true,
    respectInspectorShift: true,
    allowManualOverride: true,
    assignedPlans: 1,
    assignedInspectors: 1,
    assignedSites: 1,
    isActive: true
  }
];

/** Seed rows by API resource path. */
export const INSPECTION_SEED: Record<string, InspectionAudit[]> = mockOnly(() => ({
  'inspection-types': INSPECTION_TYPES,
  'task-categories': TASK_CATEGORIES,
  'inspection-tasks': INSPECTION_TASKS,
  checklists: CHECKLISTS,
  'inspection-plans': INSPECTION_PLANS,
  inspections: INSPECTIONS,
  'inspection-findings': INSPECTION_FINDINGS,
  'calibration-instruments': CALIBRATION_INSTRUMENTS,
  'signatures-and-stamps': SIGNATURES_AND_STAMPS,
  'notification-templates': NOTIFICATION_TEMPLATES,
  'report-templates': REPORT_TEMPLATES,
  'numbering-sequences': NUMBERING_SEQUENCES,
  'holiday-and-working-calendars': WORKING_CALENDARS
}) as Record<string, InspectionAudit[]>, {});
