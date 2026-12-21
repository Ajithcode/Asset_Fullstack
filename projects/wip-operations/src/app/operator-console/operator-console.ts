import { Component, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  CircleCheck,
  CircleX,
  ClipboardList,
  Factory,
  Flag,
  ListChecks,
  Minus,
  Package,
  Pause,
  Play,
  Plus,
  RotateCcw,
  ScanBarcode,
  Square,
  SquareCheck,
  TriangleAlert,
  Truck,
  User,
  X,
} from 'lucide-angular';
import { CARRIERS, DataSource, WIP_ITEMS, WipItemRef, jobRef, jobTitle, workCenterRef } from '../shared/wip-reference.data';
import { mockOnly } from 'shared-ui';

type RunStatus = 'Not Started' | 'In Progress' | 'On Hold' | 'Stage Complete';
type Tone = 'green' | 'amber' | 'red' | 'blue' | 'purple' | 'grey';
type Sheet = 'none' | 'output' | 'material' | 'issue' | 'hold';

interface StationRun {
  jobCode: string;
  stage: string;
  status: RunStatus;
  planned: number;
  good: number;
  reject: number;
  rework: number;
  tasks: boolean[];
  holdReason: string;
}

interface Material {
  code: string;
  name: string;
  batch: string;
  uom: string;
  /** Quantity already issued to the job by Inventory (0 = line-side stock, not pre-issued) */
  issued: number;
  consumed: number;
}

interface ConsoleEvent {
  id: number;
  station: string;
  time: string;
  text: string;
  source: string;
  ds: DataSource;
  tone: Tone;
}

interface ScanResult {
  code: string;
  item: WipItemRef | null;
  ok: boolean;
  message: string;
}

const WORK_CENTER = 'WC-ASM-01';
const OPERATOR = 'Ravi Menon';
const REJECT_REASONS = ['Solder bridge', 'Missing component', 'Wrong polarity', 'Lifted pad', 'Visual damage'];
const ISSUE_TYPES = ['Material shortage', 'Machine breakdown', 'Quality problem', 'Tooling issue', 'Safety concern'];
const HOLD_REASONS = ['Material shortage', 'Machine fault', 'Quality hold', 'Awaiting instructions', 'Break / shift change'];

/** Material batches for the B27 PCB batch (issued by Inventory). */
const MATERIALS: Material[] = mockOnly(() => [
  { code: 'PCB-BARE-220', name: 'Bare PCB rev C', batch: 'L-PCB-2611', uom: 'pcs', issued: 100, consumed: 62 },
  { code: 'IC-MCU-32', name: 'MCU 32-bit', batch: 'L-4471', uom: 'pcs', issued: 100, consumed: 62 },
  { code: 'CAP-0402-100N', name: 'Capacitor 100 nF', batch: 'L-C0911', uom: 'pcs', issued: 1200, consumed: 744 },
  { code: 'CON-HDR-10', name: '10-pin header', batch: 'L-H0332', uom: 'pcs', issued: 96, consumed: 62 },
  { code: 'SLD-SAC305', name: 'Solder paste SAC305', batch: 'L-SP118', uom: 'g', issued: 0, consumed: 0 },
], []);

const run = (stage: string, status: RunStatus, good: number, reject: number, rework: number, tasks: boolean[]): StationRun => ({
  jobCode: 'JO-000785', stage, status, planned: 100, good, reject, rework, tasks, holdReason: '',
});

/** Sample run state per station of WC-ASM-01 (kept in memory until the MES / WIP API is wired up). */
const RUNS: Record<string, StationRun> = {
  'ST-01 Receiving': run('STG-00 Receiving', 'Stage Complete', 100, 0, 0, [true, true, true, true, true]),
  'ST-02 Kitting': run('STG-01 Kitting', 'In Progress', 82, 0, 0, [true, true, false, false, false]),
  'ST-03 Assembly': run('STG-02 Assembly', 'In Progress', 60, 2, 0, [true, true, false, false, false]),
  'ST-04 Testing': run('STG-03 Functional Test', 'In Progress', 48, 1, 0, [true, true, false, false, false]),
  'ST-05 QC': run('STG-04 Quality Inspection', 'In Progress', 41, 1, 1, [true, true, false, false, false]),
  'ST-06 Packing': run('STG-05 Packing', 'Not Started', 0, 0, 0, [false, false, false, false, false]),
};

const EVENTS: ConsoleEvent[] = mockOnly(() => [
  { id: 7, station: 'ST-03 Assembly', time: '08:41', text: 'Output recorded: 20 good, 2 reject (Solder bridge)', source: 'Operator', ds: 'FE', tone: 'green' },
  { id: 6, station: 'ST-03 Assembly', time: '08:35', text: 'Consumed 60 pcs IC-MCU-32 · batch L-4471', source: 'Operator · Inventory', ds: 'FE', tone: 'blue' },
  { id: 5, station: 'ST-03 Assembly', time: '08:30', text: 'Output recorded: 40 good', source: 'Operator', ds: 'FE', tone: 'green' },
  { id: 4, station: 'ST-03 Assembly', time: '08:18', text: `Assembly started by ${OPERATOR}`, source: 'Operator', ds: 'FE', tone: 'purple' },
  { id: 3, station: 'ST-03 Assembly', time: '08:16', text: 'Trolley AST-0017 / JO-000785 verified', source: 'Barcode scanner', ds: 'FD', tone: 'blue' },
  { id: 2, station: 'ST-03 Assembly', time: '08:15', text: 'Trolley AST-0017 entered Assembly Station 03', source: 'BLE AoA · IoT & Tracking', ds: 'FD', tone: 'blue' },
  { id: 1, station: 'ST-03 Assembly', time: '08:05', text: 'PCBs linked to trolley AST-0017', source: 'Barcode', ds: 'FD', tone: 'blue' },
  { id: 0, station: '*', time: '07:00', text: 'Shift A handover – station ready', source: 'Operator', ds: 'FE', tone: 'grey' },
], []);

const pad = (n: number) => String(n).padStart(2, '0');
const blankRun = (): StationRun => run('—', 'Not Started', 0, 0, 0, [false, false, false, false, false]);

@Component({
  selector: 'app-operator-console',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './operator-console.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './operator-console.css', '../shared/wip-purple-theme.css'],
})
export class OperatorConsole {
  readonly icons = {
    CircleCheck, CircleX, ClipboardList, Factory, Flag, ListChecks, Minus, Package, Pause, Play, Plus, RotateCcw, ScanBarcode, Square, SquareCheck,
    TriangleAlert, Truck, User, X,
  };
  readonly operator = OPERATOR;
  readonly workCenter = workCenterRef(WORK_CENTER);
  readonly stations: string[] = this.workCenter ? this.workCenter.stations : Object.keys(RUNS);
  readonly rejectReasons = REJECT_REASONS;
  readonly issueTypes = ISSUE_TYPES;
  readonly holdReasons = HOLD_REASONS;

  readonly station = signal('ST-03 Assembly');
  readonly runs = signal<Record<string, StationRun>>(structuredClone(RUNS));
  readonly materials = signal<Material[]>(MATERIALS.map((m) => ({ ...m })));
  readonly events = signal<ConsoleEvent[]>([...EVENTS]);
  readonly sheet = signal<Sheet>('output');

  /* Record Output (pending until saved) */
  readonly draftGood = signal(0);
  readonly draftReject = signal(0);
  readonly draftRework = signal(0);
  readonly rejectReason = signal<string>(REJECT_REASONS[0] ?? '');

  /* Scan */
  readonly scanCode = signal('');
  readonly lastScan = signal<ScanResult | null>(null);
  private scanSeq = 63;

  /* Consume Material */
  readonly matCode = signal<string>(MATERIALS[1] ? MATERIALS[1].code : '');
  readonly matBatch = signal<string>(MATERIALS[1] ? MATERIALS[1].batch : '');
  readonly matQty = signal(1);

  /* Report Issue / Hold Job */
  readonly issueType = signal<string>(ISSUE_TYPES[0] ?? '');
  readonly issueText = signal('');
  private issueSeq = 214;
  readonly holdReason = signal<string>(HOLD_REASONS[0] ?? '');

  readonly toast = signal('');
  readonly toastError = signal(false);
  private toastTimer?: ReturnType<typeof setTimeout>;
  private eventSeq = 100;

  readonly current = computed<StationRun>(() => this.runs()[this.station()] ?? blankRun());
  readonly job = computed(() => jobRef(this.current().jobCode));
  readonly jobName = computed(() => jobTitle(this.current().jobCode));
  readonly progress = computed(() => {
    const r = this.current();
    return r.planned ? Math.min(100, Math.round((r.good / r.planned) * 100)) : 0;
  });
  readonly remaining = computed(() => {
    const r = this.current();
    return Math.max(0, r.planned - r.good - r.reject);
  });
  readonly carriers = computed(() => CARRIERS.filter((c) => c.station === this.station()));
  readonly stationEvents = computed(() => this.events().filter((e) => e.station === this.station() || e.station === '*').slice(0, 10));
  readonly taskLabels = computed(() => {
    const op = this.opName(this.current().stage).toLowerCase() || 'operation';
    return ['Verify trolley / job number', 'Validate input materials', `Execute ${op}`, 'Record output', 'Confirm stage completion'];
  });
  readonly tasksDone = computed(() => this.current().tasks.filter(Boolean).length);
  readonly running = computed(() => this.current().status === 'In Progress');
  readonly onHold = computed(() => this.current().status === 'On Hold');
  readonly draftTotal = computed(() => this.draftGood() + this.draftReject() + this.draftRework());
  readonly selectedMaterial = computed(() => this.materials().find((m) => m.code === this.matCode()) ?? null);

  selectStation(s: string): void {
    if (s === this.station()) return;
    this.station.set(s);
    this.resetDraft();
    this.lastScan.set(null);
    this.sheet.set('output');
  }

  openSheet(s: Sheet): void {
    this.sheet.set(this.sheet() === s && s !== 'output' ? 'output' : s);
  }

  /* ---------- Start / hold / resume ---------- */

  startJob(): void {
    const r = this.current();
    if (r.status !== 'Not Started') return;
    this.patch({ status: 'In Progress' });
    this.log(`${this.opName(r.stage)} started by ${OPERATOR}`, 'Operator', 'FE', 'purple');
    this.flash(`Job ${r.jobCode} started at ${this.station()}.`);
  }

  holdJob(): void {
    if (!this.running()) return;
    const reason = this.holdReason();
    this.patch({ status: 'On Hold', holdReason: reason });
    this.log(`Job put on hold: ${reason}`, 'Operator', 'FE', 'amber');
    this.flash(`${this.current().jobCode} is on hold (${reason}). Supervisor notified.`);
    this.sheet.set('output');
  }

  resumeJob(): void {
    if (!this.onHold()) return;
    this.patch({ status: 'In Progress', holdReason: '' });
    this.log('Job resumed', 'Operator', 'FE', 'purple');
    this.flash('Job resumed.');
  }

  /* ---------- Tasks ---------- */

  toggleTask(i: number): void {
    if (!this.running()) return;
    if (i === 4) {
      this.completeStage();
      return;
    }
    const tasks = [...this.current().tasks];
    tasks[i] = !tasks[i];
    this.patch({ tasks });
  }

  /* ---------- Scan ---------- */

  /** Simulates a handheld / fixed scanner read; a typed code is matched against WIP items by serial, barcode, EPC or ID. */
  scan(): void {
    const typed = this.scanCode().trim();
    const code = typed || `PCB220-B27-${String(this.scanSeq++).padStart(4, '0')}`;
    const lc = code.toLowerCase();
    const item = WIP_ITEMS.find((i) => [i.serial, i.barcode, i.id, i.rfidEpc].some((v) => !!v && v.toLowerCase() === lc)) ?? null;
    const r = this.current();
    let result: ScanResult;
    if (item && item.jobCode !== r.jobCode) {
      result = { code, item, ok: false, message: `Belongs to ${item.jobCode}, not ${r.jobCode}. Do not process at this station.` };
    } else if (item && item.station !== this.station()) {
      result = { code, item, ok: false, message: `Expected at ${item.station} (next: ${item.nextStation}). Check routing before processing.` };
    } else {
      result = { code, item, ok: true, message: `Matches ${r.jobCode} · ${r.stage}.` };
    }
    this.lastScan.set(result);
    this.scanCode.set('');
    if (result.ok && this.running() && !r.tasks[0]) {
      const tasks = [...r.tasks];
      tasks[0] = true;
      this.patch({ tasks });
    }
    this.log(`Scanned ${code}${result.ok ? '' : ' – mismatch'}`, 'Barcode scanner', 'FD', result.ok ? 'blue' : 'red');
  }

  /* ---------- Record output ---------- */

  step(which: 'good' | 'reject' | 'rework', delta: number): void {
    const sig = which === 'good' ? this.draftGood : which === 'reject' ? this.draftReject : this.draftRework;
    sig.set(Math.max(0, sig() + delta));
  }

  recordOutput(): void {
    const r = this.current();
    const g = this.draftGood();
    const rj = this.draftReject();
    const rw = this.draftRework();
    if (!this.running() || !this.draftTotal()) return;
    if (g + rj > this.remaining()) {
      this.flash(`Only ${this.remaining()} units remain against the planned ${r.planned}. Check the counts.`, true);
      return;
    }
    const tasks = [...r.tasks];
    tasks[3] = true;
    this.patch({ good: r.good + g, reject: r.reject + rj, rework: r.rework + rw, tasks });
    const parts: string[] = [];
    if (g) parts.push(`${g} good`);
    if (rj) parts.push(`${rj} reject (${this.rejectReason()})`);
    if (rw) parts.push(`${rw} rework`);
    this.log(`Output recorded: ${parts.join(', ')}`, 'Operator', 'FE', 'green');
    this.flash(`Output recorded: ${parts.join(', ')}.`);
    this.resetDraft();
  }

  resetDraft(): void {
    this.draftGood.set(0);
    this.draftReject.set(0);
    this.draftRework.set(0);
  }

  /* ---------- Consume material ---------- */

  pickMaterial(m: Material): void {
    this.matCode.set(m.code);
    this.matBatch.set(m.batch);
    this.matQty.set(1);
  }

  stepMat(delta: number): void {
    this.matQty.set(Math.max(1, this.matQty() + delta));
  }

  consume(): void {
    const m = this.selectedMaterial();
    if (!m || !this.running()) return;
    const qty = this.matQty();
    const batch = this.matBatch().trim();
    if (batch.toLowerCase() !== m.batch.toLowerCase()) {
      this.flash(`Batch ${batch || '(empty)'} is not the batch issued for ${m.code} (${m.batch}). Scan the correct batch label.`, true);
      return;
    }
    if (m.issued && m.consumed + qty > m.issued) {
      this.flash(`Only ${m.issued - m.consumed} ${m.uom} of ${m.code} left from the issued quantity. Raise a material request.`, true);
      return;
    }
    this.materials.update((list) => list.map((x) => (x.code === m.code ? { ...x, consumed: x.consumed + qty } : x)));
    this.log(`Consumed ${qty} ${m.uom} ${m.code} · batch ${m.batch}`, 'Operator · Inventory', 'FE', 'blue');
    this.flash(m.issued
      ? `Recorded against stock already issued to ${this.current().jobCode} – not deducted from Inventory again.`
      : `Line-side stock: ${qty} ${m.uom} ${m.code} posted to Inventory as a stock movement.`);
    this.matQty.set(1);
  }

  /* ---------- Issue / complete ---------- */

  saveIssue(): void {
    const text = this.issueText().trim();
    if (!text) {
      this.flash('Describe the issue before sending.', true);
      return;
    }
    const id = `ISS-${String(this.issueSeq++).padStart(5, '0')}`;
    this.log(`Issue ${id} raised: ${this.issueType()} – ${text}`, 'Issues & Delays', 'CM', 'amber');
    this.flash(`Issue ${id} sent to Issues & Delays and the shift supervisor.`);
    this.issueText.set('');
    this.sheet.set('output');
  }

  completeStage(): void {
    const r = this.current();
    if (!this.running()) return;
    const open = this.taskLabels().filter((_, i) => i < 4 && !r.tasks[i]);
    if (open.length) {
      this.flash(`Finish these tasks first: ${open.join(', ')}.`, true);
      return;
    }
    this.patch({ status: 'Stage Complete', tasks: [true, true, true, true, true] });
    this.log(`${r.stage} completed – ${r.good} good, ${r.reject} reject, ${r.rework} rework`, 'Operator', 'FE', 'green');
    this.flash(`${r.stage} confirmed complete. Items released to the next station.`);
  }

  /* ---------- View helpers ---------- */

  statusTone(s: RunStatus): Tone {
    switch (s) {
      case 'In Progress': return 'green';
      case 'On Hold': return 'amber';
      case 'Stage Complete': return 'purple';
      default: return 'grey';
    }
  }

  stationNo(s: string): string {
    return s.split(' ')[0] ?? s;
  }

  stationName(s: string): string {
    return s.split(' ').slice(1).join(' ');
  }

  opName(stage: string): string {
    return stage.replace(/^STG-\d+\s*/, '');
  }

  private patch(p: Partial<StationRun>): void {
    const s = this.station();
    const next: StationRun = { ...this.current(), ...p };
    this.runs.update((all) => ({ ...all, [s]: next }));
  }

  private log(text: string, source: string, ds: DataSource, tone: Tone): void {
    const d = new Date();
    const ev: ConsoleEvent = { id: this.eventSeq++, station: this.station(), time: `${pad(d.getHours())}:${pad(d.getMinutes())}`, text, source, ds, tone };
    this.events.update((list) => [ev, ...list]);
  }

  private flash(msg: string, error = false): void {
    this.toast.set(msg);
    this.toastError.set(error);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 4500);
  }
}
