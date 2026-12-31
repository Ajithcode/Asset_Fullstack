import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Boxes, Calendar, CalendarDays, Check, CircleCheck, CircleX, ClipboardCheck, Download, EllipsisVertical, ExternalLink, FileText, Import, Info,
  Landmark, Layers, List, ListChecks, LucideAngularModule, Pencil, Plus, Search, Settings, TriangleAlert, UserRound, Users
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, downloadCsv, nextId, num, pct } from '../../../kit';
import {
  CheckSet, Cm1Kpi, Cm1Kpis, Cm1Logo, Cm1Modal, Cm1Pager, Cm1Status, Cm1Tab, Cm1Tabs, addMonthsIso, cmCrumbs, isoLabel, pageRows
} from '../cm1-common';
import {
  AUTHORITIES, Authority, AuthorityForm, AuthorityStatus, CATEGORIES, COUNTRIES, ContactForm, EMPTY_AUTHORITY, FREQUENCIES, LinkedAsset, Obligation,
  ObligationStatus, STATUSES, TODAY_ISO, buildObligations, linkedAssetsOf
} from './regulatory-authority.data';
import { AcApi, ImportResult, LIVE, distinct, fill, importNote, withDefaults } from '../../../api/ac-api';

const API = 'compliance-management/authorities';
/** Linked assets shown at once; the count beside them gives the full total */
const MAX_ASSETS = 200;

/** What the service answers after a change to an authority */
interface AuthorityDetail {
  authority: Authority;
  obligations: Obligation[];
}

type MainTab = 'authority' | 'regulations' | 'obligations' | 'calendar';
type DetailTab = 'overview' | 'regulations' | 'obligations' | 'assets';
type ModalKind = 'authority' | 'contact' | 'settings' | 'regulation' | null;

function toAuthority(row: Authority): Authority {
  const a = withDefaults({ country: '', website: '', description: '' }, row) as Authority;
  return {
    ...a, logo: { icon: Landmark, tone: 'purple' }, website: a.website.replace(/^https?:\/\//i, ''),
    contacts: a.contacts.map((c) => withDefaults({ phone: '–' }, c) as typeof c)
  };
}

function toObligation(row: Obligation): Obligation {
  return withDefaults({ regulation: '–', owner: '–', nextDue: '' }, row) as Obligation;
}

@Component({
  selector: 'ac-regulatory-authority',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, Cm1Kpis, Cm1Tabs, Cm1Pager, Cm1Status, Cm1Logo, Cm1Modal],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../cm1-common.css', './regulatory-authority.css'],
  templateUrl: './regulatory-authority.html'
})
export class RegulatoryAuthorityPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);

  protected readonly crumbs = cmCrumbs('Regulatory Authority');
  protected readonly icons = {
    Landmark, Plus, Import, Download, Settings, Search, Pencil, EllipsisVertical, ExternalLink, Users, UserRound, CircleCheck, Check, FileText,
    ListChecks, Boxes, Info, Calendar
  };
  protected readonly countries = COUNTRIES;
  protected readonly categories = CATEGORIES;
  protected readonly statuses = STATUSES;
  protected readonly frequencies = FREQUENCIES;
  protected readonly isoLabel = isoLabel;
  protected readonly num = num;

  protected readonly mainTabs: Cm1Tab<MainTab>[] = [
    { key: 'authority', label: 'Regulatory Authority', icon: Landmark },
    { key: 'regulations', label: 'Regulations', icon: FileText },
    { key: 'obligations', label: 'Obligations', icon: ClipboardCheck },
    { key: 'calendar', label: 'Compliance Calendar', icon: CalendarDays }
  ];

  /* ----- data ----- */
  protected readonly authorities = signal<Authority[]>(AUTHORITIES.map((a) => ({ ...a })));
  /** Status changes made on obligations (id → status) */
  private readonly obligationPatch = signal<Record<string, ObligationStatus>>({});
  protected readonly obligations = computed<Obligation[]>(() => {
    if (LIVE) return this.liveObligations();
    const patch = this.obligationPatch();
    return this.authorities().flatMap((a) => buildObligations(a)).map((o) => (patch[o.id] ? { ...o, status: patch[o.id]! } : o));
  });

  /* ----- list state ----- */
  protected readonly tab = signal<string>('authority');
  protected readonly search = signal('');
  protected readonly country = signal('All');
  protected readonly status = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly checked = signal(new CheckSet());
  protected readonly menuCode = signal<string | null>(null);
  protected readonly headMenu = signal(false);
  protected readonly settings = signal({ showInactive: true, reminderDays: 30, emailDigest: true });

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.authorities().filter((a) =>
      (this.settings().showInactive || a.status === 'Active') &&
      (this.country() === 'All' || a.country === this.country()) &&
      (this.status() === 'All' || a.status === this.status()) &&
      (!q || `${a.code} ${a.name} ${a.country} ${a.category}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));

  /** Regulations of the authorities that pass the country / status filters */
  protected readonly regulationRows = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.scoped().flatMap((a) => a.regulations.map((r) => ({ ...r, authority: a })))
      .filter((r) => !q || `${r.name} ${r.ref} ${r.authority.code} ${r.authority.name}`.toLowerCase().includes(q));
  });
  protected readonly pagedRegulations = computed(() => pageRows(this.regulationRows(), this.page(), this.size()));

  protected readonly obligationRows = computed(() => {
    const q = this.search().trim().toLowerCase();
    const codes = new Set(this.scoped().map((a) => a.code));
    return this.obligations()
      .filter((o) => codes.has(o.authority) && (!q || `${o.id} ${o.title} ${o.regulation} ${o.authority} ${o.owner}`.toLowerCase().includes(q)))
      .sort((x, y) => this.rank(x.status) - this.rank(y.status) || (x.nextDue || '9999').localeCompare(y.nextDue || '9999'));
  });
  protected readonly pagedObligations = computed(() => pageRows(this.obligationRows(), this.page(), this.size()));

  /** Next 12 months of obligations, grouped by month */
  protected readonly calendar = computed(() => {
    const months = Array.from({ length: 12 }, (_, i) => addMonthsIso(TODAY_ISO.slice(0, 8) + '01', i).slice(0, 7));
    return months.map((m) => ({
      label: isoLabel(`${m}-01`).slice(3),
      items: this.obligationRows().filter((o) => o.nextDue.startsWith(m))
    }));
  });

  protected readonly listTotal = computed(() => {
    switch (this.tab()) {
      case 'regulations': return this.regulationRows().length;
      case 'obligations': return this.obligationRows().length;
      default: return this.filtered().length;
    }
  });

  protected readonly kpis = computed<Cm1Kpi[]>(() => {
    const ob = this.obligations();
    const total = ob.length;
    const count = (s: ObligationStatus) => ob.filter((o) => o.status === s).length;
    const share = (n: number) => `(${pct(total ? (n / total) * 100 : 0)})`;
    return [
      { label: 'Total Authorities', value: num(this.authorities().length), icon: Landmark, tone: 'purple' },
      { label: 'Regulations Mapped', value: num(this.authorities().reduce((s, a) => s + a.regulations.length, 0)), icon: FileText, tone: 'blue' },
      { label: 'Compliance Items', value: num(total), icon: ClipboardCheck, tone: 'purple' },
      { label: 'Compliant', value: num(count('Compliant')), suffix: share(count('Compliant')), icon: CircleCheck, tone: 'green' },
      { label: 'Due Soon', value: num(count('Due Soon')), suffix: share(count('Due Soon')), icon: TriangleAlert, tone: 'amber' },
      { label: 'Non-Compliant', value: num(count('Non-Compliant')), suffix: share(count('Non-Compliant')), icon: CircleX, tone: 'red' }
    ];
  });

  /* ----- selection / detail ----- */
  protected readonly selectedCode = signal<string>(AUTHORITIES[0]?.code ?? '');
  protected readonly selected = computed(() => this.authorities().find((a) => a.code === this.selectedCode()) ?? this.authorities()[0] ?? null);
  protected readonly detailTab = signal<string>('overview');
  protected readonly detailTabs = computed<Cm1Tab<DetailTab>[]>(() => {
    const a = this.selected();
    return [
      { key: 'overview', label: 'Overview', icon: Info },
      { key: 'regulations', label: `Regulations (${a?.regulations.length ?? 0})`, icon: FileText },
      { key: 'obligations', label: `Obligations (${a?.obligations ?? 0})`, icon: List },
      { key: 'assets', label: 'Linked Assets', icon: Layers }
    ];
  });
  protected readonly selectedObligations = computed(() => {
    const code = this.selected()?.code;
    return this.obligations().filter((o) => o.authority === code);
  });
  protected readonly selectedAssets = computed(() => {
    const a = this.selected();
    if (LIVE) return this.liveAssets().key === a?.key ? this.liveAssets().rows : [];
    return a ? linkedAssetsOf(a) : [];
  });

  /* ----- modals ----- */
  protected readonly modal = signal<ModalKind>(null);
  protected readonly editingCode = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: AuthorityForm = { ...EMPTY_AUTHORITY };
  protected contact: ContactForm = { dept: '', email: '', phone: '' };
  protected regulation = { name: '', ref: '', frequency: 'Annual' };
  protected settingsForm = { ...this.settings() };

  /* ----- live data ----- */
  private readonly liveObligations = signal<Obligation[]>([]);
  private readonly liveAssets = signal<{ key?: string; rows: LinkedAsset[] }>({ rows: [] });
  private readonly selectedKey = computed(() => this.selected()?.key);

  constructor() {
    if (!LIVE) return;
    void this.api.read(() => this.reload());
    effect(() => {
      const key = this.selectedKey();
      if (key) untracked(() => void this.api.read(() => this.loadAssets(key)));
    });
  }

  private async reload(): Promise<void> {
    const [settings, authorities, obligations] = await Promise.all([
      this.api.get<{ showInactive: boolean; reminderDays: number; emailDigest: boolean }>(`${API}/settings`),
      this.api.all<Authority>(API, { all: true }), this.api.all<Obligation>(`${API}/obligations`, { all: true })
    ]);
    const rows = authorities.map(toAuthority);
    fill(COUNTRIES, [...COUNTRIES, ...distinct(rows.map((a) => a.country)).filter((c) => !COUNTRIES.includes(c))]);
    this.settings.set(settings);
    this.authorities.set(rows);
    this.liveObligations.set(obligations.map(toObligation));
  }

  private async loadAssets(key: string): Promise<void> {
    const rows = await this.api.get<LinkedAsset[]>(`${API}/${key}/assets`);
    if (this.selectedKey() === key) this.liveAssets.set({ key, rows: rows.slice(0, MAX_ASSETS).map((x) => withDefaults({ name: '–', site: '–', status: '–' }, x) as LinkedAsset) });
  }

  /** Shows the authority as the service has it after a change; a new one comes first. */
  private apply(detail: AuthorityDetail): Authority {
    const saved = toAuthority(detail.authority);
    this.authorities.update((list) => (list.some((a) => a.key === saved.key) ? list.map((a) => (a.key === saved.key ? saved : a)) : [saved, ...list]));
    this.liveObligations.update((list) => [...list.filter((o) => o.authorityKey !== saved.key), ...detail.obligations.map(toObligation)]);
    return saved;
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected setTab(key: string): void {
    this.tab.set(key);
    this.page.set(1);
    this.menuCode.set(null);
  }

  protected select(a: Authority, tab?: DetailTab): void {
    this.selectedCode.set(a.code);
    if (tab) this.detailTab.set(tab);
    this.menuCode.set(null);
    this.headMenu.set(false);
  }

  protected selectByCode(code: string, tab?: DetailTab): void {
    const a = this.authorities().find((x) => x.code === code);
    if (a) this.select(a, tab);
  }

  protected toggleCheck(code: string, on: boolean): void {
    this.checked.set(this.checked().toggle(code, on));
  }

  protected toggleAll(on: boolean): void {
    this.checked.set(this.checked().setAll(this.paged().map((a) => a.code), on));
  }

  protected allChecked(): boolean {
    return this.checked().all(this.paged().map((a) => a.code));
  }

  protected setStatus(a: Authority, status: AuthorityStatus): void {
    if (LIVE) {
      this.menuCode.set(null);
      this.headMenu.set(false);
      void this.api.run(async () => {
        this.apply(await this.api.put<AuthorityDetail>(`${API}/${a.key}/status`, { status }));
        return `${a.code} marked ${status}`;
      });
      return;
    }
    this.patch(a.code, { status });
    this.menuCode.set(null);
    this.headMenu.set(false);
    this.toast.show(`${a.code} marked ${status}`);
  }

  protected remove(a: Authority): void {
    if (LIVE) {
      this.menuCode.set(null);
      this.headMenu.set(false);
      if (!confirm(`Delete ${a.code} – ${a.name}?`)) return;
      void this.api.run(async () => {
        await this.api.delete(`${API}/${a.key}`);
        this.authorities.update((list) => list.filter((x) => x.key !== a.key));
        this.liveObligations.update((list) => list.filter((o) => o.authorityKey !== a.key));
        this.checked.set(this.checked().toggle(a.code, false));
        if (this.selectedCode() === a.code) this.selectedCode.set(this.authorities()[0]?.code ?? '');
        return `${a.code} removed`;
      });
      return;
    }
    this.authorities.update((list) => list.filter((x) => x.code !== a.code));
    this.checked.set(this.checked().toggle(a.code, false));
    if (this.selectedCode() === a.code) this.selectedCode.set(this.authorities()[0]?.code ?? '');
    this.menuCode.set(null);
    this.headMenu.set(false);
    this.toast.show(`${a.code} removed`);
  }

  protected setObligation(o: Obligation, status: ObligationStatus): void {
    if (LIVE) {
      void this.api.run(async () => {
        const saved = toObligation(await this.api.put<Obligation>(`${API}/${o.authorityKey}/obligations/${o.number}/status`, { status }));
        this.liveObligations.update((list) => list.map((x) => (x.id === o.id ? saved : x)));
        return `${o.id} marked ${saved.status}`;
      });
      return;
    }
    this.obligationPatch.update((p) => ({ ...p, [o.id]: status }));
    this.toast.show(`${o.id} marked ${status}`);
  }

  /* ----- create / edit ----- */
  protected openCreate(): void {
    this.form = { ...EMPTY_AUTHORITY };
    this.editingCode.set(null);
    this.submitted.set(false);
    this.modal.set('authority');
  }

  protected openEdit(a: Authority): void {
    this.form = { code: a.code, name: a.name, country: a.country, category: a.category, status: a.status, website: a.website, description: a.description };
    this.editingCode.set(a.code);
    this.submitted.set(false);
    this.menuCode.set(null);
    this.headMenu.set(false);
    this.selectedCode.set(a.code);
    this.modal.set('authority');
  }

  protected invalid(value: string): boolean {
    return this.submitted() && !value.trim();
  }

  protected codeTaken(): boolean {
    const code = this.form.code.trim().toUpperCase();
    return !!code && code !== this.editingCode() && this.authorities().some((a) => a.code === code);
  }

  protected saveAuthority(): void {
    this.submitted.set(true);
    const f = this.form;
    if (!f.code.trim() || !f.name.trim() || !f.category || this.codeTaken()) return;
    const code = f.code.trim().toUpperCase();
    const editing = this.editingCode();
    if (LIVE) {
      const key = this.authorities().find((a) => a.code === editing)?.key;
      void this.api.run(async () => {
        const saved = this.apply(editing ? await this.api.put<AuthorityDetail>(`${API}/${key}`, f) : await this.api.post<AuthorityDetail>(API, f));
        this.selectedCode.set(saved.code);
        if (!editing) {
          this.detailTab.set('overview');
          this.page.set(1);
        } else if (saved.code !== editing) {
          this.checked.set(this.checked().toggle(editing, false));
        }
        this.modal.set(null);
        return `${saved.code} ${editing ? 'updated' : 'added'}`;
      });
      return;
    }
    if (editing) {
      this.authorities.update((list) => list.map((a) => (a.code === editing ? {
        ...a, code, name: f.name.trim(), country: f.country, category: f.category, status: f.status, website: f.website.trim(), description: f.description.trim()
      } : a)));
      this.selectedCode.set(code);
      this.toast.show(`${code} updated`);
    } else {
      const a: Authority = {
        code, name: f.name.trim(), country: f.country, category: f.category, status: f.status, logo: { icon: Landmark, tone: 'purple' },
        website: f.website.trim(), description: f.description.trim() || 'No description yet.', contacts: [], scope: [], regulations: [],
        obligations: 0, dueSoon: 0, nonCompliant: 0, linkedAssets: 0
      };
      this.authorities.update((list) => [a, ...list]);
      this.selectedCode.set(code);
      this.detailTab.set('overview');
      this.page.set(1);
      this.toast.show(`${code} added`);
    }
    this.modal.set(null);
  }

  protected openContact(): void {
    this.contact = { dept: '', email: '', phone: '' };
    this.submitted.set(false);
    this.modal.set('contact');
  }

  protected saveContact(): void {
    this.submitted.set(true);
    const a = this.selected();
    const c = this.contact;
    if (!a || !c.dept.trim() || !c.email.trim()) return;
    if (LIVE) {
      void this.api.run(async () => {
        this.apply(await this.api.post<AuthorityDetail>(`${API}/${a.key}/contacts`, c));
        this.modal.set(null);
        return `Contact added to ${a.code}`;
      });
      return;
    }
    this.patch(a.code, { contacts: [...a.contacts, { dept: c.dept.trim(), email: c.email.trim(), phone: c.phone.trim() || '–' }] });
    this.modal.set(null);
    this.toast.show(`Contact added to ${a.code}`);
  }

  protected openRegulation(): void {
    const a = this.selected();
    this.regulation = { name: '', ref: a && !LIVE ? nextId(a.regulations.map((r) => r.ref), `${a.code}-REG-`, 3) : '', frequency: 'Annual' };
    this.submitted.set(false);
    this.modal.set('regulation');
  }

  protected saveRegulation(): void {
    this.submitted.set(true);
    const a = this.selected();
    const r = this.regulation;
    if (!a || !r.name.trim() || !r.ref.trim()) return;
    if (LIVE) {
      void this.api.run(async () => {
        this.apply(await this.api.post<AuthorityDetail>(`${API}/${a.key}/regulations`, r));
        this.modal.set(null);
        return `${r.ref.trim()} mapped to ${a.code}`;
      });
      return;
    }
    this.patch(a.code, { regulations: [...a.regulations, { name: r.name.trim(), ref: r.ref.trim(), frequency: r.frequency }] });
    this.modal.set(null);
    this.toast.show(`${r.ref.trim()} mapped to ${a.code}`);
  }

  protected openSettings(): void {
    if (LIVE) {
      void this.api.read(async () => {
        this.settings.set(await this.api.get(`${API}/settings`));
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
        this.page.set(1);
        this.modal.set(null);
        await this.api.read(() => this.reload());
        return 'Settings saved';
      });
      return;
    }
    this.settings.set({ ...this.settingsForm });
    this.page.set(1);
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
    if (file) this.toast.show(`${file.name} uploaded – authorities queued for validation`);
    input.value = '';
  }

  protected export(): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.exportLive();
        return 'Export downloaded';
      });
      return;
    }
    switch (this.tab()) {
      case 'regulations':
        downloadCsv('authority-regulations', ['Reference No.', 'Regulation / Standard', 'Authority', 'Compliance Frequency'],
          this.regulationRows().map((r) => [r.ref, r.name, r.authority.code, r.frequency]));
        break;
      case 'obligations':
      case 'calendar':
        downloadCsv('authority-obligations', ['ID', 'Obligation', 'Authority', 'Regulation', 'Frequency', 'Next Due', 'Owner', 'Status'],
          this.obligationRows().map((o) => [o.id, o.title, o.authority, o.regulation, o.frequency, isoLabel(o.nextDue), o.owner, o.status]));
        break;
      default: {
        const chosen = this.filtered().filter((a) => this.checked().has(a.code));
        const rows = chosen.length ? chosen : this.filtered();
        downloadCsv('regulatory-authorities', ['Authority Code', 'Regulatory Authority', 'Country', 'Category', 'Status', 'Regulations', 'Obligations', 'Website'],
          rows.map((a) => [a.code, a.name, a.country, a.category, a.status, a.regulations.length, a.obligations, a.website]));
      }
    }
    this.toast.show('Export downloaded');
  }

  private exportLive(): Promise<void> {
    const all = { all: true };
    switch (this.tab()) {
      case 'regulations':
        return this.api.exportRows(`${API}/regulations/export`, 'authority-regulations.csv', this.regulationRows().map((r) => r.id!), all);
      case 'obligations':
      case 'calendar':
        return this.api.exportRows(`${API}/obligations/export`, 'authority-obligations.csv', this.obligationRows().map((o) => `${o.authorityKey}-${o.number}`), all);
      default: {
        const chosen = this.filtered().filter((a) => this.checked().has(a.code));
        return this.api.exportRows(`${API}/export`, 'regulatory-authorities.csv', (chosen.length ? chosen : this.filtered()).map((a) => a.key!), all);
      }
    }
  }

  protected exportOne(a: Authority): void {
    if (LIVE) {
      this.headMenu.set(false);
      void this.api.run(async () => {
        await this.api.download(`${API}/${a.key}/regulations/export`, `authority-${a.code.toLowerCase()}.csv`);
        return `${a.code} regulations exported`;
      });
      return;
    }
    downloadCsv(`authority-${a.code.toLowerCase()}`, ['Reference No.', 'Regulation / Standard', 'Compliance Frequency'], a.regulations.map((r) => [r.ref, r.name, r.frequency]));
    this.headMenu.set(false);
    this.toast.show(`${a.code} regulations exported`);
  }

  private scoped(): Authority[] {
    return this.authorities().filter((a) =>
      (this.settings().showInactive || a.status === 'Active') &&
      (this.country() === 'All' || a.country === this.country()) &&
      (this.status() === 'All' || a.status === this.status()));
  }

  private rank(s: ObligationStatus): number {
    return s === 'Non-Compliant' ? 0 : s === 'Due Soon' ? 1 : 2;
  }

  private patch(code: string, patch: Partial<Authority>): void {
    this.authorities.update((list) => list.map((a) => (a.code === code ? { ...a, ...patch } : a)));
  }
}
