import { Component, EventEmitter, Input, Output, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ArrowRight, BadgeCheck, CircleCheck, Hexagon, LucideAngularModule, Plug, Plus, Search, ShieldCheck, Unplug } from 'lucide-angular';
import { MkCard, Toast, dateLabel, num } from '../../kit';
import {
  CERTIFICATES, PROVIDERS, Provider, SIGNATURE_TABS, SIGNATURE_TEMPLATES, SIGNERS, SIGNING_WORKFLOWS, Signer, SigningWorkflow, TODAY
} from './signature-common.data';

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
        @if (page === 1) {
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
      @if (look.type === 'image') { <lucide-icon [img]="BadgeCheck" [size]="look.fontSize * 1.3" /> }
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
export class SignatureExtra {
  @Input({ required: true }) tab = '';
  private readonly toast = inject(Toast);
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

  // Compliance & settings
  private readonly settingsInit: ComplianceSettings = { defaultType: 'Digital Signature (PKI)', hash: 'SHA-256', timestamp: true, otp: true, retention: 10, reminderDays: 2, expiryDays: 14, auditPdf: true };
  protected readonly settings = signal<ComplianceSettings>({ ...this.settingsInit });
  protected setSetting<K extends keyof ComplianceSettings>(key: K, value: ComplianceSettings[K]): void {
    this.settings.update((s) => ({ ...s, [key]: value }));
  }
  protected saveSettings(): void {
    const s = this.settings();
    if (!(s.retention >= 1) || !(s.expiryDays >= 1) || !(s.reminderDays >= 0)) { this.toast.show('Enter valid retention, expiry and reminder values'); return; }
    this.toast.show('Compliance settings saved');
  }
  protected cancelSettings(): void {
    this.settings.set({ ...this.settingsInit });
  }
}
