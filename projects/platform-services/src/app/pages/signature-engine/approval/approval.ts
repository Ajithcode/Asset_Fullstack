import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CalendarDays, Check, ChevronLeft, ChevronRight, CircleCheck, CircleX, Download, ExternalLink, FileCheck, FileText, Hourglass, Info, LucideAngularModule,
  Maximize, Minimize, PenLine, Plus, Search, Settings, Undo2, Workflow, X, ZoomIn
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, downloadCsv, num } from '../../../kit';
import { MockDoc, SignatureExtra, SignatureTabs, StampLook, StampView } from '../signature-common';
import {
  APPROVAL_FIGURES, APPROVAL_MODULES, APPROVAL_REQUESTS, APPROVAL_WORKFLOWS, APPROVERS, ApprovalRequest, ApprovalStatus, ApprovalStep
} from './approval.data';

const PAGE_SIZE = 6;
const STATUS_TONE: Record<ApprovalStatus, string> = { Approved: 'green', Pending: 'amber', Rejected: 'red', 'Sent Back': 'blue' };
const LOOK = (text: string, color: string): StampLook => ({ type: 'text', text, textColor: color, borderColor: color, borderStyle: 'solid', font: 'Segoe UI', fontSize: 30 });

interface NewApproval {
  document: string;
  module: string;
  workflow: string;
  approver: string;
  due: string;
}

function nowLabel(d = new Date()): string {
  return `${dateLabel(d)} ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}

@Component({
  selector: 'sps-signature-approval',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, SignatureTabs, SignatureExtra, MockDoc, StampView],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../signature-common.css', './approval.css'],
  templateUrl: './approval.html'
})
export class ApprovalPage {
  private readonly toast = inject(Toast);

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

  protected readonly modules = APPROVAL_MODULES;
  protected readonly workflows = APPROVAL_WORKFLOWS;
  protected readonly approvers = APPROVERS;
  protected readonly statusTone = STATUS_TONE;
  protected readonly zooms = [50, 75, 100, 125, 150];
  protected readonly approvedLook = LOOK('APPROVED', '#15803D');
  protected readonly rejectedLook = LOOK('REJECTED', '#DC2626');
  protected readonly tab = signal('approval');

  protected readonly requests = signal<ApprovalRequest[]>(structuredClone(APPROVAL_REQUESTS));
  protected readonly selectedId = signal('APR-2026-0457');
  protected readonly req = computed(() => this.requests().find((r) => r.id === this.selectedId()) ?? null);

  // ===== KPIs =====
  protected readonly kpis = computed<Kpi[]>(() => {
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
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    const p = Math.min(this.page(), this.pageCount());
    return total ? `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, total)} of ${total}` : 'Showing 0 of 0';
  });
  protected setQuery(v: string): void { this.query.set(v); this.page.set(1); }
  protected setStatus(v: string): void { this.statusFilter.set(v); this.page.set(1); }
  protected goPage(p: number): void { this.page.set(Math.min(Math.max(1, p), this.pageCount())); }
  protected select(id: string): void {
    this.selectedId.set(id);
    this.docPage.set(1);
    this.decision.set(null);
  }
  protected exportCsv(): void {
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
    this.decide(kind === 'reject' ? 'Rejected' : 'Sent Back', this.comment().trim());
    this.decision.set(null);
    this.toast.show(kind === 'reject' ? `${r.id} rejected` : `${r.id} sent back to ${r.steps[0]?.by}`);
  }
  /** Sent-back requests can be resubmitted */
  protected resubmit(): void {
    const r = this.req();
    if (!r) return;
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
    if (r) this.toast.show(`Downloading ${r.document}`);
  }
  protected openDoc(): void {
    this.fullscreen.set(true);
  }

  // ===== New request drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly form = signal<NewApproval>({ document: '', module: '', workflow: '', approver: '', due: '' });
  protected readonly tried = signal(false);
  protected setForm<K extends keyof NewApproval>(key: K, value: NewApproval[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }
  protected openNew(): void {
    this.form.set({ document: '', module: '', workflow: '', approver: '', due: '' });
    this.tried.set(false);
    this.drawerOpen.set(true);
  }
  protected create(): void {
    this.tried.set(true);
    const f = this.form();
    if (!f.document.trim() || !f.module || !f.workflow || !f.approver || !f.due) return;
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
