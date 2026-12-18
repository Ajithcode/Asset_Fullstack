import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowDown, CalendarDays, Check, ChevronLeft, ChevronRight, CircleCheck, CircleX, Clock, Copy, Download, ExternalLink, FileText, History, Hourglass,
  LucideAngularModule, Maximize, Minimize, PenLine, Plus, Send, Settings, Trash2, Users, X, Bell
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, num } from '../../../kit';
import { MockDoc, SignatureExtra, SignatureTabs } from '../signature-common';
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
}

const STATUS_TONE: Record<RequestStatus, string> = { Completed: 'green', 'In Progress': 'blue', Draft: 'grey', Declined: 'red', Cancelled: 'red' };
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** "27 Nov 2026 16:30" */
function stamp(d = new Date()): string {
  return `${dateLabel(d)} ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}

@Component({
  selector: 'sps-signature-digital-signature',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, SignatureTabs, SignatureExtra, MockDoc],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../signature-common.css', './digital-signature.css'],
  templateUrl: './digital-signature.html'
})
export class DigitalSignaturePage {
  private readonly toast = inject(Toast);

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

  protected readonly esign = E_SIGNATURE;
  protected readonly modules = SIGNING_MODULES;
  protected readonly workflows = SIGNING_WORKFLOW_NAMES;
  protected readonly statusTone = STATUS_TONE;
  protected readonly tab = signal('digital-signature');

  protected readonly requests = signal<SigningRequest[]>(structuredClone(SIGNING_REQUESTS));
  protected readonly selectedId = signal('DSR-2026-00456');
  protected readonly req = computed(() => this.requests().find((r) => r.id === this.selectedId()) ?? this.requests()[0]!);

  // ===== KPIs: design figures moved by the status changes made on this page =====
  protected readonly kpis = computed<Kpi[]>(() => {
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

  protected shortHash(h: string): string {
    return `${h.slice(0, 14)}...${h.slice(-4)}`;
  }

  private patch(fn: (r: SigningRequest) => SigningRequest): void {
    const id = this.selectedId();
    this.requests.update((list) => list.map((r) => (r.id === id ? fn(r) : r)));
  }
  private log(r: SigningRequest, text: string, done = false): SigningRequest {
    return { ...r, audit: [...r.audit, { at: stamp(), text, done }] };
  }

  protected select(id: string): void {
    this.selectedId.set(id);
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
    this.patch((x) => {
      const signers = x.signers.map((s, k): RequestSigner => (k === i ? { ...s, status: 'Signed', at: stamp() } : s));
      const done = signers.every((s) => s.status === 'Signed');
      return this.log({ ...x, signers, status: done ? 'Completed' : x.status }, `Signed by ${signer.name}${done ? ' –' : ''}`, done);
    });
    this.toast.show(`${signer.name} signed ${r.id}`);
  }
  protected remind(s: RequestSigner): void {
    this.toast.show(`Reminder sent to ${s.email}`);
  }

  // ===== Actions =====
  protected sendForSignature(): void {
    const r = this.req();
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
    this.toast.show(r.status === 'Completed' ? `Downloading ${r.document.replace(/\s+/g, '_')}_signed.pdf` : 'The signed copy is available once all signers have signed');
  }
  protected readonly confirmCancel = signal(false);
  protected cancelRequest(): void {
    const r = this.req();
    if (r.status === 'Completed' || r.status === 'Cancelled' || r.status === 'Declined') { this.toast.show(`A ${r.status.toLowerCase()} request cannot be cancelled`); return; }
    this.confirmCancel.set(true);
  }
  protected doCancel(): void {
    this.patch((x) => this.log({ ...x, status: 'Cancelled' }, 'Request cancelled by Demo Admin'));
    this.confirmCancel.set(false);
    this.toast.show(`${this.req().id} cancelled`);
  }
  protected copyHash(): void {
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
  protected readonly signerErrors = computed(() => this.form().signers.map((s) => ({ name: !s.name.trim(), email: !EMAIL.test(s.email.trim()) })));

  private blank(): NewRequest {
    return { title: '', module: '', record: '', workflow: SIGNING_WORKFLOW_NAMES[0]!, document: '', signers: [{ name: '', email: '' }, { name: '', email: '' }] };
  }
  protected openNew(): void {
    this.form.set(this.blank());
    this.tried.set(false);
    this.drawerOpen.set(true);
  }
  protected setForm<K extends keyof NewRequest>(key: K, value: NewRequest[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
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
