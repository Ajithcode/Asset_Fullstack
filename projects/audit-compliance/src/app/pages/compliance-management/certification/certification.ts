import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Award, BadgePlus, CalendarCheck, CalendarDays, CircleCheck, CircleX, ClipboardCheck, Download, EllipsisVertical, Eye, FileBadge, FileText, Import,
  Layers, LucideAngularModule, Pencil, Plus, RefreshCw, Replace, Search, Settings, ShieldCheck, TriangleAlert, Info, X
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, dateLabel, downloadCsv, num, pct } from '../../../kit';
import {
  CheckSet, Cm1Kpi, Cm1Kpis, Cm1Logo, Cm1Modal, Cm1Pager, Cm1Status, Cm1Tab, Cm1Tabs, addMonthsIso, cmCrumbs, daysBetween, isoLabel, pageRows
} from '../cm1-common';
import {
  CERTIFICATIONS, CertForm, CertStatus, Certification, EMPTY_CERT, HistoryEntry, ISSUERS, OWNERS, REF_TODAY, RenewalStatus, SITES, STATUSES, TYPES,
  TYPE_TONE, historyOf, issuerLogo
} from './certification.data';
import { SiteScopeService, siteOfLocation } from 'shared-ui';

type MainTab = 'certifications' | 'bodies' | 'types' | 'calendar';
type DetailTab = 'overview' | 'assets' | 'documents' | 'renewal';

@Component({
  selector: 'ac-certification',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, Cm1Kpis, Cm1Tabs, Cm1Pager, Cm1Status, Cm1Logo, Cm1Modal],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../cm1-common.css', './certification.css'],
  templateUrl: './certification.html'
})
export class CertificationPage {
  private readonly toast = inject(Toast);

  protected readonly crumbs = cmCrumbs('Certification');
  protected readonly icons = {
    Award, Plus, Import, Download, Settings, Search, Pencil, EllipsisVertical, Eye, Replace, RefreshCw, CircleCheck, CircleX, FileText, CalendarCheck,
    ShieldCheck, BadgePlus, X
  };
  protected readonly types = TYPES;
  protected readonly statuses = STATUSES;
  protected readonly sites = SITES;
  protected readonly issuers = ISSUERS;
  protected readonly owners = OWNERS;
  protected readonly renewalStatuses: RenewalStatus[] = ['Not Started', 'In Progress', 'Submitted', 'Completed'];
  protected readonly isoLabel = isoLabel;
  protected readonly issuerLogo = issuerLogo;

  protected readonly mainTabs: Cm1Tab<MainTab>[] = [
    { key: 'certifications', label: 'Certifications', icon: Award },
    { key: 'bodies', label: 'Issuing Bodies', icon: BadgePlus },
    { key: 'types', label: 'Certification Types', icon: FileBadge },
    { key: 'calendar', label: 'Renewal Calendar', icon: CalendarDays }
  ];

  protected readonly certs = signal<Certification[]>(CERTIFICATIONS.map((c) => ({ ...c })));

  private readonly siteScope = inject(SiteScopeService);

  /** Rows of the site chosen in the header site selector. */

  protected readonly scoped = computed(() => this.siteScope.filter(this.certs(), (r) => siteOfLocation(r.site)));
  private readonly history = signal<Record<string, HistoryEntry[]>>({});

  /* ----- list ----- */
  protected readonly tab = signal<string>('certifications');
  protected readonly search = signal('');
  protected readonly type = signal('All');
  protected readonly status = signal('All');
  protected readonly site = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly checked = signal(new CheckSet());
  protected readonly menuId = signal<string | null>(null);
  protected readonly headMenu = signal(false);
  protected readonly settings = signal({ expiringWindow: 90, reminderDays: 60, autoRenewalTask: true });

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.scoped().filter((c) =>
      (this.type() === 'All' || c.type === this.type()) &&
      (this.status() === 'All' || c.status === this.status()) &&
      (this.site() === 'All' || c.site === this.site()) &&
      (!q || `${c.certNo} ${c.name} ${c.subtitle} ${c.issuer} ${c.scope} ${c.site}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));

  protected readonly bodyCards = computed(() => this.groupBy((c) => c.issuer));
  protected readonly typeCards = computed(() => this.groupBy((c) => c.type));

  /** Expired / overdue bucket, then the next 12 months by valid-until date */
  protected readonly calendar = computed(() => {
    const rows = this.filtered();
    const start = REF_TODAY.slice(0, 8) + '01';
    const months = Array.from({ length: 12 }, (_, i) => addMonthsIso(start, i).slice(0, 7));
    return [
      { label: 'Expired / overdue', items: rows.filter((c) => c.validUntil < start).sort((a, b) => a.validUntil.localeCompare(b.validUntil)) },
      ...months.map((m) => ({ label: isoLabel(`${m}-01`).slice(3), items: rows.filter((c) => c.validUntil.startsWith(m)) }))
    ];
  });

  protected readonly kpis = computed<Cm1Kpi[]>(() => {
    const rows = this.scoped();
    const total = rows.length;
    const count = (s: CertStatus) => rows.filter((c) => c.status === s).length;
    const share = (n: number) => `(${pct(total ? (n / total) * 100 : 0)})`;
    return [
      { label: 'Total Certifications', value: num(total), icon: ClipboardCheck, tone: 'purple' },
      { label: 'Valid', value: num(count('Valid')), suffix: share(count('Valid')), icon: CircleCheck, tone: 'green' },
      { label: `Expiring (≤ ${this.settings().expiringWindow} Days)`, value: num(count('Expiring')), suffix: share(count('Expiring')), icon: TriangleAlert, tone: 'amber' },
      { label: 'Expired', value: num(count('Expired')), suffix: share(count('Expired')), icon: CircleX, tone: 'red' },
      { label: 'Under Renewal', value: num(count('Under Renewal')), suffix: share(count('Under Renewal')), icon: RefreshCw, tone: 'purple' }
    ];
  });

  /* ----- detail ----- */
  protected readonly selectedId = signal(CERTIFICATIONS[0]?.id ?? '');
  protected readonly selected = computed(() => this.scoped().find((c) => c.id === this.selectedId()) ?? this.scoped()[0] ?? null);
  protected readonly detailTab = signal<string>('overview');
  protected readonly detailTabs = computed<Cm1Tab<DetailTab>[]>(() => {
    const c = this.selected();
    return [
      { key: 'overview', label: 'Overview', icon: Info },
      { key: 'assets', label: `Linked Assets (${c?.linkedAssets ?? 0})`, icon: Layers },
      { key: 'documents', label: `Documents (${c?.documents ?? 0})`, icon: FileText },
      { key: 'renewal', label: 'Renewal & History', icon: RefreshCw }
    ];
  });
  protected readonly daysLeft = computed(() => (this.selected() ? daysBetween(REF_TODAY, this.selected()!.validUntil) : 0));
  protected readonly checks = computed(() => {
    const c = this.selected();
    if (!c) return [];
    const days = this.daysLeft();
    return [
      { label: c.documents > 0 ? 'All required documents available' : 'Certificate document missing', ok: c.documents > 0 },
      { label: days >= 0 ? 'Within validity period' : 'Validity period has lapsed', ok: days >= 0 },
      { label: c.openNc ? `${c.openNc} open non-conformity` : 'No open non-conformities', ok: !c.openNc },
      { label: days <= 180 ? 'Eligible for renewal' : 'Renewal window opens 180 days before expiry', ok: days <= 180 && !c.openNc }
    ];
  });
  protected readonly selectedHistory = computed(() => {
    const c = this.selected();
    return c ? [...historyOf(c), ...(this.history()[c.id] ?? [])].reverse() : [];
  });
  protected readonly assetSample = computed(() => {
    const c = this.selected();
    if (!c) return [];
    const names = ['Chiller Unit', 'AHU', 'Fire Pump', 'Diesel Generator', 'Passenger Lift', 'LV Panel', 'Cooling Tower', 'Sprinkler Riser', 'Water Tank', 'UPS'];
    return Array.from({ length: Math.min(8, c.linkedAssets) }, (_, i) => ({
      id: `AST-${String(3000 + i * 23 + Number(c.id.slice(-3))).padStart(5, '0')}`,
      name: `${names[(i + c.name.length) % names.length]} ${String(i + 1).padStart(2, '0')}`,
      site: c.site === 'All Sites' ? SITES[1 + (i % (SITES.length - 1))]! : c.site,
      covered: i % 7 !== 6
    }));
  });
  protected readonly documentList = computed(() => {
    const c = this.selected();
    if (!c) return [];
    const names = [`${c.certNo} – Certificate.pdf`, 'Audit report.pdf', 'Scope annex.pdf', 'Surveillance report.pdf'];
    return Array.from({ length: c.documents }, (_, i) => ({ name: names[i % names.length]!, updated: isoLabel(addMonthsIso(c.issueDate, i * 4)) }));
  });

  /* ----- modals ----- */
  protected readonly modal = signal<'cert' | 'settings' | 'view' | null>(null);
  protected readonly editingId = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: CertForm = { ...EMPTY_CERT };
  protected settingsForm = { ...this.settings() };

  protected typeTone(t: string): string {
    return TYPE_TONE[t] ?? 'grey';
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected setTab(key: string): void {
    this.tab.set(key);
    this.page.set(1);
    this.menuId.set(null);
  }

  protected filterBy(kind: 'issuer' | 'type', value: string): void {
    if (kind === 'type') {
      this.type.set(value);
      this.search.set('');
    } else {
      this.type.set('All');
      this.search.set(value);
    }
    this.setTab('certifications');
  }

  protected select(c: Certification, tab?: DetailTab): void {
    this.selectedId.set(c.id);
    if (tab) this.detailTab.set(tab);
    this.menuId.set(null);
    this.headMenu.set(false);
  }

  protected toggleCheck(id: string, on: boolean): void {
    this.checked.set(this.checked().toggle(id, on));
  }

  protected toggleAll(on: boolean): void {
    this.checked.set(this.checked().setAll(this.paged().map((c) => c.id), on));
  }

  protected allChecked(): boolean {
    return this.checked().all(this.paged().map((c) => c.id));
  }

  protected days(c: Certification): number {
    return daysBetween(REF_TODAY, c.validUntil);
  }

  protected startRenewal(c: Certification): void {
    this.patch(c.id, { status: 'Under Renewal', renewal: 'In Progress' }, 'Renewal started');
    this.toast.show(`Renewal started for ${c.name}`);
  }

  protected setRenewal(c: Certification, renewal: RenewalStatus): void {
    if (renewal === 'Completed') {
      this.completeRenewal(c);
      return;
    }
    this.patch(c.id, { renewal, status: renewal === 'Not Started' ? c.status : 'Under Renewal' }, `Renewal status set to ${renewal}`);
    this.toast.show(`${c.certNo}: renewal ${renewal.toLowerCase()}`);
  }

  protected completeRenewal(c: Certification): void {
    const years = Math.max(1, Math.round(daysBetween(c.issueDate, c.validUntil) / 365));
    const issueDate = REF_TODAY;
    const validUntil = addMonthsIso(issueDate, years * 12);
    this.patch(c.id, { status: 'Valid', renewal: 'Completed', issueDate, validUntil, openNc: 0 }, `Renewed – valid until ${isoLabel(validUntil)}`);
    this.toast.show(`${c.name} renewed until ${isoLabel(validUntil)}`);
  }

  protected setStatus(c: Certification, status: CertStatus): void {
    this.patch(c.id, { status }, `Status set to ${status}`);
    this.toast.show(`${c.certNo} marked ${status}`);
  }

  protected remove(c: Certification): void {
    this.certs.update((list) => list.filter((x) => x.id !== c.id));
    this.checked.set(this.checked().toggle(c.id, false));
    if (this.selectedId() === c.id) this.selectedId.set(this.scoped()[0]?.id ?? '');
    this.menuId.set(null);
    this.headMenu.set(false);
    this.toast.show(`${c.name} deleted`);
  }

  protected downloadCert(c: Certification): void {
    const url = URL.createObjectURL(new Blob([
      `${c.name}\n${c.subtitle}\nCertificate No.: ${c.certNo}\nIssuing Body: ${c.issuer}\nScope: ${c.scope}\nIssued: ${isoLabel(c.issueDate)}\nValid Until: ${isoLabel(c.validUntil)}\n`
    ], { type: 'text/plain' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `${c.certNo}.txt`;
    a.click();
    URL.revokeObjectURL(url);
    this.toast.show(`${c.certNo} downloaded`);
  }

  protected replaceDoc(c: Certification, input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.patch(c.id, { documents: Math.max(1, c.documents) }, `Certificate document replaced (${file.name})`);
    this.toast.show(`Certificate replaced with ${file.name}`);
  }

  /* ----- create / edit ----- */
  protected openCreate(): void {
    this.form = { ...EMPTY_CERT };
    this.editingId.set(null);
    this.submitted.set(false);
    this.modal.set('cert');
  }

  protected openEdit(c: Certification): void {
    this.form = {
      certNo: c.certNo, name: c.name, subtitle: c.subtitle, type: c.type, issuer: c.issuer, scope: c.scope, site: c.site, owner: c.owner,
      issueDate: c.issueDate, validUntil: c.validUntil
    };
    this.editingId.set(c.id);
    this.selectedId.set(c.id);
    this.submitted.set(false);
    this.menuId.set(null);
    this.headMenu.set(false);
    this.modal.set('cert');
  }

  protected invalid(value: string): boolean {
    return this.submitted() && !value.trim();
  }

  protected datesInvalid(): boolean {
    return !!this.form.issueDate && !!this.form.validUntil && this.form.validUntil <= this.form.issueDate;
  }

  protected save(): void {
    this.submitted.set(true);
    const f = this.form;
    if (!f.certNo.trim() || !f.name.trim() || !f.type || !f.scope.trim() || !f.validUntil || this.datesInvalid()) return;
    const days = daysBetween(REF_TODAY, f.validUntil);
    const status: CertStatus = days < 0 ? 'Expired' : days <= this.settings().expiringWindow ? 'Expiring' : 'Valid';
    const fields = {
      certNo: f.certNo.trim(), name: f.name.trim(), subtitle: f.subtitle.trim(), type: f.type, issuer: f.issuer, scope: f.scope.trim(), site: f.site,
      owner: f.owner, issueDate: f.issueDate, validUntil: f.validUntil
    };
    const editing = this.editingId();
    if (editing) {
      const current = this.scoped().find((c) => c.id === editing);
      this.patch(editing, { ...fields, status: current?.status === 'Under Renewal' ? 'Under Renewal' : status }, 'Certificate details updated');
      this.toast.show(`${fields.name} updated`);
    } else {
      const max = this.scoped().reduce((m, c) => Math.max(m, Number(c.id.replace(/\D/g, '')) || 0), 0);
      const id = `CERT-${String(max + 1).padStart(4, '0')}`;
      const c: Certification = { id, ...fields, status, renewal: 'Not Started', openNc: 0, linkedAssets: 0, documents: 1 };
      this.certs.update((list) => [c, ...list]);
      this.selectedId.set(id);
      this.detailTab.set('overview');
      this.page.set(1);
      this.history.update((h) => ({ ...h, [id]: [{ at: dateLabel(), text: 'Certificate added', by: 'Demo Admin' }] }));
      this.toast.show(`${fields.name} added`);
    }
    this.modal.set(null);
  }

  protected openSettings(): void {
    this.settingsForm = { ...this.settings() };
    this.modal.set('settings');
  }

  protected saveSettings(): void {
    this.settings.set({ ...this.settingsForm });
    this.modal.set(null);
    this.toast.show('Settings saved');
  }

  protected onImport(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (file) this.toast.show(`${file.name} uploaded – certificates queued for validation`);
    input.value = '';
  }

  protected export(): void {
    const chosen = this.filtered().filter((c) => this.checked().has(c.id));
    const rows = chosen.length ? chosen : this.filtered();
    downloadCsv('certifications', ['Certificate No.', 'Certificate Name', 'Type', 'Issuing Body', 'Asset / Scope', 'Site', 'Issue Date', 'Valid Until', 'Days Remaining', 'Status', 'Renewal'],
      rows.map((c) => [c.certNo, c.name, c.type, c.issuer, c.scope, c.site, isoLabel(c.issueDate), isoLabel(c.validUntil), this.days(c), c.status, c.renewal]));
    this.toast.show(`Exported ${rows.length} certifications`);
  }

  private groupBy(key: (c: Certification) => string) {
    const map = new Map<string, Certification[]>();
    for (const c of this.scoped()) map.set(key(c), [...(map.get(key(c)) ?? []), c]);
    return [...map.entries()].map(([name, rows]) => ({
      name, total: rows.length,
      valid: rows.filter((c) => c.status === 'Valid').length,
      expiring: rows.filter((c) => c.status === 'Expiring' || c.status === 'Under Renewal').length,
      expired: rows.filter((c) => c.status === 'Expired').length
    })).sort((a, b) => b.total - a.total);
  }

  private patch(id: string, patch: Partial<Certification>, note: string): void {
    this.certs.update((list) => list.map((c) => (c.id === id ? { ...c, ...patch } : c)));
    this.history.update((h) => ({ ...h, [id]: [...(h[id] ?? []), { at: dateLabel(), text: note, by: 'Demo Admin' }] }));
    this.menuId.set(null);
    this.headMenu.set(false);
  }
}
