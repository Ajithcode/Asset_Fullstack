import { Component, DestroyRef, OnDestroy, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable, forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { AuthService } from 'shared-ui';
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
import { CARRIERS, DataSource } from '../shared/wip-reference.data';
import { ConsoleEventDto, ConsoleJob, ConsoleStation, OperatorConsoleApiService } from './operator-console-api.service';

type RunStatus = 'Not Started' | 'In Progress' | 'On Hold' | 'Stage Complete';
type Tone = 'green' | 'amber' | 'red' | 'blue' | 'purple' | 'grey';
type Sheet = 'none' | 'output' | 'material' | 'issue' | 'hold';

interface StationRun {
  /** Job order id the console actions address */
  jobId: string;
  stageNo: number | null;
  jobCode: string;
  stage: string;
  status: RunStatus;
  planned: number;
  good: number;
  reject: number;
  rework: number;
  /** Operator checklist (UI only; the API completes the stage) – used when the stage has no task instances */
  tasks: boolean[];
  /** Task instances of the current stage from the API (ticked via POST /tasks/{taskId}/complete) */
  stageTasks: { id: string; name: string; done: boolean; mandatory: boolean }[];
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
  item: { id: string; stage: string; carrier: string } | null;
  ok: boolean;
  message: string;
}

interface JobInfo {
  name: string;
  product: string;
  batch: string;
  externalRef: string;
}

const pad = (n: number) => String(n).padStart(2, '0');
const blankRun = (): StationRun => ({
  jobId: '', stageNo: null, jobCode: '', stage: '—', status: 'Not Started', planned: 0, good: 0, reject: 0, rework: 0, tasks: [false, false, false, false, false], stageTasks: [], holdReason: '',
});

function runStatus(j: ConsoleJob): RunStatus {
  if (j.lifecycle === 'On Hold' || j.lifecycle === 'Blocked') return 'On Hold';
  const s = j.currentStage?.status;
  if (s === 'In Progress') return 'In Progress';
  if (s === 'Completed') return 'Stage Complete';
  if (!j.currentStage && j.lifecycle === 'In Progress') return 'In Progress';
  return 'Not Started';
}

function eventTone(type: string): Tone {
  const t = type.toLowerCase();
  if (t.includes('exception') || t.includes('reject') || t.includes('fail')) return 'red';
  if (t.includes('hold') || t.includes('issue') || t.includes('block')) return 'amber';
  if (t.includes('complete') || t.includes('output')) return 'green';
  if (t.includes('scan') || t.includes('material') || t.includes('consum')) return 'blue';
  if (t.includes('start') || t.includes('resume')) return 'purple';
  return 'grey';
}

@Component({
  selector: 'app-operator-console',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './operator-console.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './operator-console.css', '../shared/wip-purple-theme.css'],
})
export class OperatorConsole implements OnDestroy {
  private readonly api = inject(OperatorConsoleApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  readonly icons = {
    CircleCheck, CircleX, ClipboardList, Factory, Flag, ListChecks, Minus, Package, Pause, Play, Plus, RotateCcw, ScanBarcode, Square, SquareCheck,
    TriangleAlert, Truck, User, X,
  };
  readonly operator = this.auth.getUser()?.userName ?? '';
  workCenter: { code: string; name: string; line: string } | null = null;
  stations: string[] = [];
  private stationMeta = new Map<string, ConsoleStation>();
  rejectReasons: string[] = [];
  issueTypes: string[] = [];
  holdReasons: string[] = [];

  loading = false;
  error = '';
  busy = false;

  readonly station = signal('');
  readonly runs = signal<Record<string, StationRun>>({});
  readonly jobInfo = signal<JobInfo | null>(null);
  readonly materials = signal<Material[]>([]);
  readonly events = signal<ConsoleEvent[]>([]);
  readonly sheet = signal<Sheet>('output');

  /* Record Output (pending until saved) */
  readonly draftGood = signal(0);
  readonly draftReject = signal(0);
  readonly draftRework = signal(0);
  readonly rejectReason = signal<string>('');

  /* Scan */
  readonly scanCode = signal('');
  readonly lastScan = signal<ScanResult | null>(null);

  /* Consume Material */
  readonly matCode = signal<string>('');
  readonly matBatch = signal<string>('');
  readonly matQty = signal(1);

  /* Report Issue / Hold Job */
  readonly issueType = signal<string>('');
  readonly issueText = signal('');
  readonly holdReason = signal<string>('');

  readonly toast = signal('');
  readonly toastError = signal(false);
  private toastTimer?: ReturnType<typeof setTimeout>;
  private eventSeq = 1;

  readonly current = computed<StationRun>(() => this.runs()[this.station()] ?? blankRun());
  readonly job = computed(() => this.jobInfo());
  readonly jobName = computed(() => this.jobInfo()?.name ?? (this.current().jobCode || 'No open job at this station'));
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
  readonly stageTasksDone = computed(() => this.current().stageTasks.filter((t) => t.done).length);
  readonly running = computed(() => this.current().status === 'In Progress');
  readonly onHold = computed(() => this.current().status === 'On Hold');
  readonly draftTotal = computed(() => this.draftGood() + this.draftReject() + this.draftRework());
  readonly selectedMaterial = computed(() => this.materials().find((m) => m.code === this.matCode()) ?? null);

  constructor() {
    this.api
      .options()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (o) => {
          this.rejectReasons = o.rejectReasons ?? [];
          this.issueTypes = (o.issueTypes ?? []).map((t) => t.value);
          this.holdReasons = o.holdReasons ?? [];
          if (!this.rejectReason()) this.rejectReason.set(this.rejectReasons[0] ?? '');
          if (!this.issueType()) this.issueType.set(this.issueTypes[0] ?? '');
          if (!this.holdReason()) this.holdReason.set(this.holdReasons[0] ?? '');
        },
        error: () => undefined,
      });
    this.loadStations();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /* ---------- Loading ---------- */

  loadStations(): void {
    this.loading = true;
    this.error = '';
    this.api
      .stations()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => {
          this.stationMeta.clear();
          for (const s of list) this.stationMeta.set(`${s.stationCode} ${s.stationName ?? ''}`.trim(), s);
          this.stations = [...this.stationMeta.keys()];
          this.loading = false;
          const keep = this.stations.includes(this.station()) ? this.station() : (this.stations[0] ?? '');
          this.station.set(keep);
          if (keep) this.loadStation();
        },
        error: (err) => {
          this.loading = false;
          this.error = this.auth.errorMessage(err, 'Could not load the stations.');
        },
      });
  }

  /** Loads the open job at the selected station (first in plan order), its materials and the station feed. */
  loadStation(): void {
    const label = this.station();
    const meta = this.stationMeta.get(label);
    if (!meta) return;
    this.workCenter = { code: meta.workCenterCode, name: meta.workCenterName, line: meta.productionLine ?? '' };
    const stationId = meta.stationCode;
    this.loading = true;
    this.error = '';
    this.api
      .stationJobs(stationId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (jobs) => {
          const pick = jobs.find((j) => j.stageStatus === 'In Progress') ?? jobs[0];
          const events$ = this.api.events(stationId).pipe(catchError(() => of([] as ConsoleEventDto[])));
          if (!pick) {
            events$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((ev) => this.setEvents(label, ev));
            this.setRun(label, blankRun());
            this.jobInfo.set(null);
            this.materials.set([]);
            this.loading = false;
            return;
          }
          forkJoin({
            job: this.api.job(pick.jobOrderId, stationId),
            materials: this.api.materials(pick.jobOrderId).pipe(catchError(() => of([]))),
            events: events$,
          })
            .pipe(takeUntilDestroyed(this.destroyRef))
            .subscribe({
              next: ({ job, materials, events }) => {
                if (this.station() !== label) return;
                this.applyJob(label, job);
                this.materials.set(
                  (materials ?? []).map((m) => ({ code: m.code, name: m.name, batch: m.batch ?? '', uom: m.uom ?? '', issued: m.issued ?? 0, consumed: m.consumed ?? 0 })),
                );
                const sel = this.materials().find((m) => m.code === this.matCode()) ?? this.materials()[0];
                this.matCode.set(sel ? sel.code : '');
                this.matBatch.set(sel ? sel.batch : '');
                this.setEvents(label, events);
                this.loading = false;
              },
              error: (err) => {
                this.loading = false;
                this.error = this.auth.errorMessage(err, 'Could not load the job at this station.');
              },
            });
        },
        error: (err) => {
          this.loading = false;
          this.error = this.auth.errorMessage(err, 'Could not load the jobs at this station.');
        },
      });
  }

  private applyJob(label: string, j: ConsoleJob): void {
    const prev = this.runs()[label];
    const stageNo = j.currentStage?.stageNo ?? null;
    const status = runStatus(j);
    const same = !!prev && prev.jobId === j.jobOrderId && prev.stageNo === stageNo;
    const q = j.quantities ?? { planned: 0, good: 0, rejected: 0, rework: 0 };
    this.setRun(label, {
      jobId: j.jobOrderId,
      stageNo,
      jobCode: j.jobOrderNo,
      stage: j.currentStage ? `STG-${pad(j.currentStage.stageNo)} ${j.currentStage.stageName}` : '—',
      status,
      planned: q.planned ?? 0,
      good: q.good ?? 0,
      reject: q.rejected ?? 0,
      rework: q.rework ?? 0,
      tasks: status === 'Stage Complete' ? [true, true, true, true, true] : same ? prev.tasks : [false, false, false, false, false],
      stageTasks: [...(j.currentStage?.tasks ?? [])]
        .sort((a, b) => (a.sequence ?? 0) - (b.sequence ?? 0))
        .map((t) => ({ id: t.id, name: t.taskName, done: !!t.completedAt, mandatory: t.isMandatory !== false })),
      holdReason: status === 'On Hold' ? (same && prev.holdReason) || j.currentStage?.remarks || '' : '',
    });
    this.jobInfo.set({ name: j.jobName, product: j.productName ?? j.productCode ?? '—', batch: j.batchNo ?? '—', externalRef: '' });
  }

  private setRun(label: string, run: StationRun): void {
    this.runs.update((all) => ({ ...all, [label]: run }));
  }

  private setEvents(label: string, list: ConsoleEventDto[]): void {
    const mapped = (list ?? []).map((e): ConsoleEvent => {
      const d = new Date(e.time);
      return {
        id: this.eventSeq++,
        station: label,
        time: isNaN(d.getTime()) ? '' : `${pad(d.getHours())}:${pad(d.getMinutes())}`,
        text: e.text,
        source: e.source ?? '',
        ds: 'BE',
        tone: eventTone(e.eventType ?? ''),
      };
    });
    this.events.update((all) => [...mapped, ...all.filter((x) => x.station !== label)]);
  }

  /** Runs one console action, then reloads the station. */
  private act(call: Observable<unknown>, done: string, fail: string, after?: () => void): void {
    if (this.busy) return;
    this.busy = true;
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        after?.();
        this.flash(done);
        this.loadStation();
      },
      error: (err) => {
        this.busy = false;
        this.flash(this.auth.errorMessage(err, fail), true);
      },
    });
  }

  selectStation(s: string): void {
    if (s === this.station()) return;
    this.station.set(s);
    this.resetDraft();
    this.lastScan.set(null);
    this.sheet.set('output');
    this.jobInfo.set(null);
    this.materials.set([]);
    this.loadStation();
  }

  openSheet(s: Sheet): void {
    this.sheet.set(this.sheet() === s && s !== 'output' ? 'output' : s);
  }

  /* ---------- Start / hold / resume ---------- */

  startJob(): void {
    const r = this.current();
    if (r.status !== 'Not Started' || !r.jobId || r.stageNo === null) return;
    this.act(this.api.start(r.jobId, r.stageNo), `Job ${r.jobCode} started at ${this.station()}.`, `Could not start ${r.jobCode}.`);
  }

  holdJob(): void {
    const r = this.current();
    if (!this.running()) return;
    const reason = this.holdReason();
    this.act(this.api.hold(r.jobId, reason), `${r.jobCode} is on hold (${reason}). Supervisor notified.`, `Could not put ${r.jobCode} on hold.`, () => this.patch({ holdReason: reason }));
    this.sheet.set('output');
  }

  resumeJob(): void {
    const r = this.current();
    if (!this.onHold()) return;
    this.act(this.api.resume(r.jobId), 'Job resumed.', `Could not resume ${r.jobCode}.`);
  }

  /* ---------- Tasks ---------- */

  /** Ticks / un-ticks a task instance of the running stage on the server, then reloads the station. */
  toggleStageTask(t: { id: string; name: string; done: boolean }): void {
    const r = this.current();
    if (!this.running() || !r.jobId) return;
    this.act(
      this.api.completeTask(r.jobId, t.id, !t.done),
      t.done ? `${t.name} re-opened.` : `${t.name} done.`,
      `Could not update ${t.name}.`,
    );
  }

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

  /** Sends a scanned / typed serial, barcode or EPC to the API, which checks it belongs to this job and stage. */
  scan(): void {
    const code = this.scanCode().trim();
    const r = this.current();
    if (!code) {
      this.flash('Scan or type a serial, barcode or EPC first.', true);
      return;
    }
    if (!r.jobId) {
      this.flash('There is no open job at this station to scan against.', true);
      return;
    }
    const stationId = this.stationMeta.get(this.station())?.stationCode ?? '';
    if (this.busy) return;
    this.busy = true;
    this.api
      .scan(r.jobId, code, r.stageNo, stationId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.busy = false;
          const it = res?.item;
          const warnings = res?.warnings ?? [];
          const item = it ? { id: it.wipItemNo ?? it.id, stage: it.currentStageName ?? '', carrier: it.carrierId ?? '' } : null;
          const ok = warnings.length === 0;
          this.lastScan.set({ code, item, ok, message: ok ? `Matches ${r.jobCode} · ${r.stage}.` : warnings.join(' ') });
          this.scanCode.set('');
          if (ok && this.running() && !this.current().tasks[0]) {
            const tasks = [...this.current().tasks];
            tasks[0] = true;
            this.patch({ tasks });
          }
          this.loadStation();
        },
        error: (err) => {
          this.busy = false;
          this.lastScan.set({ code, item: null, ok: false, message: this.auth.errorMessage(err, `${code} could not be matched to ${r.jobCode}.`) });
          this.scanCode.set('');
        },
      });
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
    if (r.planned && g + rj > this.remaining()) {
      this.flash(`Only ${this.remaining()} units remain against the planned ${r.planned}. Check the counts.`, true);
      return;
    }
    const parts: string[] = [];
    if (g) parts.push(`${g} good`);
    if (rj) parts.push(`${rj} reject (${this.rejectReason()})`);
    if (rw) parts.push(`${rw} rework`);
    this.act(
      this.api.output(r.jobId, { stageNo: r.stageNo, good: g, reject: rj, rework: rw, rejectReason: this.rejectReason() }),
      `Output recorded: ${parts.join(', ')}.`,
      'Could not record the output.',
      () => {
        const tasks = [...this.current().tasks];
        tasks[3] = true;
        this.patch({ tasks });
        this.resetDraft();
      },
    );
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
    const r = this.current();
    if (!m || !this.running()) return;
    const qty = this.matQty();
    const batch = this.matBatch().trim();
    if (m.batch && batch.toLowerCase() !== m.batch.toLowerCase()) {
      this.flash(`Batch ${batch || '(empty)'} is not the batch issued for ${m.code} (${m.batch}). Scan the correct batch label.`, true);
      return;
    }
    if (m.issued && m.consumed + qty > m.issued) {
      this.flash(`Only ${m.issued - m.consumed} ${m.uom} of ${m.code} left from the issued quantity. Raise a material request.`, true);
      return;
    }
    this.act(
      this.api.consume(r.jobId, { code: m.code, name: m.name, qty, uom: m.uom, stageNo: r.stageNo, batch, issued: m.issued > 0 }),
      m.issued
        ? `Recorded against stock already issued to ${r.jobCode} – not deducted from Inventory again.`
        : `Line-side stock: ${qty} ${m.uom} ${m.code} posted to Inventory as a stock movement.`,
      `Could not record consumption of ${m.code}.`,
      () => this.matQty.set(1),
    );
  }

  /* ---------- Issue / complete ---------- */

  saveIssue(): void {
    const text = this.issueText().trim();
    const r = this.current();
    if (!text) {
      this.flash('Describe the issue before sending.', true);
      return;
    }
    if (!r.jobId) {
      this.flash('There is no open job at this station to report against.', true);
      return;
    }
    if (this.busy) return;
    this.busy = true;
    this.api
      .issue(r.jobId, this.issueType(), text, r.stageNo)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.busy = false;
          this.flash(`Issue ${res?.issueId ?? ''} sent to Issues & Delays and the shift supervisor.`.replace('Issue  ', 'Issue '));
          this.issueText.set('');
          this.sheet.set('output');
          this.loadStation();
        },
        error: (err) => {
          this.busy = false;
          this.flash(this.auth.errorMessage(err, 'Could not send the issue.'), true);
        },
      });
  }

  completeStage(): void {
    const r = this.current();
    if (!this.running() || r.stageNo === null) return;
    const open = r.stageTasks.length
      ? r.stageTasks.filter((t) => t.mandatory && !t.done).map((t) => t.name)
      : this.taskLabels().filter((_, i) => i < 4 && !r.tasks[i]);
    if (open.length) {
      this.flash(`Finish these tasks first: ${open.join(', ')}.`, true);
      return;
    }
    this.act(this.api.complete(r.jobId, r.stageNo), `${r.stage} confirmed complete. Items released to the next station.`, `Could not complete ${r.stage}.`);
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

  private flash(msg: string, error = false): void {
    this.toast.set(msg);
    this.toastError.set(error);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 4500);
  }
}
