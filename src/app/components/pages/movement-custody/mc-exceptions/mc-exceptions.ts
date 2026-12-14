import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { SiteScopeService, siteIdOf } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError } from '../mc-api';
import { ExceptionsApi, McException, McExceptionOptions, McExceptionSummary } from './exceptions.api';

interface Hist { at: string; by: string; text: string; }

const STAGES = ['Open', 'Acknowledged', 'Resolved'];
const SEVERITIES = ['Critical', 'High', 'Medium', 'Low'];
const HOUR = 3_600_000;
/** What raises each exception type (from the service documentation); types not listed show '–'. */
const TRIGGERS: Record<string, { icon: string; trigger: string }> = {
  'Unauthorized Exit': { icon: '🚪', trigger: 'Asset left through an exit gate without an approved movement' },
  'Geofence Breach': { icon: '⛔', trigger: 'Asset crossed a geofence it should not cross' },
  'Location Lost': { icon: '⏱', trigger: 'Tracking lost the asset (no location signal)' },
  'Missing Asset': { icon: '❓', trigger: 'Asset not found during an audit' }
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
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(ExceptionsApi);

  constructor() { this.load(); }

  readonly stages = STAGES;
  readonly severities = SEVERITIES;
  readonly rows = signal<McException[]>([]);
  readonly summary = signal<McExceptionSummary | null>(null);
  readonly options = signal<McExceptionOptions | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly asOf = signal(new Date());
  readonly asOfLabel = computed(() => fmt(this.asOf().toISOString()));

  readonly types = computed(() => (this.options()?.types ?? []).map((t) => ({ type: t, icon: TRIGGERS[t]?.icon ?? '⚠', trigger: TRIGGERS[t]?.trigger ?? '–' })));
  readonly sites = computed(() => [...new Set(this.rows().map((r) => r.location).filter((l): l is string => !!l))].sort());

  typeF = signal(''); sevF = signal(''); stageF = signal('open'); siteF = signal(''); q = signal('');
  selectedId = signal(''); toast = signal('');
  note = signal('');

  readonly siteRows = computed(() => this.rows().filter((r) => !r.location || !siteIdOf(r.location) || this.siteScope.matches(r.location)));
  /** Rows after every filter except the type chip — the chip counts come from here. */
  private readonly base = computed(() => {
    const sev = this.sevF(), st = this.stageF(), site = this.siteF(), q = this.q().trim().toLowerCase();
    return this.siteRows().filter((r) =>
      (!sev || r.severity === sev) && (!site || r.location === site) &&
      (!st || (st === 'open' ? r.status !== 'Resolved' : r.status === st)) &&
      (!q || [r.exceptionNumber, r.assetCode, r.assetName, r.title, r.sourceReference, r.sourceModule, r.exceptionType].some((v) => (v ?? '').toLowerCase().includes(q))));
  });
  readonly baseCount = computed(() => this.base().length);
  readonly chips = computed(() => this.types().map((t) => ({ ...t, n: this.base().filter((r) => r.exceptionType === t.type).length })));
  readonly filtered = computed(() => {
    const t = this.typeF();
    const rank = (s: string): number => { const i = SEVERITIES.indexOf(s); return i < 0 ? 9 : i; };
    return this.base().filter((r) => !t || r.exceptionType === t)
      .sort((a, b) => (a.status === 'Resolved' ? 1 : 0) - (b.status === 'Resolved' ? 1 : 0) || rank(a.severity) - rank(b.severity) || b.detectedAt.localeCompare(a.detectedAt));
  });

  readonly open = computed(() => this.siteRows().filter((r) => r.status !== 'Resolved'));
  readonly kpis = computed(() => {
    const s = this.summary(), open = this.open();
    const avg = open.length ? open.reduce((t, r) => t + this.ageH(r), 0) / open.length : 0;
    const v = (n: number | undefined) => (s ? String(n) : '–');
    return [
      { label: 'Open Exceptions', value: v(s?.open), tone: 'purple' },
      { label: 'Critical (not resolved)', value: String(open.filter((r) => r.severity === 'Critical').length), tone: 'red' },
      { label: 'Acknowledged', value: v(s?.acknowledged), tone: 'amber' },
      { label: 'Average Age (not resolved)', value: open.length ? this.fmtAge(avg) : '–', tone: 'blue' },
      { label: 'Resolved', value: v(s?.resolved), tone: 'green' }
    ];
  });
  readonly byStage = computed(() => {
    const s = this.summary();
    return STAGES.map((st) => ({ stage: st, n: s ? (st === 'Open' ? s.open : st === 'Acknowledged' ? s.acknowledged : s.resolved) : 0 }));
  });

  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  readonly selType = computed(() => { const s = this.sel(); return s ? TRIGGERS[s.exceptionType]?.trigger ?? '–' : '–'; });
  readonly history = computed<Hist[]>(() => {
    const s = this.sel();
    if (!s) return [];
    const out: Hist[] = [{ at: fmt(s.detectedAt), by: `${s.sourceModule}${s.sourceReference ? ' · ' + s.sourceReference : ''}`, text: `Exception raised: ${s.exceptionType} (${s.severity})` }];
    if (s.occurrences > 1) out.push({ at: fmt(s.lastDetectedAt), by: s.sourceModule, text: `Detected again – ${s.occurrences} occurrences` });
    if (s.acknowledgedAt) out.push({ at: fmt(s.acknowledgedAt), by: s.acknowledgedBy ?? '–', text: 'Acknowledged' });
    if (s.resolvedAt) out.push({ at: fmt(s.resolvedAt), by: s.resolvedBy ?? '–', text: `Resolved – ${s.resolution ?? ''}` });
    return out.reverse();
  });

  ageH(r: McException): number { const end = r.resolvedAt ? new Date(r.resolvedAt).getTime() : this.asOf().getTime(); return Math.max(0, (end - new Date(r.detectedAt).getTime()) / HOUR); }
  fmtAge(h: number): string { const t = Math.round(h); return t < 24 ? `${t}h` : `${Math.floor(t / 24)}d ${t % 24}h`; }
  when(iso: string | null | undefined): string { return fmt(iso); }
  stageIdx(s: string): number { return STAGES.indexOf(s); }
  stageClass(s: string): string { return s === 'Open' ? 'det' : s === 'Acknowledged' ? 'inv' : 'clo'; }
  sevClass(s: string): string { return s.toLowerCase(); }
  icon(t: string): string { return TRIGGERS[t]?.icon ?? '⚠'; }

  load(): void {
    this.loading.set(true); this.error.set('');
    forkJoin({ rows: this.api.list(), sum: this.api.summary(), opt: this.api.options() }).subscribe({
      next: ({ rows, sum, opt }) => { this.rows.set(rows); this.summary.set(sum); this.options.set(opt); this.asOf.set(new Date()); this.loading.set(false); },
      error: (e) => { this.loading.set(false); this.rows.set([]); this.summary.set(null); this.error.set(mcError(e, 'Could not load the exceptions.')); }
    });
  }
  view(id: string): void { this.selectedId.set(id); this.note.set(''); }
  close(): void { this.selectedId.set(''); }
  resetFilters(): void { this.typeF.set(''); this.sevF.set(''); this.stageF.set('open'); this.siteF.set(''); this.q.set(''); }
  pickStage(s: string): void { this.stageF.set(s); this.typeF.set(''); }

  acknowledge(): void {
    const s = this.sel();
    if (!s) return;
    this.busy.set(true);
    this.api.acknowledge(s.id, this.note().trim()).subscribe({
      next: (r) => this.applied(r, `${r.exceptionNumber} acknowledged.`),
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'Could not acknowledge the exception.')); }
    });
  }
  resolve(): void {
    const s = this.sel(), txt = this.note().trim();
    if (!s) return;
    if (!txt) { this.flash('Say how the exception was resolved.'); return; }
    this.busy.set(true);
    this.api.resolve(s.id, txt).subscribe({
      next: (r) => this.applied(r, `${r.exceptionNumber} resolved.`),
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'Could not resolve the exception.')); }
    });
  }
  private applied(r: McException, msg: string): void {
    this.busy.set(false); this.note.set('');
    this.rows.update((l) => l.map((x) => (x.id === r.id ? r : x)));
    this.api.summary().subscribe({ next: (s) => this.summary.set(s), error: () => undefined });
    this.flash(msg);
  }
  exportCsv(): void {
    const rows = this.filtered();
    const head = ['Exception ID', 'Type', 'Severity', 'Status', 'Asset ID', 'Asset Name', 'Title', 'Location', 'Source', 'Reference', 'Detected At', 'Occurrences', 'Acknowledged By', 'Resolved By', 'Resolution'];
    const esc = (v: string | number | null | undefined): string => { let s = String(v ?? ''); if (/^[=+\-@]/.test(s)) s = "'" + s; return `"${s.replace(/"/g, '""')}"`; };
    const lines = [head, ...rows.map((r) => [r.exceptionNumber, r.exceptionType, r.severity, r.status, r.assetCode, r.assetName, r.title, r.location, r.sourceModule, r.sourceReference, r.detectedAt, r.occurrences, r.acknowledgedBy, r.resolvedBy, r.resolution])]
      .map((l) => l.map(esc).join(','));
    const url = URL.createObjectURL(new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url; a.download = 'movement-custody-exceptions.csv'; a.click();
    URL.revokeObjectURL(url);
    this.flash(`Exported ${rows.length} exceptions.`);
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2600); }
}
