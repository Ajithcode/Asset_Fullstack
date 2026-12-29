import { Component, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule,
  Calendar,
  CalendarCheck,
  ChevronLeft,
  ChevronRight,
  CircleCheck,
  Clock,
  Download,
  FileSearch,
  History,
  Info,
  List,
  PenLine,
  Pencil,
  Plus,
  Search,
  Settings,
  ShieldCheck,
  Stamp,
  Trash2,
  User,
  Users,
  Wrench,
  X,
  ClipboardCheck,
  ScrollText
} from 'lucide-angular';
import { AuthService, DateScopeService } from 'shared-ui';
import { InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { InspectionFinding } from '../shared/inspection.models';
import { Pager, downloadCsv, fmtDateTime, initials, pillClass } from '../shared/insp-utils';
import { StampSeal } from '../signatures-stamps/stamp-seal';
import { findingHistory } from '../findings/finding-history';
import { printElement } from '../checklists/checklist-utils';

type SignState = 'Signed' | 'Partial' | 'Pending';
const REMARK_MAX = 500;

@Component({
  selector: 'app-insp-finding-signoff',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, StampSeal],
  templateUrl: './finding-signoff.html',
  styleUrls: ['../shared/insp-page.css', './finding-signoff.css']
})
export class FindingSignoffPage implements OnInit {
  private readonly api = inject(InspectionApi);
  private readonly auth = inject(AuthService);
  readonly store = this.api.findings;
  /** Date range chosen in the header: findings raised in it (the Signature Log by the time of each signature). */
  private readonly dateScope = inject(DateScopeService);
  private readonly dated = computed(() => this.api.scopedFindings());

  constructor() {
    // a new header date range resets paging and the bulk selection
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.pager.page = 1;
        this.checked.set(new Set());
      });
    });
  }

  readonly icons = {
    Calendar, CalendarCheck, ChevronLeft, ChevronRight, CircleCheck, Clock, Download, FileSearch, History, Info, List, PenLine, Pencil,
    Plus, Search, Settings, ShieldCheck, Stamp, Trash2, User, Users, Wrench, X, ClipboardCheck, ScrollText
  };
  readonly pillClass = pillClass;
  readonly fmtDateTime = fmtDateTime;
  readonly initials = initials;
  readonly remarkMax = REMARK_MAX;
  readonly pager = new Pager(8);

  readonly tab = signal<'findings' | 'log'>('findings');
  readonly dtab = signal<'details' | 'action' | 'sign' | 'history'>('sign');
  readonly search = signal('');
  readonly statusFilter = signal('');
  readonly signerFilter = signal('');
  readonly selectedId = signal<string | null>(null);
  readonly detailOpen = signal(true);
  readonly checked = signal<Set<string>>(new Set());
  readonly toast = signal<string | null>(null);
  /** Draft remarks for the selected finding (saved with Save / Update). */
  readonly remarks = signal<{ id: string; text: string } | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnInit(): void {
    this.store.load();
  }

  state(f: InspectionFinding): SignState {
    const a = !!f.inspectorSignedAt, b = !!f.verifierSignedAt;
    return a && b ? 'Signed' : a || b ? 'Partial' : 'Pending';
  }

  stateLabel(f: InspectionFinding): string {
    const s = this.state(f);
    return s === 'Partial' ? 'Partially Signed' : s;
  }

  statePill(f: InspectionFinding): string {
    const s = this.state(f);
    return s === 'Signed' ? 'pill pill--green' : s === 'Partial' ? 'pill pill--blue' : 'pill pill--amber';
  }

  /** Latest signer / date shown in the table. */
  signedBy(f: InspectionFinding): string {
    return (f.verifierSignedAt ? f.verifierName : f.inspectorSignedAt ? f.inspectorName : '') || '';
  }

  signedAt(f: InspectionFinding): string | null {
    return f.verifierSignedAt || f.inspectorSignedAt || null;
  }

  shortName(n: string | undefined): string {
    const p = (n ?? '').trim().split(/\s+/).filter(Boolean);
    return p.length > 1 ? `${p[0]} ${p[p.length - 1]![0]}.` : (p[0] ?? '');
  }

  readonly signers = computed(() =>
    [...new Set(this.store.items().flatMap((f) => [f.inspectorSignedAt ? f.inspectorName : '', f.verifierSignedAt ? f.verifierName : '']).filter((n): n is string => !!n))].sort()
  );

  readonly kpis = computed(() => {
    const rows = this.dated();
    const total = rows.length;
    const signed = rows.filter((f) => this.state(f) === 'Signed').length;
    const pct = (n: number) => (total ? `${((n / total) * 100).toFixed(1)}%` : '0%');
    return {
      total,
      signed,
      signedPct: pct(signed),
      pending: rows.filter((f) => this.state(f) !== 'Signed').length,
      closedSigned: rows.filter((f) => f.status === 'Closed' && this.state(f) === 'Signed').length,
      stamped: rows.filter((f) => !!f.stampedAt).length,
      completion: total ? `${((rows.filter((f) => !!f.inspectorSignedAt).length / total) * 100).toFixed(1)}%` : '0%'
    };
  });

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const st = this.statusFilter();
    const who = this.signerFilter();
    return this.dated()
      .filter(
        (f) =>
          (!q || `${f.findingCode} ${f.title} ${f.inspectionCode} ${f.assetName} ${f.inspectorName} ${f.verifierName}`.toLowerCase().includes(q)) &&
          (!st || this.stateLabel(f) === st) &&
          (!who || f.inspectorName === who || f.verifierName === who)
      )
      .sort((a, b) => b.findingCode.localeCompare(a.findingCode));
  });

  readonly selected = computed(() => this.store.items().find((f) => f.id === this.selectedId()) ?? this.filtered().at(0) ?? null);
  /** GET /api/inspection-findings/{id}/history for the History tab. */
  readonly history = findingHistory(() => this.selected(), (m) => this.flash(m)).entries;

  readonly allChecked = computed(() => {
    const page = this.pager.slice(this.filtered());
    return page.length > 0 && page.every((f) => this.checked().has(f.id));
  });

  /** Every individual signature / stamp event, newest first (Signature Log tab). */
  readonly log = computed(() => {
    const out: { f: InspectionFinding; who: string; role: string; kind: string; at: string }[] = [];
    for (const f of this.store.items()) {
      if (f.inspectorSignedAt) out.push({ f, who: f.inspectorName ?? '', role: f.inspectorRole ?? 'Inspector', kind: 'Inspector signature', at: f.inspectorSignedAt });
      if (f.verifierSignedAt) out.push({ f, who: f.verifierName ?? '', role: f.verifierRole ?? 'Verifier', kind: 'Verifier signature', at: f.verifierSignedAt });
      if (f.stampedAt) out.push({ f, who: f.verifierName ?? '', role: f.verifierRole ?? '', kind: 'Official stamp', at: f.stampedAt });
    }
    return out.sort((a, b) => b.at.localeCompare(a.at)).filter((e) => {
      const q = this.search().trim().toLowerCase();
      return this.dateScope.matches(e.at) && (!q || `${e.f.findingCode} ${e.who} ${e.kind}`.toLowerCase().includes(q));
    });
  });

  remarkText(f: InspectionFinding): string {
    const r = this.remarks();
    return r && r.id === f.id ? r.text : (f.signRemarks ?? '');
  }

  setRemarks(f: InspectionFinding, text: string): void {
    this.remarks.set({ id: f.id, text: text.slice(0, REMARK_MAX) });
  }

  get dirty(): boolean {
    const f = this.selected();
    const r = this.remarks();
    return !!f && !!r && r.id === f.id && r.text !== (f.signRemarks ?? '');
  }

  select(f: InspectionFinding): void {
    this.selectedId.set(f.id);
    this.detailOpen.set(true);
  }

  resetPage(): void {
    this.pager.page = 1;
  }

  pageButtons(total: number): number[] {
    const last = this.pager.pages(total);
    if (last <= 7) return this.pager.pageList(total);
    const cur = this.pager.page;
    const start = Math.max(1, Math.min(cur - 2, last - 5));
    const end = Math.min(last - 1, start + 4);
    const out: number[] = [];
    for (let p = start; p <= end; p++) out.push(p);
    if (start > 1) out.unshift(...(start > 2 ? [1, 0] : [1]));
    if (end < last - 1) out.push(0);
    out.push(last);
    return out;
  }

  isChecked(id: string): boolean {
    return this.checked().has(id);
  }

  toggleCheck(id: string): void {
    const s = new Set(this.checked());
    s.has(id) ? s.delete(id) : s.add(id);
    this.checked.set(s);
  }

  toggleAll(): void {
    const all = this.allChecked();
    const s = new Set(this.checked());
    this.pager.slice(this.filtered()).forEach((f) => (all ? s.delete(f.id) : s.add(f.id)));
    this.checked.set(s);
  }

  // ===== Signing =====
  private me(): string {
    return this.auth.getUser()?.userName || 'Current User';
  }

  private patch(f: InspectionFinding, changes: Partial<InspectionFinding>, msg: string): void {
    this.store.save({ ...f, ...changes }).subscribe({
      next: () => this.flash(msg),
      error: (e) => this.flash(apiErrorMessage(e))
    });
  }

  signInspector(f: InspectionFinding): void {
    const name = f.inspectorName || f.assignedTo || this.me();
    this.patch(f, { inspectorName: name, inspectorRole: f.inspectorRole || 'Inspector', inspectorSignedAt: new Date().toISOString() }, `${f.findingCode} signed by ${name}.`);
  }

  signVerifier(f: InspectionFinding): void {
    const user = this.auth.getUser();
    this.patch(
      f,
      { verifierName: this.me(), verifierRole: user?.roleName || 'Verifier', verifierSignedAt: new Date().toISOString() },
      `${f.findingCode} verified by ${this.me()}.`
    );
  }

  clearInspector(f: InspectionFinding): void {
    this.patch(f, { inspectorSignedAt: null }, 'Inspector signature removed.');
  }

  clearVerifier(f: InspectionFinding): void {
    this.patch(f, { verifierSignedAt: null, verifierName: '', verifierRole: '', stampedAt: null, stampName: '' }, 'Verifier signature removed.');
  }

  applyStamp(f: InspectionFinding): void {
    if (!f.verifierSignedAt) {
      this.flash('The verifier must sign before the stamp is applied.');
      return;
    }
    this.patch(f, { stampName: 'Facilities Management', stampedAt: new Date().toISOString() }, 'Official stamp applied.');
  }

  clearStamp(f: InspectionFinding): void {
    this.patch(f, { stampName: '', stampedAt: null }, 'Official stamp removed.');
  }

  saveRemarks(f: InspectionFinding): void {
    const text = this.remarkText(f);
    this.store.save({ ...f, signRemarks: text }).subscribe({
      next: () => {
        this.remarks.set(null);
        this.flash(`${f.findingCode} updated.`);
      },
      error: (e) => this.flash(apiErrorMessage(e))
    });
  }

  bulkSign(): void {
    const targets = this.store.items().filter((f) => this.checked().has(f.id) && !f.inspectorSignedAt);
    if (!this.checked().size) return this.flash('Select one or more findings first.');
    if (!targets.length) return this.flash('The selected findings are already signed.');
    let done = 0;
    for (const f of targets) {
      this.store.save({ ...f, inspectorName: f.inspectorName || f.assignedTo || this.me(), inspectorRole: f.inspectorRole || 'Inspector', inspectorSignedAt: new Date().toISOString() }).subscribe({
        next: () => {
          if (++done === targets.length) this.flash(`Signed ${done} finding${done === 1 ? '' : 's'}.`);
        },
        error: (e) => this.flash(apiErrorMessage(e))
      });
    }
    this.checked.set(new Set());
  }

  exportCsv(): void {
    downloadCsv(
      'finding-signatures.csv',
      this.filtered().map((f) => ({
        'Finding ID': f.findingCode,
        Inspection: f.inspectionCode,
        Finding: f.title,
        'Inspector Signed': f.inspectorSignedAt ? 'Yes' : 'No',
        'Stamp Applied': f.stampedAt ? 'Yes' : 'No',
        'Signed By': this.signedBy(f),
        'Signed Date': fmtDateTime(this.signedAt(f)),
        Status: this.stateLabel(f)
      }))
    );
  }

  downloadPdf(): void {
    this.dtab.set('sign');
    setTimeout(() => {
      const el = document.getElementById('signoff-sheet');
      if (el && !printElement(el, `${this.selected()?.findingCode ?? 'finding'} sign-off`)) this.flash('Allow pop-ups to open the PDF.');
    }, 50);
  }

  private flash(msg: string): void {
    this.toast.set(msg);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 4000);
  }
}
