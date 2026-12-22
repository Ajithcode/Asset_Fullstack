/**
 * Demo data for the Maintenance module, built from the shared sample dataset (shared-ui: sample-data.ts) so the work
 * order counts match the dashboards. In api mode (environment.dataMode) every list here is empty.
 * Work orders = SAMPLE_WORK_ORDERS one for one; PM schedules, service requests and predictive alerts are derived from the
 * same assets and work orders so every code they reference exists.
 */
import { SAMPLE_WORK_ORDERS, SampleWorkOrder, mockOnly, sampleAssetByTag, sampleDay } from 'shared-ui';
import { CatalogAsset, findCatalogAsset } from './asset-catalog';
import {
  PredictiveAnomaly, PredictiveMaintenance, PreventiveMaintenance, ServiceRequest, WorkOrder, WorkOrderHistoryEntry, WorkOrderLabour,
  WorkOrderPart, WorkOrderTask
} from './maintenance.models';

const CLIENT = { clientId: 'CLT-DEMO', tenantId: 'TENANT-DEMO' };
const PLANNER = 'Isha Verma';
const YEAR = (iso: string) => iso.slice(0, 4);
const DAY = 86_400_000;

/** ISO date-time for a 'YYYY-MM-DD' day at hh:mm local time. */
function atDay(iso: string, hh = 9, mm = 0): string {
  const d = new Date(`${iso}T00:00:00`);
  d.setHours(hh, mm, 0, 0);
  return d.toISOString();
}

/** Days from today to a 'YYYY-MM-DD' date. */
function offsetOf(iso: string): number {
  const t = new Date(`${sampleDay(0)}T00:00:00`).getTime();
  return Math.round((new Date(`${iso}T00:00:00`).getTime() - t) / DAY);
}

const addDays = (iso: string, n: number) => sampleDay(offsetOf(iso) + n);
const earlier = (a: string, b: string) => (a < b ? a : b);

function asset(tag: string): CatalogAsset {
  const a = findCatalogAsset(tag);
  if (!a) throw new Error(`Unknown sample asset ${tag}`);
  return a;
}

const audit = (createdDay: string, createdBy: string, updatedDay = createdDay) => ({
  createdBy,
  createdAt: atDay(createdDay, 9, 15),
  updatedBy: createdBy,
  updatedAt: atDay(earlier(updatedDay, sampleDay(0)), 16, 40),
  isDeleted: false,
  ...CLIENT
});

// ---------------------------------------------------------------- reference lists

export const TEAM_OF: Record<string, string> = {
  'Rohan Desai': 'Mechanical Team',
  'Isha Verma': 'Maintenance Planning',
  'Kabir Shah': 'Facilities Team'
};
const RATE_OF: Record<string, number> = { 'Mechanical Team': 550, 'Maintenance Planning': 600, 'Facilities Team': 480 };

const PARTS_BY_TYPE: Record<string, WorkOrderPart[]> = {
  Generator: [{ partNumber: 'FLT-OIL-250', partName: 'Oil filter', quantity: 1, unitCost: 3100 }, { partNumber: 'LUBE-15W40-20L', partName: 'Engine oil 15W-40 (20 L)', quantity: 1, unitCost: 7800 }],
  Chiller: [{ partNumber: 'REF-R134A', partName: 'Refrigerant R-134a (kg)', quantity: 3, unitCost: 3400 }],
  AHU: [{ partNumber: 'FLT-G4-592', partName: 'G4 panel filter 592x592', quantity: 4, unitCost: 1800 }, { partNumber: 'BELT-SPA-1250', partName: 'V-belt SPA 1250', quantity: 2, unitCost: 1500 }],
  UPS: [{ partNumber: 'BAT-12V-9AH', partName: 'VRLA battery 12V 9Ah', quantity: 4, unitCost: 4500 }],
  Forklift: [{ partNumber: 'HYD-OIL-46-5L', partName: 'Hydraulic oil ISO 46 (5 L)', quantity: 1, unitCost: 2800 }],
  'Pallet Jack': [{ partNumber: 'HYD-OIL-46-5L', partName: 'Hydraulic oil ISO 46 (5 L)', quantity: 1, unitCost: 2800 }],
  Trolley: [{ partNumber: 'WHL-PU-150', partName: 'Polyurethane wheel 150 mm', quantity: 2, unitCost: 950 }],
  'Fire Pump': [{ partNumber: 'PKG-GLAND-150', partName: 'Gland packing set', quantity: 1, unitCost: 5300 }],
  'Fire Alarm Panel': [{ partNumber: 'BAT-12V-7AH', partName: 'Panel battery 12V 7Ah', quantity: 2, unitCost: 1400 }],
  'Air Conditioner': [{ partNumber: 'FLT-AC-140', partName: 'AC air filter', quantity: 2, unitCost: 1500 }],
  Transformer: [{ partNumber: 'SIL-GEL-1KG', partName: 'Silica gel breather refill (1 kg)', quantity: 1, unitCost: 2300 }],
  'CCTV Camera': [{ partNumber: 'PSU-12V-2A', partName: 'Camera power adapter 12V 2A', quantity: 1, unitCost: 650 }],
  'Solar Panel': [{ partNumber: 'CLN-KIT-01', partName: 'Panel cleaning kit', quantity: 1, unitCost: 1800 }],
  Laptop: [{ partNumber: 'SSD-512-NVME', partName: 'SSD 512 GB NVMe', quantity: 1, unitCost: 6900 }]
};

const TASKS_BY_KIND: Record<string, string[]> = {
  Preventive: ['Isolate equipment and apply LOTO', 'Inspect and clean components', 'Check fluid levels and filters', 'Run functional test and record readings'],
  Corrective: ['Diagnose fault and confirm root cause', 'Replace or repair failed component', 'Test and return to service'],
  Predictive: ['Review sensor trend and alarm history', 'Inspect component flagged by the model', 'Carry out corrective action', 'Verify readings are back within limits']
};

const priorityOf = (p: string) => (p === 'Critical' ? 'High' : p);
const planName = (a: CatalogAsset) => `${a.type} Preventive Service`;

// ---------------------------------------------------------------- work orders (= SAMPLE_WORK_ORDERS)

const FREQ_OF = (months: number) => (months <= 1 ? 'Monthly' : months <= 3 ? 'Quarterly' : months <= 6 ? 'Bi-Annual' : 'Yearly');

function samples(): SampleWorkOrder[] {
  return mockOnly(() => SAMPLE_WORK_ORDERS, [] as SampleWorkOrder[]);
}

const preventiveTags = (): string[] => [...new Set(samples().filter((w) => w.kind === 'Preventive').map((w) => w.assetTag))];

// ---------------------------------------------------------------- preventive maintenance

function buildPreventive(): PreventiveMaintenance[] {
  return preventiveTags().map((tag, i) => {
    const a = asset(tag);
    const sa = sampleAssetByTag(tag)!;
    const frequency = FREQ_OF(sa.every[1].startsWith('Month') ? sa.every[0] : sa.every[0] * 12);
    const tech = ['Rohan Desai', 'Isha Verma', 'Kabir Shah'][sa.id % 3];
    const created = sampleDay(-330 + i * 7);
    return {
      id: `pm-${String(i + 1).padStart(4, '0')}`,
      pmScheduleId: `PM-${YEAR(created)}-${String(i + 1).padStart(3, '0')}`,
      scheduleName: planName(a),
      assetId: a.tag,
      assetName: a.name,
      assetType: a.type,
      location: a.site,
      frequency,
      triggerType: 'Time Based',
      lastMaintenanceDate: sa.lastService,
      nextDueDate: sa.nextService || null,
      autoCreateWorkOrder: true,
      priority: priorityOf(sa.criticality),
      assignedTo: tech,
      estimatedHours: 3,
      description: `${frequency} preventive service of ${a.name} at ${a.site}.`,
      checklist: TASKS_BY_KIND['Preventive']!,
      status: 'Active',
      ...audit(created, PLANNER, sa.lastService)
    } as PreventiveMaintenance;
  });
}

export const PREVENTIVE_SEED: PreventiveMaintenance[] = buildPreventive();

function pmCodeOf(tag: string): string | null {
  return PREVENTIVE_SEED.find((p) => p.assetId === tag)?.pmScheduleId ?? null;
}

// ---------------------------------------------------------------- work orders

function buildWorkOrder(s: SampleWorkOrder, i: number): WorkOrder {
  const a = asset(s.assetTag);
  const tech = s.assignee;
  const team = TEAM_OF[tech] ?? null;
  const done = s.status === 'Completed';
  const started = done || s.status === 'In Progress' || s.status === 'On Hold';
  const source = s.kind === 'Preventive' ? 'PM Schedule' : s.kind === 'Predictive' ? 'Predictive Alert' : 'Service Request';
  const titles = TASKS_BY_KIND[s.kind]!;
  const doneCount = done ? titles.length : s.status === 'In Progress' ? Math.ceil(titles.length / 2) : s.status === 'On Hold' ? 1 : 0;
  const endDay = s.completed ?? s.due;
  const stamp = earlier(endDay, sampleDay(0));
  const tasks: WorkOrderTask[] = titles.map((title, k) => ({
    title, assignedTo: tech, isDone: k < doneCount, completedAt: k < doneCount ? atDay(stamp, 10 + k, 0) : null
  }));
  const hours = s.kind === 'Corrective' ? 4 : 3;
  const parts: WorkOrderPart[] = started ? (PARTS_BY_TYPE[a.type] ?? []).map((p) => ({ ...p })) : [];
  const labour: WorkOrderLabour[] = started ? [{ technician: tech, role: 'Technician', hours: done ? hours : Math.round(hours / 2), hourlyRate: RATE_OF[team ?? ''] ?? 500 }] : [];
  const history: WorkOrderHistoryEntry[] = [
    { at: atDay(s.created, 9, 15), by: source === 'PM Schedule' ? 'System' : PLANNER, action: 'Created', details: `Raised from ${source}` },
    { at: atDay(s.created, 11, 30), by: PLANNER, action: 'Assigned', details: `Assigned to ${tech}` }
  ];
  if (started) history.push({ at: atDay(earlier(addDays(s.due, -1), sampleDay(0)), 8, 30), by: tech, action: 'Status changed', details: 'Scheduled → In Progress' });
  if (s.status === 'On Hold') history.push({ at: atDay(earlier(s.due, sampleDay(0)), 14, 0), by: tech, action: 'Status changed', details: 'In Progress → On Hold' });
  if (done) history.push({ at: atDay(stamp, 15, 45), by: tech, action: 'Status changed', details: 'In Progress → Completed' });
  const wo: WorkOrder = {
    id: `wo-${String(i + 1).padStart(4, '0')}`,
    workOrderId: s.code,
    assetId: a.tag,
    assetName: a.name,
    workType: s.kind,
    title: s.title,
    description: s.kind === 'Corrective' ? `Fault reported on ${a.name} (${a.tag}); diagnose and restore to service.` : `${s.kind} work on ${a.name} (${a.tag}).`,
    priority: priorityOf(s.priority),
    status: s.status,
    scheduledDate: s.due,
    assignedTechnician: tech,
    category: s.kind === 'Corrective' ? 'Breakdown' : 'Routine',
    dueDate: s.due,
    plannedStartDate: atDay(addDays(s.due, -1), 8, 0),
    plannedEndDate: atDay(s.due, 17, 0),
    actualStartDate: started ? atDay(earlier(addDays(s.due, -1), sampleDay(0)), 8, 30) : null,
    actualEndDate: done ? atDay(stamp, 15, 45) : null,
    estimatedHours: hours,
    source,
    sourceReference: source === 'PM Schedule' ? pmCodeOf(a.tag) : null,
    site: a.site,
    building: a.building,
    area: a.area,
    department: a.department,
    team,
    vendor: null,
    notes: s.status === 'On Hold' ? 'On hold: waiting for spare parts from the vendor.' : null,
    progress: done ? 100 : Math.round((doneCount / titles.length) * 100),
    tasks,
    parts,
    labour,
    additionalCost: 0,
    documents: done ? [{ name: `${s.title} - Job Sheet.pdf`, url: null, fileType: 'pdf', uploadedBy: tech, uploadedAt: atDay(stamp, 16, 0) }] : [],
    history: history.reverse(),
    partsCost: 0,
    labourCost: 0,
    totalCost: 0,
    ...audit(s.created, source === 'PM Schedule' ? 'System' : PLANNER, done ? endDay : s.due)
  };
  const base = withWorkOrderTotals(wo);
  // the shared dataset owns the headline cost: put the difference into additional cost so the total matches it
  const extra = Math.max(0, s.cost - base.partsCost - base.labourCost);
  return withWorkOrderTotals({ ...base, additionalCost: started ? extra : 0 });
}

/** Parts, labour and total cost of a work order (computed by the server in the live system). */
export function withWorkOrderTotals(w: WorkOrder): WorkOrder {
  const partsCost = (w.parts ?? []).reduce((s, p) => s + (Number(p.quantity) || 0) * (Number(p.unitCost) || 0), 0);
  const labourCost = (w.labour ?? []).reduce((s, l) => s + (Number(l.hours) || 0) * (Number(l.hourlyRate) || 0), 0);
  return { ...w, partsCost, labourCost, totalCost: partsCost + labourCost + (Number(w.additionalCost) || 0) };
}

export const WORK_ORDER_SEED: WorkOrder[] = samples().map(buildWorkOrder);

// ---------------------------------------------------------------- service requests (one per corrective work order)

export const SERVICE_REQUEST_SEED: ServiceRequest[] = samples()
  .filter((w) => w.kind === 'Corrective')
  .map((w, i) => {
    const a = asset(w.assetTag);
    const sa = sampleAssetByTag(w.assetTag)!;
    const reportedBy = sa.custodian || 'Kabir Shah';
    const requested = addDays(w.created, -1);
    const closed = w.status === 'Completed';
    const issueId = `SR-${YEAR(requested)}-${String(i + 1).padStart(3, '0')}`;
    const wo = WORK_ORDER_SEED.find((x) => x.workOrderId === w.code);
    if (wo) {
      wo.sourceReference = issueId;
      wo.history = wo.history.map((h) => (h.action === 'Created' ? { ...h, details: `Raised from Service Request ${issueId}` } : h));
    }
    return {
      id: `sr-${String(i + 1).padStart(4, '0')}`,
      issueId,
      assetId: a.tag,
      assetName: a.name,
      reportedBy,
      issueType: 'Repair Request',
      severity: priorityOf(w.priority),
      description: `${a.name} is not working as expected and needs a repair.`,
      category: 'Equipment Issue',
      location: a.site,
      requestedDate: requested,
      targetDate: w.due,
      assignedTo: w.assignee,
      workOrderId: w.code,
      resolvedDate: closed ? w.completed : null,
      resolutionNotes: closed ? 'Repaired and tested; returned to service.' : null,
      status: closed ? 'Closed' : 'In Progress',
      ...audit(requested, reportedBy, w.completed ?? requested)
    } as ServiceRequest;
  });

// ---------------------------------------------------------------- predictive maintenance (one alert per predictive work order)

const SENSOR_OF: Record<string, [sensor: string, threshold: number, reading: number, issue: string]> = {
  Generator: ['Vibration', 7.1, 8.2, 'Bearing wear'],
  Chiller: ['Current', 180, 188, 'Compressor motor overload'],
  Transformer: ['Temperature', 95, 103, 'Winding insulation overheating'],
  UPS: ['Voltage', 12.2, 11.8, 'Battery string end-of-life'],
  AHU: ['Vibration', 4.5, 5.2, 'Fan belt misalignment']
};

export const PREDICTIVE_SEED: PredictiveMaintenance[] = samples()
  .filter((w) => w.kind === 'Predictive')
  .map((w, i) => {
    const a = asset(w.assetTag);
    const sa = sampleAssetByTag(w.assetTag)!;
    const [sensor, threshold, reading, issue] = SENSOR_OF[a.type] ?? ['Temperature', 95, 101, 'Abnormal operating temperature'];
    const created = addDays(w.created, -3);
    const anomalies: PredictiveAnomaly[] = [2, 1, 0].map((ago, k) => ({
      detectedAt: atDay(addDays(sampleDay(0), -ago), 6 + k * 3, 20),
      metric: sensor,
      value: Math.round((reading - ago * 0.4) * 10) / 10,
      expected: `≤ ${threshold}`,
      severity: ago === 0 ? 'High' : 'Medium',
      note: `${sensor} above the normal range`
    }));
    const wo = WORK_ORDER_SEED.find((x) => x.workOrderId === w.code);
    if (wo) wo.sourceReference = `${a.tag} · Condition Model`;
    return {
      id: `pdm-${String(i + 1).padStart(4, '0')}`,
      assetId: a.tag,
      assetName: a.name,
      assetType: a.type,
      location: a.site,
      sensorType: sensor,
      thresholdValue: threshold,
      alertCondition: sensor === 'Voltage' ? 'Below Threshold' : 'Above Threshold',
      dataSourceDeviceId: `TAG-${String(sa.id).padStart(4, '0')}`,
      lastReading: reading,
      lastReadingAt: atDay(sampleDay(0), 8, 45),
      predictionModelOutput: null,
      modelName: 'Condition Model',
      riskLevel: 'High',
      healthScore: sa.health,
      predictedIssue: issue,
      predictedFailureDate: addDays(sampleDay(0), 9 + i * 3),
      confidence: 82 - i * 4,
      recommendedAction: `Inspect ${a.name} and correct: ${issue.toLowerCase()}`,
      actualFailureDate: null,
      workOrderId: w.code,
      anomalies,
      status: 'Work Order Raised',
      ...audit(created, 'Predictive Engine')
    } as PredictiveMaintenance;
  });
