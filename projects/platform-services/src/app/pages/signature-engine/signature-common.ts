import { Component, EventEmitter, Input, OnChanges, Output, SimpleChanges, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ArrowRight, BadgeCheck, CircleCheck, Hexagon, LucideAngularModule, Plug, Plus, Search, ShieldCheck, Unplug } from 'lucide-angular';
import { MkCard, Toast, dateLabel, num } from '../../kit';
import {
  CERTIFICATES, PROVIDERS, Provider, SIGNATURE_TABS, SIGNATURE_TEMPLATES, SIGNERS, SIGNING_WORKFLOWS, Signer, SigningWorkflow, TODAY
} from './signature-common.data';
import {
  ApiPage, ApiProviders, ApiRequestOptions, ApiSignatureSettings, ApiSignerRow, ApiTemplate, ApiWorkflow, NO_OPTIONS, SignatureStore, at, peopleLeft, principalOf, workflowsFor
} from './signature-store';

/** GET / PUT signature-engine/profile: the signer's own name, initials, designation and signature picture */
interface ApiProfile { displayName: string; initials: string | null; designation: string | null; hasSignatureImage: boolean; hasInitialsImage: boolean; updatedAt: string | null }
/** GET signatures/mine: what I signed */
interface ApiMySignature {
  id: string; number: string; meaning: string; reason: string | null; signedAt: string; status?: string | null; revokedAt?: string | null; revokeReason?: string | null;
  requestNumber?: string | null; subject: { reference: string | null; title: string | null; recordId: string | null; documentCode: string | null };
}
/** GET signatures/{id}/verify */
interface ApiSealCheck { valid: boolean; status: string; notes: string[] }
const MAX_SIGNATURE_KB = 200;

/** Tab bar shared by all Signature Engine pages; menu pages are router links, the rest emit `select` */
@Component({
  selector: 'sps-signature-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './signature-common.css'],
  template: `
    <nav class="etabs" aria-label="Signature Engine">
      @for (t of tabs; track t.key) {
        @if (t.route) {
          <a class="etab" [class.active]="active === t.key" [routerLink]="t.route" (click)="select.emit(t.key)"><lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}</a>
        } @else {
          <button type="button" class="etab" [class.active]="active === t.key" (click)="select.emit(t.key)"><lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}</button>
        }
      }
    </nav>
  `
})
export class SignatureTabs {
  @Input({ required: true }) active = '';
  @Output() readonly select = new EventEmitter<string>();
  protected readonly tabs = SIGNATURE_TABS;
}

/** Stylised document page (logo, title, text lines, purple waves). Signatures / stamps are projected on top. */
@Component({
  selector: 'sps-mock-doc',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['./signature-common.css'],
  template: `
    <div class="doc-wrap" [class.full]="full">
      <article class="doc" [style.zoom]="zoom / 100">
        <span class="doc-wave-top"></span>
        <div class="doc-logo"><lucide-icon [img]="Hexagon" [size]="26" /><span>purple<b>IQ</b><small>PEOPLE · ASSET · ENVIRONMENT</small></span></div>
        <h3 class="doc-title">{{ title }}</h3>
        @if (note) { <p class="doc-note">{{ note }}</p> }
        @else if (page === 1) {
          <div class="doc-lines"><i style="width:100%"></i><i style="width:96%"></i><i style="width:58%"></i></div>
          @if (table) {
            <div class="doc-table">@for (c of cells; track $index) { <span></span> }</div>
            <div class="doc-lines"><i style="width:55%"></i><i style="width:40%"></i></div>
          } @else {
            <div class="doc-lines"><i style="width:100%"></i><i style="width:92%"></i><i style="width:70%"></i></div>
            <div class="doc-lines"><i style="width:100%"></i><i style="width:84%"></i></div>
          }
        } @else {
          <p class="doc-page">Page {{ page }} of {{ pages }}</p>
          <div class="doc-lines"><i style="width:100%"></i><i style="width:94%"></i><i style="width:98%"></i><i style="width:62%"></i></div>
          <div class="doc-lines"><i style="width:100%"></i><i style="width:88%"></i><i style="width:76%"></i></div>
        }
        <div class="doc-overlay"><ng-content /></div>
        <span class="doc-wave-bottom"></span>
      </article>
    </div>
  `
})
export class MockDoc {
  @Input({ required: true }) title = '';
  @Input() page = 1;
  @Input() pages = 1;
  @Input() zoom = 100;
  @Input() table = false;
  @Input() full = false;
  /** Shown in place of the sample text lines */
  @Input() note = '';
  protected readonly Hexagon = Hexagon;
  protected readonly cells = Array.from({ length: 9 });
}

/** What a stamp looks like; the Stamp page edits these live */
export interface StampLook {
  type: 'text' | 'image';
  text: string;
  textColor: string;
  borderColor: string;
  borderStyle: string;
  font: string;
  fontSize: number;
  /** Picture of an image stamp (data URL) */
  image?: string;
}

/** Renders a stamp (text box or round seal) with optional signer / date lines */
@Component({
  selector: 'sps-stamp-view',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['./signature-common.css'],
  template: `
    <div class="stamp" [class.seal]="look.type === 'image'" [style.color]="look.textColor" [style.border-color]="look.borderColor"
         [style.border-style]="look.borderStyle" [style.font-family]="look.font" [style.transform]="'rotate(' + rotate + 'deg) scale(' + scale + ')'">
      @if (look.type === 'image' && look.image) { <img class="stamp-pic" [src]="look.image" alt="" /> }
      @else if (look.type === 'image') { <lucide-icon [img]="BadgeCheck" [size]="look.fontSize * 1.3" /> }
      <span class="stamp-text" [style.font-size.px]="look.type === 'image' ? look.fontSize * 0.45 : look.fontSize">{{ look.text || 'STAMP' }}</span>
      @if (name) { <span class="stamp-meta">By: {{ name }}</span> }
      @if (date) { <span class="stamp-meta">On: {{ date }}</span> }
    </div>
  `
})
export class StampView {
  @Input({ required: true }) look!: StampLook;
  @Input() name = '';
  @Input() date = '';
  @Input() rotate = 0;
  @Input() scale = 1;
  protected readonly BadgeCheck = BadgeCheck;
}

interface ComplianceSettings {
  defaultType: string;
  hash: string;
  timestamp: boolean;
  otp: boolean;
  retention: number;
  reminderDays: number;
  expiryDays: number;
  auditPdf: boolean;
}

/** Content of the in-page tabs (Templates, Signer Management, Signing Workflows, Certificates & Providers, Compliance & Settings) */
@Component({
  selector: 'sps-signature-extra',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCard],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './signature-common.css'],
  templateUrl: './signature-common.html'
})
export class SignatureExtra implements OnChanges {
  @Input({ required: true }) tab = '';
  private readonly toast = inject(Toast);
  protected readonly store = inject(SignatureStore);
  protected readonly api = this.store.api;
  protected readonly Search = Search;
  protected readonly Plus = Plus;
  protected readonly ArrowRight = ArrowRight;
  protected readonly BadgeCheck = BadgeCheck;
  protected readonly ShieldCheck = ShieldCheck;
  protected readonly CircleCheck = CircleCheck;
  protected readonly Plug = Plug;
  protected readonly Unplug = Unplug;
  protected readonly num = num;

  // Templates
  protected readonly tplQuery = signal('');
  protected readonly templates = computed(() => {
    const q = this.tplQuery().trim().toLowerCase();
    return SIGNATURE_TEMPLATES.filter((t) => !q || `${t.name} ${t.docType} ${t.module}`.toLowerCase().includes(q));
  });
  protected readonly apiTemplates = signal<ApiTemplate[]>([]);
  protected readonly shownTemplates = computed(() => {
    const q = this.tplQuery().trim().toLowerCase();
    return this.apiTemplates().filter((t) => !q || `${t.name} ${t.documentType ?? ''} ${t.module ?? ''}`.toLowerCase().includes(q));
  });
  protected useTemplate(name: string): void {
    this.toast.show(`New signing request started from "${name}"`);
  }

  // Signers
  protected readonly signers = signal<Signer[]>(SIGNERS);
  protected readonly signerDraft = signal({ name: '', email: '', organisation: '', role: '' });
  protected readonly signerTried = signal(false);
  protected readonly emailOk = computed(() => /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(this.signerDraft().email.trim()));
  protected setSigner(key: 'name' | 'email' | 'organisation' | 'role', value: string): void {
    this.signerDraft.update((d) => ({ ...d, [key]: value }));
  }
  protected addSigner(): void {
    this.signerTried.set(true);
    const d = this.signerDraft();
    if (!d.name.trim() || !this.emailOk()) return;
    if (this.api) {
      this.store.save(this.store.post('signers', { name: d.name.trim(), email: d.email.trim(), organisation: d.organisation.trim(), role: d.role.trim() }), () => {
        this.signerDraft.set({ name: '', email: '', organisation: '', role: '' });
        this.signerTried.set(false);
        this.toast.show(`${d.name.trim()} added`);
      }, () => this.load());
      return;
    }
    this.signers.update((list) => [...list, { name: d.name.trim(), email: d.email.trim(), organisation: d.organisation.trim() || 'External', role: d.role.trim() || 'Signer', verified: false, signatures: 0 }]);
    this.signerDraft.set({ name: '', email: '', organisation: '', role: '' });
    this.signerTried.set(false);
    this.toast.show(`${d.name.trim()} added – verification email sent`);
  }
  protected verify(s: Signer): void {
    this.signers.update((list) => list.map((x) => (x === s ? { ...x, verified: true } : x)));
    this.toast.show(`${s.name} verified`);
  }

  // Workflows
  protected readonly workflows = signal<SigningWorkflow[]>(SIGNING_WORKFLOWS);
  protected toggleWorkflow(w: SigningWorkflow): void {
    this.workflows.update((list) => list.map((x) => (x === w ? { ...x, active: !x.active } : x)));
    this.toast.show(`${w.name} ${w.active ? 'deactivated' : 'activated'}`);
  }

  // Certificates & providers
  protected readonly providers = signal<Provider[]>(PROVIDERS);
  protected readonly certificates = CERTIFICATES.map((c) => {
    const to = new Date(c.validTo);
    const days = Math.round((to.getTime() - TODAY.getTime()) / 86_400_000);
    return { ...c, validLabel: dateLabel(to), status: days < 0 ? 'Expired' : days <= 60 ? 'Expiring' : 'Valid' };
  });
  protected toggleProvider(p: Provider): void {
    const status = p.status === 'Connected' ? 'Disconnected' : 'Connected';
    this.providers.update((list) => list.map((x) => (x === p ? { ...x, status } : x)));
    this.toast.show(`${p.name} ${status.toLowerCase()}`);
  }

  // ===== Api mode: what a tab shows is read when it opens =====
  ngOnChanges(changes: SimpleChanges): void {
    if (changes['tab']) this.load();
  }
  private load(): void {
    if (this.tab === 'templates') {
      this.store.read<ApiTemplate[]>('templates', 'templates', (t) => this.apiTemplates.set(t));
      this.store.read<ApiRequestOptions>('options', 'signing-requests/options', (o) => this.options.set(o));
      this.store.readPeople();
    } else if (this.tab === 'signers') this.store.read<ApiPage<ApiSignerRow>>('signers', 'signers', (p) => { this.signerRows.set(p.items); this.signerTotal.set(p.total); }, { pageSize: 200 });
    else if (this.tab === 'workflows') this.store.read<ApiWorkflow[]>('workflows', 'workflows', (w) => this.apiWorkflows.set(w));
    else if (this.tab === 'certs') this.store.read<ApiProviders>('providers', 'providers', (p) => this.store.providers.set(p));
    else if (this.tab === 'compliance') {
      this.store.read<ApiSignatureSettings>('settings', 'settings', (s) => this.takeSettings(s));
      this.readProfile();
      this.readMine();
    }
  }

  /** What the next click on a "delete" button really deletes */
  protected readonly confirm = signal('');
  private sure(key: string): boolean {
    if (this.confirm() === key) { this.confirm.set(''); return true; }
    this.confirm.set(key);
    return false;
  }

  // New template
  protected readonly options = signal<ApiRequestOptions>(NO_OPTIONS);
  private readonly blankTemplate = { name: '', documentType: '', module: '', workflowId: '', documentName: '', fields: '', signers: [] as string[] };
  protected readonly tpl = signal({ ...this.blankTemplate });
  protected readonly tplTried = signal(false);
  protected readonly tplFlows = computed(() => workflowsFor(this.options().workflows, this.tpl().module));
  protected readonly tplPeople = peopleLeft(this.store, () => this.tpl().signers);
  protected setTpl(change: Partial<typeof this.blankTemplate>): void {
    this.tpl.update((t) => ({ ...t, ...change }));
  }
  protected addTplSigner(value: string): void {
    if (value) this.setTpl({ signers: [...this.tpl().signers, value] });
  }
  protected dropTplSigner(value: string): void {
    this.setTpl({ signers: this.tpl().signers.filter((s) => s !== value) });
  }
  protected saveTemplate(): void {
    this.tplTried.set(true);
    const t = this.tpl();
    if (!t.name.trim() || !t.module || !t.documentName.trim()) return;
    this.store.save(this.store.post('templates', {
      name: t.name.trim(), documentType: t.documentType.trim(), module: t.module, workflowId: t.workflowId || null, documentName: t.documentName.trim(), fields: Number(t.fields) || null,
      signers: t.signers.map(principalOf)
    }), () => { this.tpl.set({ ...this.blankTemplate }); this.tplTried.set(false); this.toast.show(`Template ${t.name.trim()} added`); }, () => this.load());
  }
  protected useApiTemplate(t: ApiTemplate): void {
    this.store.save(this.store.post<{ request: { id: string; number: string } }>(`templates/${t.id}/use`), ({ request }) => {
      this.toast.show(`Draft ${request.number} made from "${t.name}"`);
      this.store.showRequest(request.id);
    });
  }
  protected toggleTemplate(t: ApiTemplate): void {
    const status = t.status === 'Active' ? 'Inactive' : 'Active';
    this.store.save(this.store.put(`templates/${t.id}`, { status }), () => this.toast.show(`${t.name} ${status === 'Active' ? 'activated' : 'deactivated'}`), () => this.load());
  }
  protected deleteTemplate(t: ApiTemplate): void {
    if (this.sure(t.id)) this.store.save(this.store.remove(`templates/${t.id}`), () => this.toast.show(`${t.name} deleted`), () => this.load());
  }

  // Signer directory
  protected readonly signerRows = signal<ApiSignerRow[]>([]);
  protected readonly signerTotal = signal(0);
  protected verifyApi(s: ApiSignerRow): void {
    this.store.save(this.store.post('signers/verify', { name: s.name, email: s.email, role: s.role }), () => this.toast.show(`${s.name} verified`), () => this.load());
  }
  protected removeSigner(s: ApiSignerRow): void {
    if (this.sure(s.key)) this.store.save(this.store.remove(`signers/${s.contactId}`), () => this.toast.show(`${s.name} removed`), () => this.load());
  }

  // Workflows of the server
  protected readonly apiWorkflows = signal<ApiWorkflow[]>([]);
  private readonly blankFlow = { name: '', kind: 'Signing', mode: 'Sequential', steps: '', dueDays: '' };
  protected readonly flow = signal({ ...this.blankFlow });
  protected readonly flowTried = signal(false);
  protected readonly flowSteps = computed(() => this.flow().steps.split(',').map((s) => s.trim()).filter(Boolean));
  protected setFlow(change: Partial<typeof this.blankFlow>): void {
    this.flow.update((f) => ({ ...f, ...change }));
  }
  protected saveFlow(): void {
    this.flowTried.set(true);
    const f = this.flow();
    if (!f.name.trim() || !this.flowSteps().length) return;
    this.store.save(this.store.post('workflows', { name: f.name.trim(), kind: f.kind, mode: f.mode, dueDays: Number(f.dueDays) || null, steps: this.flowSteps().map((label) => ({ label })) }),
      () => { this.flow.set({ ...this.blankFlow }); this.flowTried.set(false); this.toast.show(`Workflow ${f.name.trim()} added`); }, () => this.load());
  }
  protected toggleApiWorkflow(w: ApiWorkflow, box: EventTarget | null): void {
    const on = w.workflow.status === 'Active';
    this.store.save(this.store.put(`workflows/${w.workflow.id}`, { status: on ? 'Inactive' : 'Active' }), () => this.toast.show(`${w.workflow.name} ${on ? 'deactivated' : 'activated'}`), () => {
      (box as HTMLInputElement).checked = on;  // as it was, until the list is read again
      this.load();
    });
  }
  protected deleteWorkflow(w: ApiWorkflow): void {
    if (this.sure(w.workflow.id)) this.store.save(this.store.remove(`workflows/${w.workflow.id}`), () => this.toast.show(`${w.workflow.name} deleted`), () => this.load());
  }

  // Settings of the server
  protected readonly limits = signal<ApiSignatureSettings | null>(null);
  private takeSettings(s: ApiSignatureSettings): void {
    this.limits.set(s);
    this.settings.update((x) => ({ ...x, retention: s.retentionYears, expiryDays: s.expiryDays, reminderDays: s.reminderDays, auditPdf: s.auditCertificate, timestamp: false, otp: false }));
  }

  // Compliance & settings
  private readonly settingsInit: ComplianceSettings = { defaultType: 'Digital Signature (PKI)', hash: 'SHA-256', timestamp: true, otp: true, retention: 10, reminderDays: 2, expiryDays: 14, auditPdf: true };
  protected readonly settings = signal<ComplianceSettings>({ ...this.settingsInit });
  protected setSetting<K extends keyof ComplianceSettings>(key: K, value: ComplianceSettings[K]): void {
    this.settings.update((s) => ({ ...s, [key]: value }));
  }
  protected saveSettings(): void {
    const s = this.settings();
    if (!(s.retention >= 1) || !(s.expiryDays >= 1) || !(s.reminderDays >= 0)) { this.toast.show('Enter valid retention, expiry and reminder values'); return; }
    if (this.api) {
      this.store.save(this.store.put<ApiSignatureSettings>('settings', { retentionYears: s.retention, expiryDays: s.expiryDays, reminderDays: s.reminderDays, auditCertificate: s.auditPdf }),
        (saved) => { this.takeSettings(saved); this.toast.show('Compliance settings saved'); });
      return;
    }
    this.toast.show('Compliance settings saved');
  }
  protected cancelSettings(): void {
    const saved = this.limits();
    if (this.api) { if (saved) this.takeSettings(saved); return; }
    this.settings.set({ ...this.settingsInit });
  }

  // ===== My signature (api mode): profile used when I sign, and what I signed =====
  protected readonly at = at;
  protected readonly profile = signal<ApiProfile | null>(null);
  protected readonly profileDraft = signal({ displayName: '', initials: '', designation: '' });
  /** A new picture chosen (data URL), not saved yet */
  protected readonly newPicture = signal('');
  protected readonly picture = signal('');
  protected setProfile(key: 'displayName' | 'initials' | 'designation', value: string): void {
    this.profileDraft.update((d) => ({ ...d, [key]: value }));
  }
  private readProfile(): void {
    this.store.read<ApiProfile>('profile', 'profile', (p) => this.takeProfile(p));
  }
  private takeProfile(p: ApiProfile): void {
    this.profile.set(p);
    this.profileDraft.set({ displayName: p.displayName ?? '', initials: p.initials ?? '', designation: p.designation ?? '' });
    this.newPicture.set('');
    if (this.picture()) URL.revokeObjectURL(this.picture());
    this.picture.set('');
    if (p.hasSignatureImage) this.store.picture('profile/image', (url) => this.picture.set(url));
  }
  protected choosePicture(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (file.type !== 'image/png' || file.size > MAX_SIGNATURE_KB * 1024) { this.toast.show(`Choose a PNG picture of at most ${MAX_SIGNATURE_KB} KB`); return; }
    const reader = new FileReader();
    reader.onload = () => this.newPicture.set(String(reader.result ?? ''));
    reader.readAsDataURL(file);
  }
  protected saveProfile(clearPicture = false): void {
    const d = this.profileDraft();
    if (!d.displayName.trim()) { this.toast.show('Enter the name to sign with'); return; }
    if (d.initials.trim().length > 5) { this.toast.show('Initials are at most 5 characters'); return; }
    this.store.save(this.store.put<ApiProfile>('profile', {
      displayName: d.displayName.trim(), initials: d.initials.trim() || null, designation: d.designation.trim() || null,
      signatureImage: clearPicture ? null : this.newPicture() || null, clearImages: clearPicture
    }), (p) => { this.takeProfile(p); this.toast.show(clearPicture ? 'Signature picture removed' : 'Signature profile saved'); });
  }

  protected readonly mySignatures = signal<ApiMySignature[]>([]);
  protected readonly sigChecks = signal<Record<string, string>>({});
  protected readonly revokingSig = signal('');
  protected readonly sigRevokeReason = signal('');
  private readMine(): void {
    this.store.read<ApiMySignature[]>('mine', 'signatures/mine', (list) => this.mySignatures.set(list), { limit: 100 });
  }
  protected signedWhat(s: ApiMySignature): string {
    return [s.subject.documentCode ?? s.subject.reference ?? s.subject.recordId, s.subject.title].filter(Boolean).join(' – ') || '—';
  }
  protected verifySignature(s: ApiMySignature): void {
    this.store.read<ApiSealCheck>('verify', `signatures/${s.id}/verify`, (v) =>
      this.sigChecks.update((all) => ({ ...all, [s.id]: (v.valid ? 'Valid' : 'Not valid') + (v.notes.length ? ` – ${v.notes.join('; ')}` : '') })));
  }
  protected startSigRevoke(s: ApiMySignature): void {
    this.revokingSig.set(this.revokingSig() === s.id ? '' : s.id);
    this.sigRevokeReason.set('');
  }
  protected revokeSignature(s: ApiMySignature): void {
    const reason = this.sigRevokeReason().trim();
    if (!reason || reason.length > 500) { this.toast.show('Give the reason (at most 500 characters)'); return; }
    this.store.save(this.store.post(`signatures/${s.id}/revoke`, { reason }), () => { this.revokingSig.set(''); this.toast.show(`${s.number} revoked`); }, () => this.readMine());
  }
}
