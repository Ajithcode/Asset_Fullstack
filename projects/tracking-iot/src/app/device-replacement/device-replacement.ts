import { Component, HostListener, OnDestroy, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Subscription, catchError, concatMap, forkJoin, of, tap, throwError } from 'rxjs';
import {
  LucideAngularModule,
  Activity,
  ArrowLeft,
  ArrowRight,
  Battery,
  BatteryFull,
  BatteryLow,
  BatteryMedium,
  Bluetooth,
  Box,
  Check,
  CircleAlert,
  CircleCheck,
  CircleX,
  Clock,
  Cpu,
  Database,
  FileText,
  History,
  Info,
  LoaderCircle,
  MapPin,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Tag,
  Thermometer,
  TriangleAlert,
  Wrench,
  X,
  ChevronDown,
  Link2,
  Radio,
  ScanLine,
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { siteByName } from '../shared/master-data.data';
import { apiErrorMessage } from '../shared/tracking-api';
import { Candidate, CheckResult, Compat, DeviceKind, ExistingDevice, HistoryEvent, QUEUE, REASONS, SESSION, STOCK, blankDevice, checksFor, compatOf } from './replacement-data';
import { IoTDeviceDto, ReplacementDeviceApiService, requestOf, toCandidate, toExisting } from './replacement-device-api.service';
import { pushToast } from 'shared-ui';

type OptKey = 'telemetry' | 'alerts' | 'group' | 'gateway' | 'history' | 'endPrior';
interface OptDef { key: OptKey; label: string; desc: string }

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const KIND_ICONS: Record<DeviceKind, typeof Cpu> = { beacon: Bluetooth, vibration: Activity, temperature: Thermometer, gps: MapPin, other: Cpu };
const DEFAULT_OPTS: Record<OptKey, boolean> = { telemetry: true, alerts: true, group: true, gateway: true, history: true, endPrior: true };

@Component({
  selector: 'app-device-replacement',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './device-replacement.html',
  styleUrls: ['./device-replacement.css', './device-replacement-steps.css', './device-replacement-panels.css', '../shared/iot-purple-theme.css'],
})
export class DeviceReplacement implements OnInit, OnDestroy {
  readonly icons = { ChevronDown, Link2, Radio, ScanLine, Activity, ArrowLeft, ArrowRight, Box, Check, CircleAlert, CircleCheck, CircleX, Clock, Database, FileText, History, Info, LoaderCircle, RotateCcw, Search, Settings, ShieldCheck, Tag, TriangleAlert, Wrench, X };
  readonly reasons = REASONS;
  readonly steps = ['Select Existing Device', 'Choose Replacement', 'Validate Compatibility', 'Transfer Configuration', 'Confirm & Close'];
  readonly leftOpts: OptDef[] = [
    { key: 'telemetry', label: 'Copy telemetry settings', desc: 'Transfer sampling intervals and telemetry configuration' },
    { key: 'alerts', label: 'Copy alert rules', desc: 'Transfer threshold and alert rules' },
    { key: 'group', label: 'Copy device group', desc: 'Assign the same device group as current device' },
    { key: 'gateway', label: 'Copy gateway assignment', desc: 'Use the same gateway assignment' },
  ];
  readonly rightOpts: OptDef[] = [
    { key: 'history', label: 'Retain historical data under asset', desc: 'Keep all historical telemetry data with the asset (recommended)' },
    { key: 'endPrior', label: 'End prior device assignment at replacement time', desc: 'Automatically end the current device assignment when new device is assigned (recommended)' },
  ];

  step = 1;
  /** Blank until a device from the queue is picked. */
  device: ExistingDevice = blankDevice();
  reason = '';
  candidateId = '';
  search = '';
  opts: Record<OptKey, boolean> = { ...DEFAULT_OPTS };

  /** id of the candidate the compatibility check was last run for */
  checkedFor = '';
  checkedAt = '';
  checking = false;
  checkProgress = 0;

  historyOpen = false;
  pickerOpen = false;
  /** Continue to Confirmation pressed before the check ran: open step 5 once it passes. */
  private confirmAfterCheck = false;
  confirmChecked = false;
  done = false;
  doneNewId = '';
  draftNote = '';
  toast = '';
  loading = false;
  loadError = '';
  /** Confirming (PUT of the spare) is in flight. */
  saving = false;

  private toastTimer?: ReturnType<typeof setTimeout>;
  private sub = new Subscription();
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(ReplacementDeviceApiService);

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.sub.unsubscribe();
    clearTimeout(this.toastTimer);
  }

  /** Stock (GET /api/replacement-devices) and the queue: IoT devices whose health is Critical (GET /api/iot-devices). */
  load(): void {
    this.loading = true;
    this.loadError = '';
    let iotError = '';
    this.sub.add(forkJoin({
      stock: this.api.list(),
      devices: this.api.iotDevices().pipe(catchError((e: unknown) => {
        iotError = apiErrorMessage(e, 'Could not load IoT devices.');
        return of([] as IoTDeviceDto[]);
      })),
    }).subscribe({
      next: ({ stock, devices }) => {
        STOCK.splice(0, STOCK.length, ...stock.map(toCandidate));
        const retired = new Set(SESSION.completed.map((c) => c.oldId));
        QUEUE.splice(0, QUEUE.length, ...devices.filter((d) => d.health === 'Critical' && !retired.has(d.deviceId)).map(toExisting));
        this.loading = false;
        if (iotError) this.loadError = iotError;
        this.sub.add(this.route.queryParamMap.subscribe((q) => this.open(q.get('device'))));
      },
      error: (e: unknown) => {
        this.loading = false;
        this.loadError = apiErrorMessage(e, 'Could not load replacement stock.');
      },
    }));
  }

  /** A device asked for in the URL joins the queue even when its health is not Critical. */
  private open(wanted: string | null): void {
    if (!wanted || this.allQueue.some((d) => d.id.toLowerCase() === wanted.toLowerCase())) return this.init(wanted);
    this.sub.add(this.api.iotDevice(wanted).subscribe({
      next: (d) => {
        QUEUE.unshift(toExisting(d));
        this.init(d.deviceId);
      },
      error: () => this.init(wanted),
    }));
  }

  private init(wanted: string | null): void {
    const fromQuery = wanted ? this.allQueue.find((d) => d.id.toLowerCase() === wanted.toLowerCase()) : undefined;
    const draft = SESSION.draft;
    if (fromQuery) {
      this.pickDevice(fromQuery);
      if (draft && draft.deviceId === fromQuery.id) this.applyDraft();
    } else if (draft && this.allQueue.some((d) => d.id === draft.deviceId)) {
      this.applyDraft();
    } else {
      const first = this.queue[0];
      if (first) this.pickDevice(first);
    }
    if (wanted && !fromQuery) this.showToast(this.device.id ? `Device ${wanted} was not found — showing ${this.device.id}.` : `Device ${wanted} was not found.`);
  }

  private applyDraft(): void {
    const d = SESSION.draft;
    const dev = d ? this.allQueue.find((x) => x.id === d.deviceId) : undefined;
    if (!d || !dev) return;
    this.pickDevice(dev);
    this.reason = d.reason;
    if (this.candidates.some((c) => c.id === d.candidateId)) this.candidateId = d.candidateId;
    this.opts = { ...DEFAULT_OPTS, ...d.opts };
    this.step = Math.min(4, Math.max(1, d.step));
    if (this.step >= 3) this.step = 2; // checks are re-run after a restore
    this.draftNote = `Draft saved at ${d.savedAt} restored`;
  }

  // ===== Data views =====

  /** The whole queue, whatever the header's site (a device asked for in the link or a saved draft is found here). */
  private get allQueue(): ExistingDevice[] {
    return QUEUE.filter((d) => d.status !== 'Retired' || (this.done && d.id === this.device.id));
  }

  get queue(): ExistingDevice[] {
    return this.allQueue.filter((d) => d.id === this.device.id || this.inScope(d));
  }

  /** Site chosen in the header: the queue lists only its devices (the device being replaced, e.g. from a link, always stays). */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: the device history lists only events in it. */
  private readonly dateScope = inject(DateScopeService);

  private inScope(d: ExistingDevice): boolean {
    if (!d.site) return true;
    // the site code (site-01) names the common site; the master-data name may not
    return this.siteScope.matches(siteByName(d.site)?.id ?? d.site);
  }

  get replacedCount(): number {
    return SESSION.completed.length;
  }

  /** Spares that can still be used (stock records have no device type, so every spare is offered). */
  get candidates(): Candidate[] {
    return STOCK.filter((c) => c.availability !== 'Unavailable');
  }

  get filteredCandidates(): Candidate[] {
    const q = this.search.trim().toLowerCase();
    if (!q) return this.candidates;
    return this.candidates.filter((c) => [c.id, c.model, c.location, c.protocol].some((v) => v.toLowerCase().includes(q)));
  }

  get candidate(): Candidate | undefined {
    return STOCK.find((c) => c.id === this.candidateId) || (this.done ? this.doneCandidate : undefined);
  }

  private doneCandidate?: Candidate;

  get candidateLabel(): string {
    return this.candidate ? this.candidate.id : '—';
  }

  get candidateModel(): string {
    return this.candidate ? this.candidate.model : '—';
  }

  get checks(): CheckResult[] {
    return this.candidate ? checksFor(this.device, this.candidate) : [];
  }

  get checkRun(): boolean {
    return !!this.candidateId && this.checkedFor === this.candidateId && !this.checking;
  }

  get passCount(): number {
    return this.checks.filter((c) => c.status === 'pass').length;
  }

  get warnCount(): number {
    return this.checks.filter((c) => c.status === 'warn').length;
  }

  get blocking(): CheckResult | undefined {
    return this.checks.find((c) => c.status === 'fail');
  }

  compat(c: Candidate): Compat {
    return compatOf(this.device, c);
  }

  compatTip(c: Candidate): string {
    return checksFor(this.device, c).filter((r) => r.status !== 'pass').map((r) => r.text).join(' · ');
  }

  checkState(i: number): 'pending' | 'running' | 'done' {
    if (!this.checking) return 'done';
    if (i < this.checkProgress) return 'done';
    return i === this.checkProgress ? 'running' : 'pending';
  }

  kindIcon(k: DeviceKind): typeof Cpu {
    return KIND_ICONS[k];
  }

  batteryIcon(v: number | null): typeof Cpu {
    if (v === null) return Battery;
    return v < 20 ? BatteryLow : v < 60 ? BatteryMedium : v < 95 ? Battery : BatteryFull;
  }

  healthClass(h: string): string {
    return 'hs--' + h.toLowerCase().replace(/\s+/g, '-');
  }

  get requestId(): string {
    return SESSION.requests[this.device.id] || '';
  }

  get todayLabel(): string {
    const d = new Date();
    return `${d.getDate()} ${MONTHS[d.getMonth()]} ${d.getFullYear()}`;
  }

  get historyEvents(): HistoryEvent[] {
    return this.device.history.filter((e) => this.dateScope.matches(e.at)); // header date range
  }

  get historyPill(): { cls: string; text: string } {
    return this.opts.history ? { cls: 'pill--ok', text: 'Preserved' } : { cls: 'pill--warn', text: 'Not retained' };
  }

  get chosenOpts(): OptDef[] {
    return [...this.leftOpts, ...this.rightOpts];
  }

  optDesc(o: OptDef): string {
    return o.key === 'gateway' ? `${o.desc} (${this.device.gateway || '—'})` : o.desc;
  }

  /** "Site / Zone", or — when neither is known. */
  location(d: ExistingDevice): string {
    return [d.site, d.zone].filter((x) => !!x).join(' / ') || '—';
  }

  fmt(iso: string): string {
    if (!iso) return '—';
    const [d, t] = iso.split('T');
    const [y, m, day] = d.split('-').map(Number);
    return `${day} ${MONTHS[m - 1]} ${y}${t ? ' ' + t : ''}`;
  }

  fmtDate(iso: string): string {
    return this.fmt(iso.split('T')[0]);
  }

  fmtTime(iso: string): string {
    return iso ? iso.split('T')[1] ?? '' : '';
  }

  // ===== Stepper =====

  get nextBlock(): string {
    if (this.loading) return 'Loading…';
    if (!this.queue.length) return 'No devices awaiting replacement';
    if (!this.candidate) return 'Select a replacement device';
    if (this.checking) return 'Compatibility check in progress…';
    if (this.checkRun && this.blocking) return `${this.candidate.id} failed "${this.blocking.name}" — choose another device`;
    return '';
  }

  get nextLabel(): string {
    return 'Continue to Confirmation';
  }

  /** Runs the compatibility check if needed, then opens the confirmation step. */
  next(): void {
    if (this.nextBlock || this.step >= 5) return;
    if (!this.checkRun) {
      this.confirmAfterCheck = true;
      this.runCheck();
      return;
    }
    this.step = 5;
    this.confirmChecked = false;
  }

  private static readonly ANCHORS = ['dr-sel', 'dr-cand', 'dr-val', 'dr-cfg'];

  /** Stepper click: steps 1–4 jump to their section, step 5 continues to confirmation. */
  goStep(n: number): void {
    if (this.done || this.checking) return;
    if (n === 5) {
      this.next();
      return;
    }
    if (this.step === 5) this.step = 4;
    setTimeout(() => document.getElementById(DeviceReplacement.ANCHORS[n - 1])?.scrollIntoView({ behavior: 'smooth', block: 'center' }));
  }

  back(): void {
    if (this.step === 5) this.step = 4;
  }

  // ===== Actions =====

  pickDevice(d: ExistingDevice): void {
    if (this.device.id !== d.id) this.search = '';
    this.device = d;
    this.reason = d.reason;
    const list = this.candidates;
    const best = list.find((c) => this.compat(c) === 'Compatible') || list[0];
    this.candidateId = best ? best.id : '';
    this.checkedFor = '';
    this.historyOpen = false;
    this.pickerOpen = false;
    this.confirmAfterCheck = false;
    this.step = 1;
  }

  selectCandidate(c: Candidate): void {
    if (this.step > 4 || this.checking) return;
    if (this.candidateId !== c.id) this.confirmAfterCheck = false;
    this.candidateId = c.id;
    this.step = 2;
  }

  toggleOpt(k: OptKey): void {
    this.opts[k] = !this.opts[k];
    if (this.checkRun && !this.blocking) this.step = 4;
  }

  runCheck(): void {
    const c = this.candidate;
    if (!c || this.checking) {
      if (!c) this.showToast('Select a replacement device to check.');
      return;
    }
    this.checking = true;
    this.checkProgress = 0;
    this.step = Math.max(this.step, 3);
    const n = this.checks.length;
    // checks are evaluated directly from the device records (no simulated progress)
    this.checkProgress = n;
    this.checking = false;
    this.checkedFor = c.id;
    const t = new Date();
    this.checkedAt = `${String(t.getHours()).padStart(2, '0')}:${String(t.getMinutes()).padStart(2, '0')}`;
    const b = this.blocking;
    this.step = b ? 3 : 4;
    if (this.confirmAfterCheck && !b) {
      this.step = 5;
      this.confirmChecked = false;
    }
    this.confirmAfterCheck = false;
    this.showToast(b ? `${c.id}: blocking issue — ${b.name}.` : `${c.id}: ${this.passCount}/${n} checks passed${this.warnCount ? `, ${this.warnCount} warning(s)` : ''}.`);
  }

  /** Replacement requests have no API endpoint: the request id is kept for this session only. */
  createRequest(): void {
    if (this.requestId) {
      this.showToast(`Replacement request ${this.requestId} is already open for ${this.device.id}.`);
      return;
    }
    const id = `REQ-${SESSION.nextRequest++}`;
    SESSION.requests[this.device.id] = id;
    this.device.history.unshift({ at: this.nowIso(), kind: 'replace', text: `Replacement request ${id} created${this.reason ? ` (${this.reason})` : ''} by ${this.api.userName() ?? '—'}` });
    this.showToast(`Replacement request ${id} created for ${this.device.id}.`);
  }

  saveDraft(): void {
    const t = this.nowIso().split('T')[1];
    SESSION.draft = { deviceId: this.device.id, reason: this.reason, candidateId: this.candidateId, step: this.step, opts: { ...this.opts }, savedAt: t };
    this.draftNote = `Draft saved at ${t}`;
    this.showToast(`Draft saved for ${this.device.id} — it will be restored when you return to this page.`);
  }

  discardDraft(): void {
    SESSION.draft = null;
    this.draftNote = '';
    this.showToast('Draft discarded.');
  }

  /**
   * The swap, with the IoT device and stock endpoints:
   *  1. GET /api/iot-devices/{old} and /{spare} (the spare must be registered as an IoT device);
   *  2. PUT the old device without its asset ("End prior device assignment" option);
   *  3. PUT the spare with the old device's asset and site (and gateway with "Copy gateway assignment");
   *  4. PUT /api/replacement-devices/{spare} with Availability = Unavailable.
   * The API has no Retired state: the old device is shown as Retired on this page and stays registered, unlinked.
   */
  confirm(): void {
    const c = this.candidate;
    if (!c || !this.confirmChecked || this.done || this.saving) return;
    if (!this.reason) return this.showToast('Choose the replacement reason.');
    const oldId = this.device.id;
    const done: string[] = [];
    this.saving = true;
    this.sub.add(forkJoin({
      old: this.api.iotDevice(oldId),
      spare: this.api.iotDevice(c.id).pipe(
        catchError(() => throwError(() => new Error(`${c.id} is not registered as an IoT device — register it in Device Management first.`))),
      ),
    }).pipe(
      concatMap(({ old, spare }) => {
        const asset = old.assetCode ?? old.assetRegistrationId;
        const unlink = this.opts.endPrior && asset
          ? this.api.updateIotDevice(old, { assetCode: null }).pipe(tap(() => done.push(`${oldId} unlinked from ${old.assetName || asset}`)))
          : of(old);
        const link = this.api.updateIotDevice(spare, {
          ...(asset ? { assetCode: asset } : {}),
          siteId: old.siteId,
          siteName: old.siteName,
          ...(this.opts.gateway ? { gateway: old.gateway } : {}),
        }).pipe(tap(() => done.push(asset ? `${c.id} linked to ${old.assetName || asset}` : `${c.id} moved to ${old.siteName || 'the site'}`)));
        return unlink.pipe(concatMap(() => link));
      }),
      concatMap(() => this.api.update(c.id, { ...requestOf(c), availability: 'Unavailable' })),
    ).subscribe({
      next: (saved) => {
        this.saving = false;
        const fresh = toCandidate(saved);
        const idx = STOCK.findIndex((x) => x.id === c.id);
        if (idx >= 0) STOCK[idx] = fresh;
        this.completeSwap(fresh);
      },
      error: (e: unknown) => {
        this.saving = false;
        const msg = apiErrorMessage(e, `Could not complete the replacement of ${oldId}.`);
        this.showToast(done.length ? `${msg} Already done: ${done.join('; ')}.` : msg);
      },
    }));
  }

  private completeSwap(c: Candidate): void {
    const at = this.nowIso();
    const d = this.device;
    d.status = 'Retired';
    d.reason = this.reason;
    d.history.unshift({ at, kind: 'replace', text: `Replaced by ${c.id} (${c.model})${d.assetName ? ` on ${d.assetName}` : ''} by ${this.api.userName() ?? '—'}` });
    SESSION.completed.push({ oldId: d.id, newId: c.id, asset: d.assetName, at });
    if (SESSION.draft && SESSION.draft.deviceId === d.id) SESSION.draft = null;
    delete SESSION.requests[d.id];
    this.doneCandidate = c;
    this.doneNewId = c.id;
    this.done = true;
    this.draftNote = '';
    this.showToast(`Replacement completed: ${d.id} → ${c.id}${d.assetName ? ` on ${d.assetName}` : ''}. ${c.id} is now marked Unavailable in stock.`);
  }

  replaceAnother(): void {
    this.done = false;
    this.doneCandidate = undefined;
    this.doneNewId = '';
    this.step = 1;
    this.opts = { ...DEFAULT_OPTS };
    this.confirmChecked = false;
    const first = this.queue[0];
    if (first) this.pickDevice(first);
    else this.candidateId = '';
  }

  viewHealth(): void {
    this.router.navigate(['/tracking-iot/device-health']);
  }

  @HostListener('document:click')
  onDocClick(): void {
    this.pickerOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.historyOpen = false;
    this.pickerOpen = false;
  }

  private nowIso(): string {
    const t = new Date();
    const p = (n: number) => String(n).padStart(2, '0');
    return `${t.getFullYear()}-${p(t.getMonth() + 1)}-${p(t.getDate())}T${p(t.getHours())}:${p(t.getMinutes())}`;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
