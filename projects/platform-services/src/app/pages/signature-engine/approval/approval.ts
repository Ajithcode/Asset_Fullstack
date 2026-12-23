import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import {
  CalendarDays, Check, ChevronLeft, ChevronRight, CircleCheck, CircleX, Download, ExternalLink, FileCheck, FileText, Hourglass, Info, LucideAngularModule,
  Maximize, Minimize, PenLine, Plus, Search, Settings, Undo2, Workflow, X, ZoomIn
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, downloadCsv, num } from '../../../kit';
import { DocPreview } from '../../document-engine/document-engine-parts';
import { MockDoc, SignatureExtra, SignatureTabs, StampLook, StampView } from '../signature-common';
import {
  ApiPage, ApiRequest, ApiRequestOptions, ApiRequestRow, NO_OPTIONS, SIG_API, SignatureStore, at, copyName, hoursLabel, principalOf, workflowsFor
} from '../signature-store';
import {
  APPROVAL_FIGURES, APPROVAL_MODULES, APPROVAL_REQUESTS, APPROVAL_WORKFLOWS, APPROVERS, ApprovalRequest, ApprovalStatus, ApprovalStep
} from './approval.data';

const PAGE_SIZE = 6;
const STATUS_TONE: Record<ApprovalStatus, string> = { Approved: 'green', Pending: 'amber', Rejected: 'red', 'Sent Back': 'blue', Cancelled: 'grey' };
const LOOK = (text: string, color: string): StampLook => ({ type: 'text', text, textColor: color, borderColor: color, borderStyle: 'solid', font: 'Segoe UI', fontSize: 30 });

interface NewApproval {
  document: string;
  module: string;
  workflow: string;
  approver: string;
  due: string;
  /** Document Engine document (api mode) */
  documentId: string;
}
const BLANK: NewApproval = { document: '', module: '', workflow: '', approver: '', due: '', documentId: '' };

interface ApiSummary { totalApprovalRequests: number; approved: number; rejected: number; pending: number; averageHours: number | null }

function fromRow(r: ApiRequestRow): ApprovalRequest {
  return {
    id: r.id, no: r.requestId, document: r.document ?? r.title, docTitle: (r.document ?? r.title).replace(/\.[A-Za-z0-9]{1,5}$/, '').replace(/[_-]+/g, ' '), module: r.module ?? '–',
    workflow: r.workflow ?? '—', approver: r.approver ?? '–', due: at(r.dueAt) || '–', pages: 1, status: r.status as ApprovalStatus, stampAt: '', steps: [], documentId: r.documentId ?? undefined
  };
}

function fromDetails(r: ApiRequest): ApprovalRequest {
  const row = fromRow(r.details);
  const closed = row.status === 'Approved' || row.status === 'Rejected';
  // Whose decision it is now, or whose it was
  const turn = r.signers.find((s) => s.status === 'Pending') ?? r.signers.find((s) => !!s.reason && s.status !== 'Signed') ?? [...r.signers].reverse().find((s) => s.actedBy);
  const s = r.stamp;
  const color = s?.color ?? '#15803D';
  return {
    ...row, approver: (closed && turn?.actedBy) || turn?.name || row.approver, stampAt: at(r.appliedStamp?.appliedAt ?? turn?.actedAt ?? r.request.closedAt), requester: r.details.createdBy,
    comment: r.signers.find((x) => x.status === 'Declined' || (row.status === 'Sent Back' && x.reason))?.reason ?? undefined,
    file: r.file ?? undefined, stamped: !!r.appliedStamp, myTurn: r.myTurn, canResubmit: r.canResubmit,
    look: s ? { type: s.stampKind === 'Image' ? 'image' : 'text', text: s.text, textColor: color, borderColor: s.borderColor ?? color, borderStyle: (s.borderStyle ?? 'Solid').toLowerCase(), font: s.font ?? 'Segoe UI', fontSize: s.fontSize ?? 28 } : undefined,
    steps: [
      { label: 'Submitted', by: r.details.createdBy, at: at(r.details.createdOn), state: 'done' },
      ...r.signers.map((x): ApprovalStep => ({
        label: x.status === 'Declined' ? 'Rejected' : x.roleLabel ?? 'Approval', by: x.actedBy && x.status !== 'Waiting' ? x.actedBy : x.name, at: at(x.actedAt) || undefined,
        state: x.status === 'Signed' || x.status === 'Declined' ? 'done' : x.status === 'Pending' || (row.status === 'Sent Back' && !!x.reason) ? 'current' : 'todo',
        note: x.status === 'Pending' ? 'Pending' : row.status === 'Sent Back' && x.reason ? 'Returned' : undefined
      })),
      { label: row.status === 'Cancelled' ? 'Cancelled' : 'Completed', by: '', at: at(r.request.closedAt) || undefined, state: r.request.closedAt ? 'done' : 'todo' }
    ]
  };
}

function nowLabel(d = new Date()): string {
  return `${dateLabel(d)} ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}

@Component({
  selector: 'sps-signature-approval',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, SignatureTabs, SignatureExtra, MockDoc, StampView, DocPreview],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../signature-common.css', './approval.css'],
  templateUrl: './approval.html'
})
export class ApprovalPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(SignatureStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Signature Engine', link: '/platform-services/signature-engine' },
    { label: 'Approval' }
  ];
  protected readonly PenLine = PenLine;
  protected readonly Plus = Plus;
  protected readonly Search = Search;
  protected readonly FileText = FileText;
  protected readonly CircleCheck = CircleCheck;
  protected readonly CircleX = CircleX;
  protected readonly Hourglass = Hourglass;
  protected readonly Undo2 = Undo2;
  protected readonly Check = Check;
  protected readonly X = X;
  protected readonly Info = Info;
  protected readonly Settings = Settings;
  protected readonly Workflow = Workflow;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Download = Download;
  protected readonly Maximize = Maximize;
  protected readonly Minimize = Minimize;
  protected readonly ZoomIn = ZoomIn;
  protected readonly ExternalLink = ExternalLink;
  protected readonly CalendarDays = CalendarDays;

  private readonly options = signal<ApiRequestOptions>(NO_OPTIONS);
  protected readonly modules = computed(() => (this.api ? this.options().modules : APPROVAL_MODULES));
  protected readonly workflows = computed(() => (this.api ? workflowsFor(this.options().workflows, this.form().module).map((w) => w.name) : APPROVAL_WORKFLOWS));
  protected readonly approvers = APPROVERS;
  protected readonly statusTone = STATUS_TONE;
  protected readonly zooms = [50, 75, 100, 125, 150];
  protected readonly approvedLook = LOOK('APPROVED', '#15803D');
  protected readonly rejectedLook = LOOK('REJECTED', '#DC2626');
  protected readonly tab = signal('approval');

  protected readonly requests = signal<ApprovalRequest[]>(this.api ? [] : structuredClone(APPROVAL_REQUESTS));
  protected readonly selectedId = signal(this.api ? '' : 'APR-2026-0457');
  /** The chosen request with its details (api mode) */
  private readonly details = signal<ApprovalRequest | null>(null);
  protected readonly req = computed(() => (this.api ? this.details() : this.requests().find((r) => r.id === this.selectedId()) ?? null));

  // ===== Server (api mode) =====
  constructor() {
    const wanted = inject(ActivatedRoute).snapshot.queryParamMap.get('id');
    if (!this.api) return;
    if (wanted) this.selectedId.set(wanted);
    this.reload();
  }
  private readonly summary = signal<ApiSummary | null>(null);
  private readonly total = signal(0);
  private reload(): void {
    this.store.read<ApiSummary>('summary', 'approval-requests/summary', (s) => this.summary.set(s));
    this.readPage();
    if (this.selectedId()) this.readDetails();
  }
  private readPage(): void {
    this.store.read<ApiPage<ApiRequestRow>>('requests', 'approval-requests', (p) => {
      this.requests.set(p.items.map(fromRow));
      this.total.set(p.total);
      if (this.page() > Math.max(1, p.pages)) { this.goPage(p.pages); return; }
      if (!this.selectedId() && p.items[0]) this.select(p.items[0].id);
    }, { page: this.page(), pageSize: PAGE_SIZE, search: this.query().trim(), status: this.statusFilter() });
  }
  private readDetails(): void {
    this.store.read<ApiRequest>('request', `approval-requests/${this.selectedId()}`, (d) => this.details.set(fromDetails(d)));
  }
  private act(path: string, body: unknown, did: string, ok?: () => void): void {
    this.store.save(this.store.post(`approval-requests/${this.selectedId()}/${path}`, body), () => { ok?.(); this.toast.show(did); }, () => this.reload());
  }
  protected readonly fileFrom = computed(() => {
    const r = this.req();
    return r?.status === 'Approved' && /\.pdf$/i.test(r.file?.name ?? '') ? `${SIG_API}/approval-requests/${r.id}/signed-copy` : `${SIG_API}/approvals/${r?.id}/document`;
  });

  // ===== KPIs =====
  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.summary();
      const of = (n: number | undefined) => (n === undefined ? '–' : num(n));
      return [
        { label: 'Total Approval Requests', value: of(s?.totalApprovalRequests), icon: FileCheck, tone: 'purple' },
        { label: 'Approved', value: of(s?.approved), icon: CircleCheck, tone: 'green' },
        { label: 'Rejected', value: of(s?.rejected), icon: CircleX, tone: 'red' },
        { label: 'Pending', value: of(s?.pending), icon: Hourglass, tone: 'amber' },
        { label: 'Avg. Approval Time', value: hoursLabel(s?.averageHours ?? null), icon: CalendarDays, tone: 'blue' }
      ];
    }
    const now = this.requests();
    const delta = (s: ApprovalStatus) => now.filter((r) => r.status === s).length - APPROVAL_REQUESTS.filter((r) => r.status === s).length;
    const f = APPROVAL_FIGURES;
    return [
      { label: 'Total Approval Requests', value: num(f.total + now.length - APPROVAL_REQUESTS.length), icon: FileCheck, tone: 'purple' },
      { label: 'Approved', value: num(f.approved + delta('Approved')), icon: CircleCheck, tone: 'green' },
      { label: 'Rejected', value: num(f.rejected + delta('Rejected')), icon: CircleX, tone: 'red' },
      { label: 'Pending', value: num(f.pending + delta('Pending')), icon: Hourglass, tone: 'amber' },
      { label: 'Avg. Approval Time', value: f.avgTime, icon: CalendarDays, tone: 'blue' }
    ];
  });

  // ===== List =====
  protected readonly query = signal('');
  protected readonly statusFilter = signal('');
  protected readonly page = signal(1);
  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.requests().filter((r) => (!q || `${r.id} ${r.document} ${r.module}`.toLowerCase().includes(q)) && (!this.statusFilter() || r.status === this.statusFilter()));
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil((this.api ? this.total() : this.filtered().length) / PAGE_SIZE)));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly pageRows = computed(() => {
    if (this.api) return this.requests();
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly rangeLabel = computed(() => {
    const total = this.api ? this.total() : this.filtered().length;
    const p = Math.min(this.page(), this.pageCount());
    return total ? `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, total)} of ${total}` : 'Showing 0 of 0';
  });
  protected setQuery(v: string): void { this.query.set(v); this.goPage(1); }
  protected setStatus(v: string): void { this.statusFilter.set(v); this.goPage(1); }
  protected goPage(p: number): void { this.page.set(Math.min(Math.max(1, p), this.pageCount())); if (this.api) this.readPage(); }
  protected select(id: string): void {
    this.selectedId.set(id);
    this.docPage.set(1);
    this.decision.set(null);
    if (this.api) this.readDetails();
  }
  protected exportCsv(): void {
    if (this.api) { this.store.download('approval-requests/export', 'approval-requests.csv', { search: this.query().trim(), status: this.statusFilter() }); return; }
    downloadCsv('approval-requests', ['Request ID', 'Document', 'Module', 'Workflow', 'Current Approver', 'Due Date', 'Status'],
      this.filtered().map((r) => [r.id, r.document, r.module, r.workflow, r.approver, r.due, r.status]));
  }

  // ===== Decisions =====
  /** Reject / Send Back need a comment before they are confirmed */
  protected readonly decision = signal<'reject' | 'back' | null>(null);
  protected readonly comment = signal('');
  protected readonly commentTried = signal(false);

  private update(fn: (r: ApprovalRequest) => ApprovalRequest): void {
    const id = this.selectedId();
    this.requests.update((list) => list.map((r) => (r.id === id ? fn(r) : r)));
  }
  private decide(status: ApprovalStatus, comment?: string): void {
    const at = nowLabel();
    const short = at.replace(/ \d{4}/, '');
    this.update((r) => {
      const steps = r.steps.map((s): ApprovalStep => {
        if (status === 'Sent Back') return s.state === 'current' ? { ...s, note: 'Returned', at: short } : s;
        if (s.state === 'current') return { ...s, label: status === 'Rejected' ? 'Rejected' : s.label, state: 'done', at: short, note: undefined };
        return s.state === 'todo' ? { ...s, state: 'done', at: short } : s;
      });
      return { ...r, status, steps, stampAt: at, comment };
    });
  }
  protected approve(): void {
    const r = this.req();
    if (!r || r.status !== 'Pending') return;
    if (this.api) { this.act('approve', {}, `${r.no} approved`); return; }
    this.decide('Approved');
    this.toast.show(`${r.id} approved and stamped`);
  }
  protected startDecision(kind: 'reject' | 'back'): void {
    this.decision.set(kind);
    this.comment.set('');
    this.commentTried.set(false);
  }
  protected confirmDecision(): void {
    const r = this.req();
    const kind = this.decision();
    this.commentTried.set(true);
    if (!r || !kind || !this.comment().trim()) return;
    if (this.api) {
      this.act(kind === 'reject' ? 'reject' : 'send-back', { comment: this.comment().trim() }, kind === 'reject' ? `${r.no} rejected` : `${r.no} sent back to ${r.requester}`, () => this.decision.set(null));
      return;
    }
    this.decide(kind === 'reject' ? 'Rejected' : 'Sent Back', this.comment().trim());
    this.decision.set(null);
    this.toast.show(kind === 'reject' ? `${r.id} rejected` : `${r.id} sent back to ${r.steps[0]?.by}`);
  }
  /** Sent-back requests can be resubmitted */
  protected resubmit(): void {
    const r = this.req();
    if (!r) return;
    if (this.api) { this.act('resubmit', {}, `${r.no} resubmitted`); return; }
    this.update((x) => ({ ...x, status: 'Pending', comment: undefined, steps: x.steps.map((s) => (s.state === 'current' ? { ...s, note: 'Pending', at: undefined } : s)) }));
    this.toast.show(`${r.id} resubmitted to ${r.approver}`);
  }

  // ===== Viewer =====
  protected readonly docPage = signal(1);
  protected readonly zoom = signal(100);
  protected readonly fullscreen = signal(false);
  protected zoomIn(): void { this.zoom.update((z) => Math.min(150, z + 25)); }
  protected download(): void {
    const r = this.req();
    if (this.api && r) {
      if (r.status === 'Approved') this.store.download(`approval-requests/${r.id}/signed-copy`, copyName(r.document, 'signed'));
      else if (r.file) this.store.download(`approvals/${r.id}/document`, r.file.name);
      else this.toast.show('No file is attached to this request');
      return;
    }
    if (r) this.toast.show(`Downloading ${r.document}`);
  }
  protected openDoc(): void {
    this.fullscreen.set(true);
  }

  // ===== New request drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly form = signal<NewApproval>({ ...BLANK });
  protected readonly tried = signal(false);
  protected setForm<K extends keyof NewApproval>(key: K, value: NewApproval[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }
  protected openNew(): void {
    this.form.set({ ...BLANK });
    this.tried.set(false);
    this.drawerOpen.set(true);
    if (!this.api) return;
    this.store.read<ApiRequestOptions>('options', 'approval-requests/options', (o) => this.options.set(o));
    this.store.readPeople();
    this.store.readDocuments();
  }
  protected setModule(module: string): void {
    this.setForm('module', module);
    if (this.api && !this.workflows().includes(this.form().workflow)) this.setForm('workflow', '');
  }
  protected setDocument(id: string): void {
    const doc = this.store.documents().find((d) => d.id === id);
    this.form.update((f) => ({ ...f, documentId: id, document: doc ? doc.fileName : f.document }));
  }
  protected create(): void {
    this.tried.set(true);
    const f = this.form();
    if (!f.document.trim() || !f.module || !f.workflow || !f.approver || !f.due) return;
    if (this.api) {
      const who = principalOf(f.approver);
      this.store.save(this.store.post<{ request: { id: string; number: string } }>('approval-requests', {
        title: f.document.trim(), module: f.module, workflow: f.workflow, approver: who.principal, approverType: who.type, dueDate: new Date(f.due).toISOString(), documentId: f.documentId || null
      }), ({ request }) => {
        this.drawerOpen.set(false);
        this.page.set(1);
        this.selectedId.set(request.id);
        this.toast.show(`${request.number} submitted to ${this.store.personName(f.approver)}`);
      }, () => this.reload());
      return;
    }
    const max = this.requests().reduce((m, r) => Math.max(m, Number(r.id.slice(-4))), 0);
    const now = nowLabel();
    const due = nowLabel(new Date(f.due));
    const doc = f.document.trim().endsWith('.pdf') ? f.document.trim() : `${f.document.trim()}.pdf`;
    const created: ApprovalRequest = {
      id: `APR-2026-${String(max + 1).padStart(4, '0')}`, document: doc, docTitle: doc.replace(/\.pdf$/i, '').replace(/[_-]+/g, ' '),
      module: f.module, workflow: f.workflow, approver: f.approver, due, pages: 1, status: 'Pending', stampAt: due,
      steps: [
        { label: 'Submitted', by: 'Isha Verma', at: now.replace(/ \d{4}/, ''), state: 'done' },
        { label: 'Approval', by: f.approver.split(' ')[0]!, state: 'current', note: 'Pending' },
        { label: 'Completed', by: '', state: 'todo' }
      ]
    };
    this.requests.update((list) => [created, ...list]);
    this.page.set(1);
    this.select(created.id);
    this.drawerOpen.set(false);
    this.toast.show(`${created.id} submitted to ${f.approver}`);
  }
}
