import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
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
import { AcApi, ImportResult, LIVE, distinct, fill, importNote, openFile, today, withDefaults } from '../../../api/ac-api';

const API = 'compliance-management/certifications';
/** Linked assets shown at once; the count beside them gives the full total */
const MAX_ASSETS = 200;

interface CertAsset { id: string; name: string; site: string; covered: boolean; }
interface CertDocument { id?: string; name: string; updated: string; url?: string; }
interface StoredDocument { id: string; name: string; date: string; url: string; }

/** A certificate as the service sends it on its own and after every change */
interface CertDetail {
  certification: Certification;
  assets: CertAsset[];
  documents: StoredDocument[];
  history: { date: string; text: string; by: string | null }[];
}
interface CertOptions { issuers: string[]; teams: string[]; owners: { name: string }[]; places: { sites: string[] }; }
interface Settings { expiringWindow: number; reminderDays: number; autoRenewalTask: boolean; }

/** The options given first, then the others that occur */
function addTo(options: string[], values: string[]): string[] {
  return [...options, ...distinct(values).filter((v) => !options.includes(v))];
}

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
  private readonly api = inject(AcApi);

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
  protected readonly selectedHistory = computed<HistoryEntry[]>(() => {
    if (LIVE) return this.detail()?.history ?? [];
    const c = this.selected();
    return c ? [...historyOf(c), ...(this.history()[c.id] ?? [])].reverse() : [];
  });
  protected readonly assetSample = computed<CertAsset[]>(() => {
    if (LIVE) return this.detail()?.assets ?? [];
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
  protected readonly documentList = computed<CertDocument[]>(() => {
    if (LIVE) return this.detail()?.documents ?? [];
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

  /* ----- live data ----- */
  private readonly liveDetail = signal<{ key?: string; assets: CertAsset[]; documents: CertDocument[]; history: HistoryEntry[] } | null>(null);
  /** The loaded detail, once it is that of the selected certificate */
  private readonly detail = computed(() => (this.liveDetail()?.key === this.selected()?.key ? this.liveDetail() : null));
  private readonly selectedKey = computed(() => this.selected()?.key);

  constructor() {
    if (!LIVE) return;
    void this.api.read(() => this.reload());
    effect(() => {
      const key = this.selectedKey();
      if (key) untracked(() => this.loadDetail(key));
    });
  }

  private async reload(): Promise<void> {
    const [options, settings, rows] = await Promise.all([
      this.api.get<CertOptions>(`${API}/options`), this.api.get<Settings>(`${API}/settings`), this.api.all<Certification>(API)
    ]);
    const certs = rows.map((c) => this.toCert(c));
    fill(SITES, addTo(['All Sites'], [...options.places.sites, ...certs.map((c) => c.site)]));
    fill(ISSUERS, addTo(options.issuers, certs.map((c) => c.issuer)));
    fill(OWNERS, addTo(options.teams, [...options.owners.map((o) => o.name), ...certs.map((c) => c.owner)]));
    this.settings.set(settings);
    this.certs.set(certs);
  }

  private toCert(row: Certification): Certification {
    return withDefaults({ subtitle: '' }, row) as Certification;
  }

  private loadDetail(key: string): void {
    void this.api.read(async () => {
      const detail = await this.api.get<CertDetail>(`${API}/${key}`);
      if (this.selectedKey() === key) this.apply(detail);
    });
  }

  /** Shows the certificate as the service has it now; a new one comes first. */
  private apply(d: CertDetail): Certification {
    const saved = this.toCert(d.certification);
    this.certs.update((list) => (list.some((c) => c.key === saved.key) ? list.map((c) => (c.key === saved.key ? saved : c)) : [saved, ...list]));
    if (saved.key === this.selectedKey()) this.liveDetail.set({
      key: saved.key,
      assets: d.assets.slice(0, MAX_ASSETS).map((a) => withDefaults({ name: '–', site: '–' }, a) as CertAsset),
      documents: d.documents.map((f) => ({ id: f.id, name: f.name, updated: isoLabel(f.date), url: f.url })),
      history: d.history.map((h) => ({ at: isoLabel(h.date), text: h.text, by: h.by ?? '–' }))
    });
    return saved;
  }

  /** Sends one change of a certificate and shows the result; `message` gets the certificate as saved. Resolves true when it went through. */
  private change(send: () => Promise<CertDetail>, message: (saved: Certification) => string): Promise<boolean> {
    this.menuId.set(null);
    this.headMenu.set(false);
    return this.api.run(async () => message(this.apply(await send())));
  }

  /** Stores the file and puts it on the certificate, in the place of `replaces` if given. */
  private store(c: Certification, file: File, replaces: string | undefined, message: string): void {
    void this.change(async () => {
      const url = await this.api.upload(file);
      await this.api.post(`${API}/${c.key}/documents`, { documents: [{ name: file.name, url, size: file.size }], replaces });
      return this.api.get<CertDetail>(`${API}/${c.key}`);
    }, () => message);
  }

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
    if (LIVE) {
      void this.change(() => this.api.put(`${API}/${c.key}/renewal`, { renewal: 'In Progress' }), () => `Renewal started for ${c.name}`);
      return;
    }
    this.patch(c.id, { status: 'Under Renewal', renewal: 'In Progress' }, 'Renewal started');
    this.toast.show(`Renewal started for ${c.name}`);
  }

  protected setRenewal(c: Certification, renewal: RenewalStatus): void {
    if (renewal === 'Completed') {
      this.completeRenewal(c);
      return;
    }
    if (LIVE) {
      void this.sendRenewal(c, renewal, () => `${c.certNo}: renewal ${renewal.toLowerCase()}`);
      return;
    }
    this.patch(c.id, { renewal, status: renewal === 'Not Started' ? c.status : 'Under Renewal' }, `Renewal status set to ${renewal}`);
    this.toast.show(`${c.certNo}: renewal ${renewal.toLowerCase()}`);
  }

  /** Shows the chosen step at once; if it is refused the select goes back to what it was. */
  private async sendRenewal(c: Certification, renewal: RenewalStatus, message: (saved: Certification) => string): Promise<void> {
    const show = (value: RenewalStatus) => this.certs.update((list) => list.map((x) => (x.key === c.key ? { ...x, renewal: value } : x)));
    show(renewal);
    const done = await this.change(() => this.api.put(`${API}/${c.key}/renewal`, { renewal }), message);
    if (!done) setTimeout(() => show(c.renewal));
  }

  protected completeRenewal(c: Certification): void {
    if (LIVE) {
      void this.sendRenewal(c, 'Completed', (saved) => `${c.name} renewed until ${isoLabel(saved.validUntil)}`);
      return;
    }
    const years = Math.max(1, Math.round(daysBetween(c.issueDate, c.validUntil) / 365));
    const issueDate = REF_TODAY;
    const validUntil = addMonthsIso(issueDate, years * 12);
    this.patch(c.id, { status: 'Valid', renewal: 'Completed', issueDate, validUntil, openNc: 0 }, `Renewed – valid until ${isoLabel(validUntil)}`);
    this.toast.show(`${c.name} renewed until ${isoLabel(validUntil)}`);
  }

  protected setStatus(c: Certification, status: CertStatus): void {
    if (LIVE) {
      void this.change(() => this.api.put(`${API}/${c.key}/status`, { status }), (saved) => `${c.certNo} marked ${saved.status}`);
      return;
    }
    this.patch(c.id, { status }, `Status set to ${status}`);
    this.toast.show(`${c.certNo} marked ${status}`);
  }

  protected remove(c: Certification): void {
    if (LIVE) {
      this.menuId.set(null);
      this.headMenu.set(false);
      if (!confirm(`Delete ${c.certNo} – ${c.name}?`)) return;
      void this.api.run(async () => {
        await this.api.delete(`${API}/${c.key}`);
        this.certs.update((list) => list.filter((x) => x.key !== c.key));
        this.checked.set(this.checked().toggle(c.id, false));
        if (this.selectedId() === c.id) this.selectedId.set(this.scoped()[0]?.id ?? '');
        return `${c.name} deleted`;
      });
      return;
    }
    this.certs.update((list) => list.filter((x) => x.id !== c.id));
    this.checked.set(this.checked().toggle(c.id, false));
    if (this.selectedId() === c.id) this.selectedId.set(this.scoped()[0]?.id ?? '');
    this.menuId.set(null);
    this.headMenu.set(false);
    this.toast.show(`${c.name} deleted`);
  }

  protected viewCert(c: Certification): void {
    if (LIVE) this.downloadCert(c);
    else this.modal.set('view');
  }

  /** Live: opens the stored file at `fileUrl`, or else the certificate's first document. */
  protected downloadCert(c: Certification, fileUrl?: string): void {
    if (LIVE) {
      if (fileUrl) {
        openFile(fileUrl);
        return;
      }
      void this.api.run(async () => {
        const [first] = await this.api.get<StoredDocument[]>(`${API}/${c.key}/documents`);
        if (!first) return `No document has been uploaded for ${c.certNo} yet`;
        openFile(first.url);
        return undefined;
      });
      return;
    }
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
    if (LIVE) {
      const first = this.detail()?.documents[0];
      if (!first && c.documents) {
        this.toast.show('The documents are still loading. Please try again.');
        return;
      }
      if (first && !confirm(`Replace ${first.name} with ${file.name}?`)) return;
      this.store(c, file, first?.id, first ? `Certificate replaced with ${file.name}` : `${file.name} uploaded`);
      return;
    }
    this.patch(c.id, { documents: Math.max(1, c.documents) }, `Certificate document replaced (${file.name})`);
    this.toast.show(`Certificate replaced with ${file.name}`);
  }

  /** Documents tab. Live: a file with the name of one that is there takes its place, any other is added. */
  protected uploadDoc(c: Certification, input: HTMLInputElement): void {
    if (!LIVE) {
      this.replaceDoc(c, input);
      return;
    }
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const same = this.detail()?.documents.find((d) => d.name === file.name);
    if (same && !confirm(`${file.name} is there already. Replace it?`)) return;
    this.store(c, file, same?.id, `${file.name} ${same ? 'replaced' : 'uploaded'}`);
  }

  /* ----- create / edit ----- */
  protected openCreate(): void {
    this.form = LIVE ? { ...EMPTY_CERT, issueDate: today(), validUntil: '' } : { ...EMPTY_CERT };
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
    if (LIVE) {
      const id = this.editingId();
      const key = this.certs().find((c) => c.id === id)?.key;
      void this.api.run(async () => {
        const saved = this.apply(id ? await this.api.put<CertDetail>(`${API}/${key}`, f) : await this.api.post<CertDetail>(API, f));
        this.selectedId.set(saved.id);
        if (!id) {
          this.detailTab.set('overview');
          this.page.set(1);
        }
        this.modal.set(null);
        return `${saved.name} ${id ? 'updated' : 'added'}`;
      });
      return;
    }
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
    if (LIVE) {
      void this.api.read(async () => {
        this.settings.set(await this.api.get<Settings>(`${API}/settings`));
        this.settingsForm = { ...this.settings() };
        this.modal.set('settings');
      });
      return;
    }
    this.settingsForm = { ...this.settings() };
    this.modal.set('settings');
  }

  protected saveSettings(): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.put(`${API}/settings`, this.settingsForm);
        this.modal.set(null);
        await this.api.read(() => this.reload());
        return 'Settings saved';
      });
      return;
    }
    this.settings.set({ ...this.settingsForm });
    this.modal.set(null);
    this.toast.show('Settings saved');
  }

  protected onImport(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (LIVE) {
      input.value = '';
      if (!file) return;
      void this.api.run(async () => {
        const r = await this.api.sendFile<ImportResult>(`${API}/import`, file);
        await this.api.read(() => this.reload());
        return importNote(file.name, r);
      });
      return;
    }
    if (file) this.toast.show(`${file.name} uploaded – certificates queued for validation`);
    input.value = '';
  }

  protected export(): void {
    const chosen = this.filtered().filter((c) => this.checked().has(c.id));
    const rows = chosen.length ? chosen : this.filtered();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.exportRows(`${API}/export`, 'certifications.csv', rows.map((c) => c.id));
        return `Exported ${rows.length} certifications`;
      });
      return;
    }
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
