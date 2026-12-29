import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule, CalendarDays, Check, CheckCircle, ChevronLeft, ChevronRight, CircleCheck, Clock, ClipboardCheck, Download, Eye,
  FileText, Info, Layers, Plus, Search, Settings, ShieldCheck, Upload, Wrench, X
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { FindingScreenApi, InspectionApi, apiErrorMessage, bulkMessage, pastIso } from '../shared/inspection-api';
import { FindingEvidence, InspectionFinding } from '../shared/inspection.models';
import { findingHistory } from '../findings/finding-history';
import { Pager, downloadCsv, fmtDate, fmtDateTime, initials, isoDay } from '../shared/insp-utils';

type ListTab = 'pending' | 'closed' | 'history';
type PanelTab = 'Details' | 'Corrective Action' | 'Verification' | 'History';
type Outcome = 'verified' | 'not' | 'partial';
/** POST /verify `result` per outcome. */
const RESULT: Record<Outcome, string> = { verified: 'Verified', not: 'NotVerified', partial: 'Partial' };

/** Waiting for verification: action completed / Pending Verification, not closed. */
function awaitingVerification(f: InspectionFinding): boolean {
  return f.status !== 'Closed' && (f.status === 'Pending Verification' || f.actionStatus === 'Completed');
}

/** Inspection Findings - Verification: verify corrective actions and close (or reopen) findings. */
@Component({
  selector: 'app-insp-findings-verification',
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './findings-verification.html',
  styleUrls: ['../shared/insp-page.css', './findings-verification.css']
})
export class FindingVerificationPage {
  private readonly api = inject(InspectionApi);
  private readonly screen = inject(FindingScreenApi);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Date range chosen in the header: findings raised in it. */
  private readonly dateScope = inject(DateScopeService);
  readonly icons = {
    CalendarDays, Check, CheckCircle, ChevronLeft, ChevronRight, CircleCheck, Clock, ClipboardCheck, Download, Eye, FileText, Info,
    Layers, Plus, Search, Settings, ShieldCheck, Upload, Wrench, X
  };
  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;
  readonly initials = initials;
  readonly panelTabs: PanelTab[] = ['Details', 'Corrective Action', 'Verification', 'History'];
  readonly severities = ['Critical', 'High', 'Medium', 'Low'];

  readonly findings = this.api.findings;
  /** Findings at the site chosen in the header */
  readonly scoped = this.api.scopedFindings;
  pager = new Pager(5);
  readonly pageSize = signal(5);

  readonly tab = signal<ListTab>('pending');
  readonly panelTab = signal<PanelTab>('Verification');
  readonly search = signal('');
  readonly severity = signal('');
  readonly assignee = signal('');
  readonly page = signal(1);
  readonly selectedId = signal<string | null>(null);
  readonly checked = signal<Set<string>>(new Set());
  readonly toast = signal<string | null>(null);
  readonly saving = signal(false);
  private toastTimer?: ReturnType<typeof setTimeout>;

  // Verification form
  readonly outcome = signal<Outcome>('verified');
  verifiedBy = '';
  verifiedAt = this.nowLocal();
  remarks = '';
  /** Evidence ids uploaded (stage Verification) for the verification being recorded. */
  readonly addedEvidence = signal<string[]>([]);
  readonly uploading = signal(false);

  readonly pending = computed(() => this.scoped().filter(awaitingVerification));
  readonly closedList = computed(() => this.scoped().filter((f) => f.status === 'Closed'));

  readonly kpis = computed(() => {
    // Server tiles (GET /summary) while the header is unscoped; otherwise count the scoped list.
    const server = this.screen.summary()?.verification;
    if (server) {
      return {
        total: server.totalFindings, done: server.actionsCompleted, pend: server.pendingVerification, closed: server.verifiedClosed,
        rate: Math.round(server.verificationRate * 10) / 10, avg: Math.round((server.averageVerificationDays ?? 0) * 10) / 10
      };
    }
    const all = this.scoped();
    const closed = all.filter((f) => f.status === 'Closed').length;
    const pend = this.pending().length;
    const done = closed + pend;
    const total = all.length;
    const times: number[] = [];
    for (const f of all) {
      const last = f.verifications?.at(-1);
      if (last && f.actionCompletedAt) times.push((Date.parse(last.verifiedAt) - Date.parse(f.actionCompletedAt)) / 86400000);
    }
    const avg = times.filter((t) => t >= 0 && isFinite(t));
    return {
      total,
      done,
      pend,
      closed,
      rate: done ? Math.round((closed / done) * 1000) / 10 : 0,
      avg: avg.length ? Math.round((avg.reduce((a, b) => a + b, 0) / avg.length) * 10) / 10 : 0
    };
  });

  readonly assignees = computed(() => {
    const s = new Set<string>(this.screen.options()?.assignees ?? []);
    this.findings.items().forEach((f) => (f.assignedTo || f.owner) && s.add(f.assignedTo || f.owner));
    return [...s].sort();
  });

  readonly base = computed(() => (this.tab() === 'pending' ? this.pending() : this.tab() === 'closed' ? this.closedList() : []));

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const sev = this.severity();
    const as = this.assignee();
    return this.base().filter((f) => {
      if (sev && f.severity !== sev) return false;
      if (as && this.assigneeOf(f) !== as) return false;
      if (!q) return true;
      return [f.findingCode, f.title, f.assetCode, f.assetName, f.inspectionCode, f.correctiveAction].some((v) => (v ?? '').toLowerCase().includes(q));
    });
  });

  readonly rows = computed(() => {
    const all = this.filtered();
    if (this.pager.size !== this.pageSize()) this.pager = new Pager(this.pageSize());
    this.pager.page = Math.min(this.page(), this.pager.pages(all.length));
    return this.pager.slice(all);
  });

  /** Verification records of the scoped findings (server `verifications`), newest first. */
  readonly history = computed(() =>
    this.scoped()
      .flatMap((f) =>
        (f.verifications ?? []).map((v) => ({
          code: f.findingCode,
          at: v.verifiedAt,
          by: v.verifiedBy,
          text: `${this.resultLabel(v.result)}${v.remarks ? `. ${v.remarks}` : ''}`
        }))
      )
      .sort((a, b) => b.at.localeCompare(a.at))
  );

  readonly selected = computed(() => this.scoped().find((f) => f.id === this.selectedId()) ?? null);
  /** GET /{id}/history for the History tab. */
  readonly selectedActivity = findingHistory(() => this.selected(), (m) => this.flash(m)).entries;
  readonly canVerify = computed(() => {
    const f = this.selected();
    return !!f && awaitingVerification(f);
  });

  constructor() {
    this.api.findings.load();
    this.screen.loadSummary();
    this.screen.loadOptions();
    // a new header site resets paging and the bulk selection
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.checked.set(new Set());
      });
    });
    effect(() => {
      const rows = this.filtered();
      const id = this.selectedId();
      if (this.tab() !== 'history' && rows.length && (!id || !rows.some((f) => f.id === id))) this.select(rows[0]!);
    });
  }

  resultLabel(result: string): string {
    return this.screen.options()?.verificationResults.find((r) => r.value === result)?.label ?? result;
  }

  assigneeOf(f: InspectionFinding): string {
    return f.assignedTo || f.owner || '';
  }

  shortName(n: string): string {
    const p = n.trim().split(/\s+/);
    return p.length > 1 ? `${p[0]} ${p[p.length - 1]![0]}.` : n;
  }

  private nowLocal(): string {
    const d = new Date();
    return `${isoDay(d)}T${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
  }

  setTab(t: ListTab): void {
    this.tab.set(t);
    this.page.set(1);
    this.checked.set(new Set());
  }

  setFilter(kind: 'search' | 'severity' | 'assignee', v: string): void {
    this[kind].set(v);
    this.page.set(1);
  }

  pageCount(): number {
    return this.pager.pages(this.filtered().length);
  }

  goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  setPageSize(n: number | string): void {
    this.pageSize.set(Number(n));
    this.page.set(1);
  }

  select(f: InspectionFinding): void {
    this.selectedId.set(f.id);
    this.outcome.set('verified');
    this.remarks = '';
    this.verifiedAt = this.nowLocal();
    this.verifiedBy = f.verifierName || this.currentUser();
    this.addedEvidence.set([]);
  }

  view(f: InspectionFinding): void {
    this.select(f);
    this.panelTab.set('Verification');
  }

  startVerification(): void {
    const f = this.pending()[0];
    if (!f) return this.flash('No findings are pending verification.');
    this.setTab('pending');
    this.view(f);
  }

  currentUser(): string {
    return this.screen.currentUser();
  }

  verifiers(): string[] {
    const s = new Set<string>([...this.assignees(), ...(this.screen.options()?.owners ?? [])]);
    const me = this.currentUser();
    if (me) s.add(me);
    if (this.verifiedBy) s.add(this.verifiedBy);
    return [...s].sort();
  }

  isChecked(id: string): boolean {
    return this.checked().has(id);
  }

  toggle(id: string): void {
    this.checked.update((s) => {
      const n = new Set(s);
      n.has(id) ? n.delete(id) : n.add(id);
      return n;
    });
  }

  allChecked(): boolean {
    const r = this.rows();
    return !!r.length && r.every((f) => this.checked().has(f.id));
  }

  toggleAll(): void {
    const all = this.allChecked();
    this.checked.update((s) => {
      const n = new Set(s);
      this.rows().forEach((f) => (all ? n.delete(f.id) : n.add(f.id)));
      return n;
    });
  }

  thumbs(f: InspectionFinding): { name: string; url: string | null; video: boolean }[] {
    return (f.evidenceItems ?? []).map((e: FindingEvidence) => ({
      name: e.caption || e.fileName,
      url: e.mediaType !== 'Video' && /^(https?:|data:|\/|assets\/)/.test(e.url) ? e.url : null,
      video: e.mediaType === 'Video'
    }));
  }

  /** Uploads after-action evidence (stage Verification); its ids go with the verification. */
  addEvidence(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const files = Array.from(input.files ?? []).slice(0, 10);
    input.value = '';
    const f = this.selected();
    if (!f || !files.length) return;
    const before = new Set((f.evidenceItems ?? []).map((e) => e.evidenceId));
    this.uploading.set(true);
    this.screen
      .uploadEvidence(f.id, files, { stage: 'Verification', captureDevice: 'Web', capturedBy: this.verifiedBy || this.currentUser() })
      .subscribe({
        next: (saved) => {
          this.uploading.set(false);
          const added = (saved.evidenceItems ?? []).filter((e) => !before.has(e.evidenceId)).map((e) => e.evidenceId);
          this.addedEvidence.update((a) => [...a, ...added]);
          this.flash(`${files.length} file(s) uploaded.`);
        },
        error: (e) => {
          this.uploading.set(false);
          this.flash(apiErrorMessage(e));
        }
      });
  }

  /** POST /{id}/verify */
  submit(): void {
    const f = this.selected();
    if (!f || !this.canVerify()) return;
    const o = this.outcome();
    if (o !== 'verified' && !this.remarks.trim()) return this.flash('Add remarks explaining why the finding is not fully verified.');
    const by = this.verifiedBy || this.currentUser();
    if (!by) return this.flash('Choose who verified the action.');
    this.saving.set(true);
    this.screen
      .verify(f.id, { result: RESULT[o], verifiedBy: by, verifiedAt: pastIso(this.verifiedAt), remarks: this.remarks.trim(), evidenceIds: this.addedEvidence() })
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.remarks = '';
          this.addedEvidence.set([]);
          this.flash(o === 'verified' ? `${f.findingCode} verified and closed.` : `${f.findingCode} sent back for further action.`);
        },
        error: (e) => {
          this.saving.set(false);
          this.flash(apiErrorMessage(e));
        }
      });
  }

  /** POST /bulk-verify (Verified, by the signed-in user, now). */
  bulkVerify(): void {
    const targets = this.pending().filter((f) => this.checked().has(f.id));
    if (!targets.length) return this.flash('Select pending findings to verify.');
    const by = this.currentUser();
    if (!by) return this.flash('Sign in again to record a verifier.');
    this.saving.set(true);
    this.screen.bulkVerify({ ids: targets.map((f) => f.id), result: 'Verified', verifiedBy: by, verifiedAt: new Date().toISOString() }).subscribe({
      next: (rows) => {
        this.saving.set(false);
        this.checked.set(new Set());
        this.flash(bulkMessage(rows, 'verified and closed', (id) => this.api.findings.byId(id)?.findingCode ?? id));
      },
      error: (e) => {
        this.saving.set(false);
        this.flash(apiErrorMessage(e));
      }
    });
  }

  export(): void {
    const rows = (this.tab() === 'history' ? [] : this.filtered()).map((f) => ({
      'Finding ID': f.findingCode, Inspection: f.inspectionCode, Finding: f.title, 'Corrective Action': f.correctiveAction,
      Status: f.status ?? '', 'Assigned To': this.assigneeOf(f)
    }));
    const hist = this.tab() === 'history' ? this.history().map((h) => ({ 'Finding ID': h.code, When: h.at, By: h.by, Event: h.text })) : rows;
    if (!hist.length) return this.flash('Nothing to export.');
    downloadCsv(`findings-verification-${isoDay(new Date())}.csv`, hist);
  }

  flash(message: string): void {
    this.toast.set(message);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 3000);
  }
}
