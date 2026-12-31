import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, forkJoin } from 'rxjs';
import { SiteScopeService, siteIdOf } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError } from '../mc-api';
import { ExceptionsApi, McException, McExceptionOptions, McExceptionSummary, McExceptionTrigger } from './exceptions.api';

/** Workflow stages in order (the service's statuses); Dismissed ends the workflow early. */
const FLOW = ['Detected', 'Investigating', 'Assigned', 'Corrective Action', 'Resolved', 'Closed'];
const SEVERITIES = ['Critical', 'High', 'Medium', 'Low'];
/** Icon per exception type (display only); other types show ⚠. */
const ICONS: Record<string, string> = {
  'Unauthorized Movement': '🚪', 'Location Mismatch': '📍', 'Restricted Zone Entry': '⛔', 'Unexpected Site Exit': '🚧', 'Missing Asset': '❓',
  'Stale Location': '⏱', 'Transit Delay': '🚚', 'Receipt Discrepancy': '📦', 'Overdue Return': '↩', 'Unaccepted Custody': '🤝',
  'Invalid Custodian': '👤', 'Reservation Conflict': '📅', 'Asset Damage': '🔧', 'Maintenance Violation': '🛠', 'Tag Mapping Issue': '🏷'
};

const pad = (n: number): string => String(n).padStart(2, '0');
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const fmt = (iso: string | null | undefined): string => {
  if (!iso) return '–';
  const d = new Date(iso), h = d.getHours() % 12 || 12;
  return `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}, ${pad(h)}:${pad(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
};

@Component({
  selector: 'app-mc-exceptions',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './mc-exceptions.html',
  styleUrls: ['../mc-shared.css', './mc-exceptions.css']
})
export class McExceptions {
  /** Site chosen in the header; records whose site is not a known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(ExceptionsApi);

  constructor() { this.load(); }

  readonly flow = FLOW;
  readonly rows = signal<McException[]>([]);
  readonly summary = signal<McExceptionSummary | null>(null);
  readonly options = signal<McExceptionOptions | null>(null);
  readonly triggers = signal<McExceptionTrigger[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly scanning = signal(false);
  readonly asOf = signal(new Date());
  readonly asOfLabel = computed(() => fmt(this.asOf().toISOString()));

  readonly severities = computed(() => (this.options()?.severities?.length ? [...this.options()!.severities].reverse() : SEVERITIES));
  readonly stages = computed(() => this.options()?.statuses ?? [...FLOW, 'Dismissed']);
  private readonly openStages = computed(() => this.options()?.openStages ?? FLOW.slice(0, 4));
  readonly types = computed(() => (this.options()?.types ?? []).map((t) => ({ type: t, icon: ICONS[t] ?? '⚠' })));
  readonly sites = computed(() => this.options()?.sites ?? []);

  typeF = signal(''); sevF = signal(''); stageF = signal('open'); siteF = signal(''); q = signal('');
  selectedId = signal(''); toast = signal('');
  note = signal(''); rootCause = signal(''); action = signal(''); assignTo = signal('');

  readonly siteRows = computed(() => this.rows().filter((r) => !r.siteName || !siteIdOf(r.siteName) || this.siteScope.matches(r.siteName)));
  /** Rows after every filter except the type chip — the chip counts come from here. */
  private readonly base = computed(() => {
    const sev = this.sevF(), st = this.stageF(), site = this.siteF(), q = this.q().trim().toLowerCase();
    return this.siteRows().filter((r) =>
      (!sev || r.severity === sev) && (!site || r.siteId === site) &&
      (!st || (st === 'open' ? r.open : st === 'breached' ? r.open && r.slaBreached : r.status === st)) &&
      (!q || [r.exceptionNumber, r.assetCode, r.assetName, r.title, r.sourceReference, r.sourceModule, r.exceptionType, r.linkedTransaction?.number, r.assignedTo?.name]
        .some((v) => (v ?? '').toLowerCase().includes(q))));
  });
  readonly baseCount = computed(() => this.base().length);
  readonly chips = computed(() => this.types().map((t) => ({ ...t, n: this.base().filter((r) => r.exceptionType === t.type).length })));
  /** Server order: open first, then severity, newest first. */
  readonly filtered = computed(() => { const t = this.typeF(); return this.base().filter((r) => !t || r.exceptionType === t); });

  readonly kpis = computed(() => {
    const s = this.summary(), v = (n: number | undefined) => (s ? String(n) : '–');
    return [
      { label: 'Open Exceptions', value: v(s?.open), tone: 'purple' },
      { label: 'Critical (open)', value: v(s?.openBySeverity?.['Critical'] ?? 0), tone: 'red' },
      { label: 'SLA Breached', value: v(s?.slaBreached), tone: 'amber' },
      { label: 'Unassigned', value: v(s?.unassigned), tone: 'blue' },
      { label: 'Mean Time to Resolve', value: s?.meanHoursToResolve != null ? this.fmtAge(s.meanHoursToResolve) : '–', tone: 'green' }
    ];
  });
  readonly byStage = computed(() => {
    const s = this.summary();
    const n: Record<string, number | undefined> = s ? {
      Detected: s.detected, Investigating: s.investigating, Assigned: s.assigned, 'Corrective Action': s.correctiveAction,
      Resolved: s.resolved, Closed: s.closed, Dismissed: s.dismissed
    } : {};
    return this.stages().map((st) => ({ stage: st, n: n[st] ?? 0 }));
  });

  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  readonly selTrigger = computed(() => { const s = this.sel(); return s ? this.triggers().find((t) => t.type === s.exceptionType) ?? null : null; });
  /** Activity log of the selected exception, newest first. */
  readonly history = computed(() => [...(this.sel()?.history ?? [])].reverse());

  fmtAge(h: number): string { const t = Math.round(h); return t < 24 ? `${t}h` : `${Math.floor(t / 24)}d ${t % 24}h`; }
  when(iso: string | null | undefined): string { return fmt(iso); }
  stepState(s: McException, i: number): string {
    const at = FLOW.indexOf(s.status);
    if (s.status === 'Dismissed') return 'todo';
    return i < at || s.status === 'Closed' ? 'done' : i === at ? 'cur' : 'todo';
  }
  stageClass(s: string): string {
    return ({ Detected: 'det', Investigating: 'inv', Assigned: 'asg', 'Corrective Action': 'cor', Resolved: 'ver', Closed: 'clo', Dismissed: 'clo' } as Record<string, string>)[s] ?? 'det';
  }
  sevClass(s: string): string { return s.toLowerCase(); }
  icon(t: string): string { return ICONS[t] ?? '⚠'; }
  slaW(r: McException): number { return Math.min(100, Math.max(2, r.slaUsedPercent ?? 0)); }
  isOpenStage(s: string): boolean { return this.openStages().includes(s); }

  load(): void {
    this.loading.set(true); this.error.set('');
    forkJoin({ list: this.api.list({ status: 'all' }), sum: this.api.summary(), opt: this.api.options(), trg: this.api.triggers() }).subscribe({
      next: ({ list, sum, opt, trg }) => {
        this.rows.set(list.items); this.summary.set(sum); this.options.set(opt); this.triggers.set(trg); this.asOf.set(new Date()); this.loading.set(false);
      },
      error: (e) => { this.loading.set(false); this.rows.set([]); this.summary.set(null); this.error.set(mcError(e, 'Could not load the exceptions.')); }
    });
  }
  /** POST /scan runs the detectors now, then the list is reloaded. */
  scan(): void {
    if (this.scanning()) return;
    this.scanning.set(true);
    this.api.scan().subscribe({
      next: (r) => { this.scanning.set(false); this.flash(`Scan done: ${r.raised} raised, ${r.resolved} resolved, ${r.enriched} updated.`); this.load(); },
      error: (e) => { this.scanning.set(false); this.flash(mcError(e, 'The exception scan could not be run.')); }
    });
  }
  view(id: string): void {
    this.selectedId.set(id); this.editing.set(false);
    const s = this.rows().find((r) => r.id === id);
    this.note.set(''); this.rootCause.set(s?.rootCause ?? ''); this.action.set(s?.correctiveAction ?? ''); this.assignTo.set('');
    this.api.get(id).subscribe({ next: (r) => this.rows.update((l) => l.map((x) => (x.id === r.id ? r : x))), error: () => undefined });
  }
  close(): void { this.selectedId.set(''); this.editing.set(false); }
  resetFilters(): void { this.typeF.set(''); this.sevF.set(''); this.stageF.set('open'); this.siteF.set(''); this.q.set(''); }
  pickStage(s: string): void { this.stageF.set(this.stageF() === s ? 'open' : s); this.typeF.set(''); }

  // ---- workflow actions (remarks / root cause / corrective action come from the drawer fields) ----
  private txt(v: string): string | null { return v.trim() || null; }
  investigate(): void { const s = this.sel(); if (s) this.run(this.api.investigate(s.id, this.txt(this.note())), 'moved to Investigating', 'Could not start the investigation.'); }
  assign(): void {
    const s = this.sel(), to = this.assignTo().trim();
    if (!s) return;
    if (!to) { this.flash('Enter a user (username / email) or a team to assign to.'); return; }
    this.run(this.api.assign(s.id, to, this.txt(this.note())), `assigned to ${to}`, 'Could not assign the exception.');
  }
  corrective(): void {
    const s = this.sel(), action = this.action().trim();
    if (!s) return;
    if (!this.rootCause().trim() || !action) { this.flash('Enter the root cause and the corrective action.'); return; }
    this.run(this.api.correctiveAction(s.id, { rootCause: this.rootCause().trim(), correctiveAction: action, remarks: this.txt(this.note()) }), 'corrective action recorded', 'Could not record the corrective action.');
  }
  resolve(): void {
    const s = this.sel(), remarks = this.note().trim();
    if (!s) return;
    if (!remarks) { this.flash('Say how the exception was resolved (Remarks).'); return; }
    if ((s.severity === 'High' || s.severity === 'Critical') && !this.rootCause().trim()) { this.flash(`A ${s.severity} exception needs a root cause to be resolved.`); return; }
    this.run(this.api.resolve(s.id, { remarks, rootCause: this.txt(this.rootCause()), correctiveAction: this.txt(this.action()) }), 'resolved', 'Could not resolve the exception.');
  }
  dismiss(): void {
    const s = this.sel(), reason = this.note().trim();
    if (!s) return;
    if (!reason) { this.flash('Say why the exception is dismissed (Remarks), e.g. false positive.'); return; }
    if (!window.confirm(`Dismiss ${s.exceptionNumber}?`)) return;
    this.run(this.api.dismiss(s.id, reason), 'dismissed', 'Could not dismiss the exception.');
  }
  // ---- edit (PUT /{id}, open exceptions only) and delete (DELETE /{id}, manual + Detected only) ----
  readonly editing = signal(false);
  edit: { title: string; details: string; severity: string; expectedLocation: string; observedLocation: string; slaHours: string | number | null } =
    { title: '', details: '', severity: '', expectedLocation: '', observedLocation: '', slaHours: '' };
  startEdit(): void {
    const s = this.sel();
    if (!s) return;
    this.edit = {
      title: s.title, details: s.details ?? '', severity: s.severity, expectedLocation: s.expectedLocation ?? '',
      observedLocation: s.observedLocation ?? '', slaHours: s.slaHours != null ? String(s.slaHours) : ''
    };
    this.editing.set(true);
  }
  cancelEdit(): void { this.editing.set(false); }
  saveEdit(): void {
    const s = this.sel(), e = this.edit;
    if (!s) return;
    if (!e.title.trim()) { this.flash('The title cannot be empty.'); return; }
    const rawSla = String(e.slaHours ?? '').trim(); // a number input may hand back a number
    const sla = rawSla ? Number(rawSla) : null;
    if (sla !== null && (!Number.isInteger(sla) || sla < 1 || sla > 2160)) { this.flash('The SLA must be a whole number of hours between 1 and 2160.'); return; }
    // Only changed fields are sent (null = unchanged); an empty string clears an optional text.
    const changed = (now: string, was: string | null): string | null => (now.trim() === (was ?? '').trim() ? null : now.trim());
    const body = {
      title: changed(e.title, s.title), details: changed(e.details, s.details), severity: e.severity && e.severity !== s.severity ? e.severity : null,
      expectedLocation: changed(e.expectedLocation, s.expectedLocation), observedLocation: changed(e.observedLocation, s.observedLocation),
      slaHours: sla !== null && sla !== s.slaHours ? sla : null
    };
    if (Object.values(body).every((v) => v === null)) { this.editing.set(false); this.flash('No changes to save.'); return; }
    this.run(this.api.update(s.id, body), 'updated', 'Could not update the exception.', () => this.editing.set(false));
  }
  canDelete(s: McException): boolean { return s.manual && s.status === 'Detected'; }
  deleteException(): void {
    const s = this.sel();
    if (!s || this.busy()) return;
    if (!window.confirm(`Delete ${s.exceptionNumber}? This cannot be undone.`)) return;
    this.busy.set(true);
    this.api.remove(s.id).subscribe({
      next: () => {
        this.busy.set(false); this.selectedId.set(''); this.editing.set(false);
        this.rows.update((l) => l.filter((x) => x.id !== s.id));
        this.api.summary().subscribe({ next: (sum) => this.summary.set(sum), error: () => undefined });
        this.flash(`${s.exceptionNumber} deleted.`);
      },
      error: (err) => { this.busy.set(false); this.flash(mcError(err, 'Could not delete the exception.')); }
    });
  }
  closeException(): void { const s = this.sel(); if (s) this.run(this.api.close(s.id, this.txt(this.note())), 'closed', 'Could not close the exception.'); }
  reopen(): void {
    const s = this.sel(), reason = this.note().trim();
    if (!s) return;
    if (!reason) { this.flash('Say why the exception is reopened (Remarks).'); return; }
    this.run(this.api.reopen(s.id, reason), 'reopened', 'Could not reopen the exception.');
  }
  private run(call: Observable<McException>, verb: string, fail: string, done?: () => void): void {
    this.busy.set(true);
    call.subscribe({
      next: (r) => {
        this.busy.set(false); this.note.set(''); this.assignTo.set(''); done?.();
        this.rows.update((l) => l.map((x) => (x.id === r.id ? r : x)));
        this.api.summary().subscribe({ next: (s) => this.summary.set(s), error: () => undefined });
        this.flash(`${r.exceptionNumber} ${verb}.`);
      },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, fail)); }
    });
  }

  exportCsv(): void {
    const rows = this.filtered();
    const head = ['Exception ID', 'Type', 'Severity', 'Status', 'Asset ID', 'Asset Name', 'Title', 'Site', 'Expected Location', 'Observed Location', 'Source', 'Reference',
      'Linked Transaction', 'Detected At', 'Occurrences', 'Assigned To', 'SLA Due', 'SLA Breached', 'Root Cause', 'Corrective Action', 'Resolved By', 'Resolution'];
    const esc = (v: string | number | boolean | null | undefined): string => { let s = String(v ?? ''); if (/^[=+\-@]/.test(s)) s = "'" + s; return `"${s.replace(/"/g, '""')}"`; };
    const lines = [head, ...rows.map((r) => [r.exceptionNumber, r.exceptionType, r.severity, r.status, r.assetCode, r.assetName, r.title, r.siteName, r.expectedLocation,
      r.observedLocation, r.sourceModule, r.sourceReference, r.linkedTransaction ? `${r.linkedTransaction.type} ${r.linkedTransaction.number ?? ''}` : '', r.detectedAt,
      r.occurrences, r.assignedTo?.name, r.dueAt, r.slaBreached ? 'Yes' : 'No', r.rootCause, r.correctiveAction, r.resolvedBy, r.resolution])]
      .map((l) => l.map(esc).join(','));
    const url = URL.createObjectURL(new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url; a.download = 'movement-custody-exceptions.csv'; a.click();
    URL.revokeObjectURL(url);
    this.flash(`Exported ${rows.length} exceptions.`);
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
}
