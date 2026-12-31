import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import {
  ArrowDown, CalendarDays, Check, ChevronLeft, ChevronRight, CircleCheck, CircleX, Clock, Copy, Download, ExternalLink, FileText, History, Hourglass,
  LucideAngularModule, Maximize, Minimize, PenLine, Plus, Send, Settings, Trash2, Users, X, Bell
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, num } from '../../../kit';
import { DocPreview } from '../../document-engine/document-engine-parts';
import { MockDoc, SignatureExtra, SignatureTabs } from '../signature-common';
import {
  ApiPage, ApiRequest, ApiRequestOptions, ApiRequestRow, NO_OPTIONS, SIG_API, SignatureStore, at, copyName, historyText, hoursLabel, principalOf, workflowsFor
} from '../signature-store';
import {
  ENVELOPE_FIGURES, E_SIGNATURE, RequestSigner, RequestStatus, SIGNING_MODULES, SIGNING_REQUESTS, SIGNING_WORKFLOW_NAMES, SigningRequest
} from './digital-signature.data';

interface NewRequest {
  title: string;
  module: string;
  record: string;
  workflow: string;
  document: string;
  signers: { name: string; email: string }[];
  /** Document Engine document (api mode) */
  documentId: string;
}

interface ApiSummary { totalEnvelopes: number; completed: number; inProgress: number; declined: number; voided: number; averageHours: number | null }

const STATUS_TONE: Record<RequestStatus, string> = { Completed: 'green', 'In Progress': 'blue', Draft: 'grey', Declined: 'red', Cancelled: 'red' };
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** "27 Nov 2026 16:30" */
function stamp(d = new Date()): string {
  return `${dateLabel(d)} ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}

const STATUS: Record<string, RequestStatus> = { Voided: 'Cancelled' };
const SIGNER: Record<string, RequestSigner['status']> = { Signed: 'Signed', Declined: 'Declined' };

/** A line of the list; its details are read when it is chosen */
function fromRow(r: ApiRequestRow): SigningRequest {
  return {
    id: r.id, no: r.requestId, title: r.title, module: r.module ?? '–', record: r.relatedRecord ?? '—', workflow: r.workflow ?? '—', document: r.document ?? r.title, pages: 1,
    status: STATUS[r.status] ?? (r.status as RequestStatus), createdBy: r.createdBy, createdOn: at(r.createdOn), hash: '', documentId: r.documentId ?? undefined, audit: [],
    signers: r.signers.map((s) => ({ name: s.name || '–', role: s.roleLabel ?? 'Signer', email: s.email ?? '', status: SIGNER[s.status] ?? 'Pending' }))
  };
}

function fromDetails(r: ApiRequest): SigningRequest {
  return {
    ...fromRow(r.details), hash: r.request.subject.contentBound ? r.request.subject.contentHash : '', file: r.file ?? undefined,
    signers: r.signers.map((s) => ({
      name: s.name || '–', role: s.roleLabel ?? 'Signer', email: s.email ?? (s.type === 'Role' ? 'Any member of the role' : ''), status: SIGNER[s.status] ?? 'Pending',
      at: at(s.actedAt) || undefined, myTurn: s.myTurn, reason: s.reason ?? undefined
    })),
    audit: r.history.map((h) => ({ at: at(h.at), text: historyText(h), done: h.action === 'Completed' })),
    can: { remind: r.canRemind, cancel: r.canCancel, send: r.canSendDraft }
  };
}

@Component({
  selector: 'sps-signature-digital-signature',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, SignatureTabs, SignatureExtra, MockDoc, DocPreview],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../signature-common.css', './digital-signature.css'],
  templateUrl: './digital-signature.html'
})
export class DigitalSignaturePage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(SignatureStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Signature Engine', link: '/platform-services/signature-engine' },
    { label: 'Digital Signature' }
  ];
  protected readonly PenLine = PenLine;
  protected readonly Plus = Plus;
  protected readonly FileText = FileText;
  protected readonly Users = Users;
  protected readonly ArrowDown = ArrowDown;
  protected readonly CircleCheck = CircleCheck;
  protected readonly CircleX = CircleX;
  protected readonly Clock = Clock;
  protected readonly Copy = Copy;
  protected readonly History = History;
  protected readonly Send = Send;
  protected readonly Download = Download;
  protected readonly X = X;
  protected readonly Settings = Settings;
  protected readonly ExternalLink = ExternalLink;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Maximize = Maximize;
  protected readonly Minimize = Minimize;
  protected readonly Check = Check;
  protected readonly Bell = Bell;
  protected readonly Trash2 = Trash2;

  protected readonly esign = computed(() => (this.api ? this.store.providers()?.details ?? { type: '–', provider: '–', method: '–', timestamp: '–', compliance: '–' } : E_SIGNATURE));
  private readonly options = signal<ApiRequestOptions>(NO_OPTIONS);
  protected readonly modules = computed(() => (this.api ? this.options().modules : SIGNING_MODULES));
  protected readonly workflows = computed(() => (this.api ? workflowsFor(this.options().workflows, this.form().module).map((w) => w.name) : SIGNING_WORKFLOW_NAMES));
  protected readonly statusTone = STATUS_TONE;
  protected readonly tab = signal('digital-signature');

  protected readonly requests = signal<SigningRequest[]>(this.api ? [] : structuredClone(SIGNING_REQUESTS));
  protected readonly selectedId = signal(this.api ? '' : 'DSR-2026-00456');
  protected readonly req = computed(() => this.requests().find((r) => r.id === this.selectedId()) ?? this.requests()[0]!);

  // ===== KPIs: design figures moved by the status changes made on this page =====
  private readonly summary = signal<ApiSummary | null>(null);
  protected readonly total = signal(0);
  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.summary();
      const of = (n: number | undefined) => (n === undefined ? '–' : num(n));
      return [
        { label: 'Total Envelopes', value: of(s?.totalEnvelopes), icon: FileText, tone: 'purple' },
        { label: 'Completed', value: of(s?.completed), icon: CircleCheck, tone: 'green' },
        { label: 'In Progress', value: of(s?.inProgress), icon: Hourglass, tone: 'amber' },
        { label: 'Declined', value: of(s ? s.declined + s.voided : undefined), icon: CircleX, tone: 'red' },
        { label: 'Avg. Completion Time', value: hoursLabel(s?.averageHours ?? null), icon: CalendarDays, tone: 'blue' }
      ];
    }
    const count = (list: SigningRequest[], s: RequestStatus[]) => list.filter((r) => s.includes(r.status)).length;
    const now = this.requests();
    const delta = (s: RequestStatus[]) => count(now, s) - count(SIGNING_REQUESTS, s);
    const f = ENVELOPE_FIGURES;
    return [
      { label: 'Total Envelopes', value: num(f.total + now.length - SIGNING_REQUESTS.length), icon: FileText, tone: 'purple' },
      { label: 'Completed', value: num(f.completed + delta(['Completed'])), icon: CircleCheck, tone: 'green' },
      { label: 'In Progress', value: num(f.inProgress + delta(['In Progress'])), icon: Hourglass, tone: 'amber' },
      { label: 'Declined', value: num(f.declined + delta(['Declined', 'Cancelled'])), icon: CircleX, tone: 'red' },
      { label: 'Avg. Completion Time', value: f.avgDays, icon: CalendarDays, tone: 'blue' }
    ];
  });

  // ===== Server (api mode) =====
  constructor() {
    const wanted = inject(ActivatedRoute).snapshot.queryParamMap.get('id');
    if (!this.api) return;
    if (wanted) this.selectedId.set(wanted);
    this.reload();
    this.store.readProviders();
    // A draft made from a template opens here
    effect(() => {
      const id = this.store.openRequest();
      if (id) untracked(() => { this.store.openRequest.set(null); this.tab.set('digital-signature'); this.select(id, false); this.reload(); });
    });
  }

  /** Every signing request the server has, as CSV */
  protected exportCsv(): void {
    this.store.download('signing-requests/export', 'signing-requests.csv');
  }

  private reload(): void {
    this.store.read<ApiSummary>('summary', 'signing-requests/summary', (s) => this.summary.set(s));
    this.store.read<ApiPage<ApiRequestRow>>('requests', 'signing-requests', (p) => {
      this.total.set(p.total);
      // The chosen one keeps its details until they are read again
      const shown = this.requests().find((r) => r.id === this.selectedId() && r.can);
      this.requests.set(p.items.map((r) => (r.id === shown?.id ? shown : fromRow(r))));
      if (!this.selectedId()) this.selectedId.set(p.items[0]?.id ?? '');
      this.readDetails();
    }, { pageSize: 200 });
  }

  private readDetails(): void {
    const id = this.selectedId();
    if (!id) return;
    this.store.read<ApiRequest>('request', `signing-requests/${id}`, (d) => {
      const r = fromDetails(d);
      this.requests.update((list) => (list.some((x) => x.id === r.id) ? list.map((x) => (x.id === r.id ? r : x)) : [r, ...list]));
    });
  }

  /** The signed copy once complete, else the file as it is to be signed */
  protected readonly fileFrom = computed(() => {
    const r = this.req();
    return r.status === 'Completed' && /\.pdf$/i.test(r.file?.name ?? '') ? `${SIG_API}/signing-requests/${r.id}/signed-copy` : `${SIG_API}/approvals/${r.id}/document`;
  });

  private act(path: string, body: unknown, did: string, ok?: () => void): void {
    this.store.save(this.store.post(`signing-requests/${this.selectedId()}/${path}`, body), () => { ok?.(); this.toast.show(did); }, () => this.reload());
  }

  // Declining needs a reason
  protected readonly declining = signal(false);
  protected readonly reason = signal('');
  protected decline(): void {
    if (!this.reason().trim()) { this.toast.show('Give the reason for declining'); return; }
    this.act('decline', { reason: this.reason().trim() }, `${this.req().no} declined`, () => this.declining.set(false));
  }

  protected shortHash(h: string): string {
    if (!h) return '– (no file attached)';
    return `${h.slice(0, 14)}...${h.slice(-4)}`;
  }

  private patch(fn: (r: SigningRequest) => SigningRequest): void {
    const id = this.selectedId();
    this.requests.update((list) => list.map((r) => (r.id === id ? fn(r) : r)));
  }
  private log(r: SigningRequest, text: string, done = false): SigningRequest {
    return { ...r, audit: [...r.audit, { at: stamp(), text, done }] };
  }

  protected select(id: string, read = true): void {
    this.selectedId.set(id);
    this.declining.set(false);
    this.reason.set('');
    if (this.api && read) this.readDetails();
    this.docPage.set(1);
    this.confirmCancel.set(false);
  }

  // ===== Signers =====
  protected sign(i: number): void {
    const r = this.req();
    if (r.status !== 'In Progress') { this.toast.show(r.status === 'Draft' ? 'Send the request for signature first' : `Request is ${r.status.toLowerCase()}`); return; }
    const before = r.signers.slice(0, i).find((s) => s.status !== 'Signed');
    if (before) { this.toast.show(`Waiting for ${before.name} to sign first (sequential)`); return; }
    const signer = r.signers[i]!;
    if (this.api) { this.act('sign', {}, `You signed ${r.no}`); return; }
    this.patch((x) => {
      const signers = x.signers.map((s, k): RequestSigner => (k === i ? { ...s, status: 'Signed', at: stamp() } : s));
      const done = signers.every((s) => s.status === 'Signed');
      return this.log({ ...x, signers, status: done ? 'Completed' : x.status }, `Signed by ${signer.name}${done ? ' –' : ''}`, done);
    });
    this.toast.show(`${signer.name} signed ${r.id}`);
  }
  protected remind(s: RequestSigner): void {
    if (this.api) { this.act('remind', {}, `Reminder sent to ${this.req().signers.filter((x) => x.status === 'Pending').length > 1 ? 'whoever is next to sign' : s.name}`); return; }
    this.toast.show(`Reminder sent to ${s.email}`);
  }

  // ===== Actions =====
  protected sendForSignature(): void {
    const r = this.req();
    if (this.api && (r.status === 'Draft' || r.status === 'In Progress')) {
      if (r.status === 'Draft') this.act('send', {}, `${r.no} sent for signature`);
      else this.act('remind', {}, 'Reminder sent to whoever is next to sign');
      return;
    }
    if (r.status === 'Draft') {
      this.patch((x) => this.log({ ...x, status: 'In Progress' }, `Sent for signing (${x.signers.length} signers)`));
      this.toast.show(`${r.id} sent to ${r.signers.length} signers`);
    } else if (r.status === 'In Progress') {
      const pending = r.signers.filter((s) => s.status === 'Pending');
      this.patch((x) => this.log(x, `Reminder sent to ${pending.map((s) => s.name).join(', ')}`));
      this.toast.show(`Reminder sent to ${pending.length} pending signer(s)`);
    } else {
      this.toast.show(`${r.id} is already ${r.status.toLowerCase()}`);
    }
  }
  protected downloadSigned(): void {
    const r = this.req();
    if (this.api && r.status === 'Completed') { this.store.download(`signing-requests/${r.id}/signed-copy`, copyName(r.document, 'signed')); return; }
    this.toast.show(r.status === 'Completed' ? `Downloading ${r.document.replace(/\s+/g, '_')}_signed.pdf` : 'The signed copy is available once all signers have signed');
  }
  protected readonly confirmCancel = signal(false);
  protected cancelRequest(): void {
    const r = this.req();
    if (r.status === 'Completed' || r.status === 'Cancelled' || r.status === 'Declined') { this.toast.show(`A ${r.status.toLowerCase()} request cannot be cancelled`); return; }
    this.confirmCancel.set(true);
  }
  protected doCancel(): void {
    if (this.api) {
      const r = this.req();
      this.confirmCancel.set(false);
      if (r.status !== 'Draft') { this.act('void', {}, `${r.no} cancelled`); return; }
      this.store.save(this.store.remove(`signing-requests/${r.id}`), () => { this.selectedId.set(''); this.requests.update((l) => l.filter((x) => x.id !== r.id)); this.toast.show(`Draft ${r.no} deleted`); }, () => this.reload());
      return;
    }
    this.patch((x) => this.log({ ...x, status: 'Cancelled' }, 'Request cancelled by Demo Admin'));
    this.confirmCancel.set(false);
    this.toast.show(`${this.req().id} cancelled`);
  }
  protected copyHash(): void {
    if (!this.req().hash) return;
    navigator.clipboard?.writeText(this.req().hash).then(
      () => this.toast.show('Document hash copied'),
      () => this.toast.show('Could not copy the hash')
    );
  }

  // ===== Document viewer =====
  protected readonly docPage = signal(1);
  protected readonly fullscreen = signal(false);

  // ===== History drawer =====
  protected readonly historyOpen = signal(false);

  // ===== New request drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly form = signal<NewRequest>(this.blank());
  protected readonly tried = signal(false);
  protected readonly signerErrors = computed(() => this.form().signers.map((s) => (this.api ? { name: false, email: !s.email } : { name: !s.name.trim(), email: !EMAIL.test(s.email.trim()) })));

  private blank(): NewRequest {
    return { title: '', module: '', record: '', workflow: this.api ? '' : SIGNING_WORKFLOW_NAMES[0]!, document: '', documentId: '', signers: [{ name: '', email: '' }, { name: '', email: '' }] };
  }
  protected openNew(): void {
    this.form.set(this.blank());
    this.tried.set(false);
    this.drawerOpen.set(true);
    if (!this.api) return;
    this.store.read<ApiRequestOptions>('options', 'signing-requests/options', (o) => this.options.set(o));
    this.store.readPeople();
    this.store.readDocuments();
  }
  protected setForm<K extends keyof NewRequest>(key: K, value: NewRequest[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }
  protected setModule(module: string): void {
    this.setForm('module', module);
    if (this.api && !this.workflows().includes(this.form().workflow)) this.setForm('workflow', '');
  }
  protected setDocument(id: string): void {
    const doc = this.store.documents().find((d) => d.id === id);
    this.form.update((f) => ({ ...f, documentId: id, document: doc ? doc.title : f.document }));
  }
  /** The part this signer has in the workflow */
  protected part(i: number): string {
    const steps = this.options().workflows.find((w) => w.name === this.form().workflow)?.steps ?? [];
    return steps.filter((s) => s.filledBy === 'form')[i]?.label ?? 'Signer';
  }
  protected taken(value: string, i: number): boolean {
    return this.form().signers.some((s, k) => k !== i && s.email === value);
  }
  protected setSigner(i: number, key: 'name' | 'email', value: string): void {
    this.form.update((f) => ({ ...f, signers: f.signers.map((s, k) => (k === i ? { ...s, [key]: value } : s)) }));
  }
  protected addSigner(): void {
    this.form.update((f) => ({ ...f, signers: [...f.signers, { name: '', email: '' }] }));
  }
  protected removeSigner(i: number): void {
    this.form.update((f) => ({ ...f, signers: f.signers.filter((_, k) => k !== i) }));
  }
  protected create(send: boolean): void {
    this.tried.set(true);
    const f = this.form();
    const signersOk = f.signers.length > 0 && this.signerErrors().every((e) => !e.name && !e.email);
    if (!f.title.trim() || !f.module || !f.document.trim() || !signersOk) return;
    if (this.api) {
      this.store.save(this.store.post<{ request: { id: string; number: string } }>('signing-requests', {
        title: f.title.trim(), module: f.module, workflow: f.workflow || null, documentId: f.documentId || null, document: f.document.trim(), relatedRecord: f.record.trim() || null,
        signers: f.signers.map((s) => principalOf(s.email)), send
      }), ({ request }) => {
        this.drawerOpen.set(false);
        this.select(request.id, false);
        this.toast.show(send ? `${request.number} sent for signature` : `${request.number} saved as draft`);
      }, () => this.reload());
      return;
    }
    const max = this.requests().reduce((m, r) => Math.max(m, Number(r.id.slice(-5))), 0);
    const now = stamp();
    const created: SigningRequest = {
      id: `DSR-2026-${String(max + 1).padStart(5, '0')}`, title: f.title.trim(), module: f.module, record: f.record.trim() || '—', workflow: f.workflow,
      document: f.document.trim(), pages: 1, status: send ? 'In Progress' : 'Draft', createdBy: 'Demo Admin', createdOn: now,
      hash: Array.from({ length: 64 }, () => '0123456789abcdef'[Math.floor(Math.random() * 16)]).join(''),
      signers: f.signers.map((s) => ({ name: s.name.trim(), email: s.email.trim(), role: 'Signer', status: 'Pending' })),
      audit: [{ at: now, text: 'Document created by Demo Admin' }, ...(send ? [{ at: now, text: `Sent for signing (${f.signers.length} signers)` }] : [])]
    };
    this.requests.update((list) => [created, ...list]);
    this.select(created.id);
    this.drawerOpen.set(false);
    this.toast.show(send ? `${created.id} sent for signature` : `${created.id} saved as draft`);
  }
}
