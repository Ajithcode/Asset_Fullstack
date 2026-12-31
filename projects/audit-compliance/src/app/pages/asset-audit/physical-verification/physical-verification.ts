import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Barcode, Check, ChartColumn, CircleCheck, CircleCheckBig, CircleMinus, CircleX, ClipboardCheck, Download, Image, LucideAngularModule, LucideIconData,
  Plus, RotateCcw, ScanBarcode, ScanLine, Search, Settings, Smartphone, TriangleAlert, X
} from 'lucide-angular';
import { MkCrumbs, MkToast, Toast, downloadCsv, num, pct } from '../../../kit';
import { CartesianChart, ChartSeries, ChartSlice, DonutChart, RA_COLORS } from '../../../kit/charts';
import { AA_CRUMBS, AA_USER, AaKpi, AaKpis, AaPager, AaStatus, HQ_LOCATIONS, KIND_ICONS, aaDateTime, kindOf, aaNow, aaPageRows } from '../aa1-common';
import { AUDIT_CAMPAIGNS, Evidence, SEED_ASSETS, SITE, VERIFY_STATUSES, VerifyAsset, VerifyStatus } from './physical-verification.data';
import { SiteScopeService, siteOfLocation } from 'shared-ui';
import { AcApi, LIVE, distinct, localDateTime, seg, withDefaults } from '../../../api/ac-api';

type Tab = 'verification' | 'exceptions' | 'notfound' | 'summary';
interface OpenCampaign { code: string; name: string; checkedOutBy: string | null; }
type AssetRow = Omit<VerifyAsset, 'kind'> & { tag: string | null; assetType: string | null; inRegister: boolean };

/** A checked asset as the service sends it, for this page */
function assetOf(r: AssetRow): VerifyAsset {
  const text = { category: '', location: '', serial: '', assignedTo: '', verifiedBy: '', remarks: '', evidence: [] };
  return { ...withDefaults(text as unknown as VerifyAsset, r), kind: kindOf(r.name, r.assetType, r.category), verifiedOn: localDateTime(r.verifiedOn) };
}

type Action = 'Verified' | 'Variance' | 'Not Found' | 'Not Applicable';

@Component({
  selector: 'ac-physical-verification',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCrumbs, MkToast, AaKpis, AaPager, AaStatus, DonutChart, CartesianChart],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../aa1-common.css', './physical-verification.css'],
  templateUrl: './physical-verification.html'
})
export class PhysicalVerificationPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);
  private readonly openCampaigns = signal<OpenCampaign[]>([]);

  protected readonly crumbs = [...AA_CRUMBS, { label: 'Physical Verification' }];
  protected readonly icons = {
    Barcode, Check, ChartColumn, CircleCheck, CircleCheckBig, CircleX, ClipboardCheck, Download, Image, Plus, RotateCcw, ScanBarcode, ScanLine,
    Search, Settings, Smartphone, TriangleAlert, X
  };
  protected readonly kindIcons = KIND_ICONS;
  protected readonly site = LIVE ? 'All Locations' : SITE;
  protected get locations(): string[] {
    return this.places();
  }
  protected readonly statuses = VERIFY_STATUSES;
  protected get campaigns(): string[] {
    return LIVE ? this.openCampaigns().map((c) => `${c.code} – ${c.name}`) : AUDIT_CAMPAIGNS;
  }
  protected readonly dateTime = aaDateTime;
  protected readonly actions: { value: Action; label: string; hint: string }[] = [
    { value: 'Verified', label: 'Verified', hint: '(Asset found and matched)' },
    { value: 'Variance', label: 'Variance', hint: '(Details not matching)' },
    { value: 'Not Found', label: 'Not Found', hint: '(Asset missing)' },
    { value: 'Not Applicable', label: 'Not Applicable', hint: '(Out of scope)' }
  ];

  protected readonly assets = signal<VerifyAsset[]>(structuredClone(SEED_ASSETS));

  private readonly siteScope = inject(SiteScopeService);

  /** Rows of the site chosen in the header site selector. */

  protected readonly scoped = computed(() => this.siteScope.filter(this.assets(), (r) => siteOfLocation(r.location)));
  /** Locations to filter and chart by: with live data, those of the campaign's assets */
  private readonly places = computed(() => (LIVE ? distinct(this.assets().map((r) => r.location)) : HQ_LOCATIONS));
  protected readonly tab = signal<Tab>('verification');
  protected readonly campaign = signal(LIVE ? '' : AUDIT_CAMPAIGNS[0]!);
  protected readonly checkedOut = signal(false);

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly location = signal('All');
  protected readonly status = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(8);
  protected readonly checked = signal<Set<string>>(new Set());

  private count(s: VerifyStatus): number {
    return this.scoped().filter((r) => r.status === s).length;
  }
  protected readonly varianceCount = computed(() => this.count('Variance'));
  protected readonly notFoundCount = computed(() => this.count('Not Found'));

  protected readonly kpis = computed<AaKpi[]>(() => {
    const total = this.scoped().length;
    const share = (n: number) => `(${pct((n / (total || 1)) * 100)})`;
    const v = this.count('Verified');
    const notChecked = this.count('Not Checked');
    return [
      { label: 'Total Assets (In Scope)', value: num(total), icon: ClipboardCheck, tone: 'purple' },
      { label: 'Verified', value: num(v), suffix: share(v), icon: CircleCheck, tone: 'green' },
      { label: 'Variance', value: num(this.varianceCount()), suffix: share(this.varianceCount()), icon: TriangleAlert, tone: 'amber' },
      { label: 'Not Found', value: num(this.notFoundCount()), suffix: share(this.notFoundCount()), icon: CircleX, tone: 'red' },
      { label: 'Not Checked', value: num(notChecked), suffix: share(notChecked), icon: CircleMinus, tone: 'grey' }
    ];
  });

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const tab = this.tab();
    return this.scoped().filter((r) =>
      (tab !== 'exceptions' || r.status === 'Variance') &&
      (tab !== 'notfound' || r.status === 'Not Found') &&
      (this.location() === 'All' || r.location === this.location()) &&
      (tab !== 'verification' || this.status() === 'All' || r.status === this.status()) &&
      (!q || `${r.id} ${r.name} ${r.serial}`.toLowerCase().includes(q))
    );
  });
  protected readonly lastPage = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.size())));
  protected readonly paged = computed(() => aaPageRows(this.filtered(), this.page(), this.size()));
  protected readonly pageStart = computed(() => (Math.min(this.page(), this.lastPage()) - 1) * this.size());
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.id)));

  /* ----- selection + verify form ----- */
  protected readonly selectedId = signal<string | null>(LIVE ? null : 'AST-0028');
  protected readonly selected = computed(() => this.scoped().find((r) => r.id === this.selectedId()) ?? null);
  protected lookup = LIVE ? '' : 'AST-0028';
  protected action: Action = 'Verified';
  protected remarks = '';
  protected readonly evidence = signal<Evidence[]>([]);

  /* ----- summary tab ----- */
  protected readonly statusSlices = computed<ChartSlice[]>(() => [
    { name: 'Verified', value: this.count('Verified'), color: '#16a34a' },
    { name: 'Variance', value: this.count('Variance'), color: RA_COLORS.orange },
    { name: 'Not Found', value: this.count('Not Found'), color: RA_COLORS.red },
    { name: 'Not Checked', value: this.count('Not Checked'), color: '#b8b8c2' },
    { name: 'Not Applicable', value: this.count('Not Applicable'), color: RA_COLORS.lavender }
  ].filter((s) => s.value > 0));
  protected readonly locLabels = computed(() => this.places().map((l) => l.replace(' - ', '\n')));
  protected readonly locSeries = computed<ChartSeries[]>(() => {
    const rows = this.scoped();
    const by = (pred: (r: VerifyAsset) => boolean) => this.places().map((l) => rows.filter((r) => r.location === l && pred(r)).length);
    return [
      { name: 'Verified', color: '#16a34a', type: 'bar', values: by((r) => r.status === 'Verified') },
      { name: 'Exceptions', color: RA_COLORS.orange, type: 'bar', values: by((r) => r.status === 'Variance' || r.status === 'Not Found') },
      { name: 'Not Checked', color: '#b8b8c2', type: 'bar', values: by((r) => r.status === 'Not Checked') }
    ];
  });
  protected readonly progressPct = computed(() => {
    const total = this.scoped().length || 1;
    return ((total - this.count('Not Checked')) / total) * 100;
  });
  protected readonly pct = pct;

  constructor() {
    // Load the form from the selected asset
    effect(() => {
      const r = this.selected();
      untracked(() => this.loadForm(r));
    });
    if (LIVE) {
      void this.api.read(() => this.loadCampaigns());
      effect(() => {
        const code = this.code();
        if (code) untracked(() => void this.api.read(() => this.loadAssets(code)));
      });
    }
  }

  /* ----- live data ----- */
  /** Code of the picked campaign */
  private readonly code = computed(() => this.campaign().split(' – ')[0]!);

  private async loadCampaigns(): Promise<void> {
    const open = await this.api.get<OpenCampaign[]>('asset-audit/verification/campaigns');
    this.openCampaigns.set(open);
    if (!open.some((c) => c.code === this.code())) this.campaign.set(open[0] ? `${open[0].code} – ${open[0].name}` : '');
    this.checkedOut.set(!!open.find((c) => c.code === this.code())?.checkedOutBy);
  }

  /** Assets found that aren't in the register are left out: they belong to Reconciliation */
  private async loadAssets(code: string): Promise<void> {
    const rows = await this.api.all<AssetRow>(`asset-audit/verification/${seg(code)}/assets`);
    if (code !== this.code()) return;
    this.checkedOut.set(!!this.openCampaigns().find((c) => c.code === code)?.checkedOutBy);
    this.assets.set(rows.filter((r) => r.inRegister).map(assetOf));
    this.clearChecked();
    if (!this.selected()) this.selectedId.set(this.assets()[0]?.id ?? null);
  }

  private loadForm(r: VerifyAsset | null): void {
    this.action = r && r.status !== 'Not Checked' ? (r.status as Action) : 'Verified';
    this.remarks = r?.remarks ?? '';
    this.evidence.set(r ? [...r.evidence] : []);
    if (r) this.lookup = r.id;
  }

  protected iconOf(r: VerifyAsset): LucideIconData {
    return this.kindIcons[r.kind];
  }

  protected evidenceIcon(e: Evidence): LucideIconData {
    if (e.kind === 'tag') return Barcode;
    if (e.kind === 'asset') return this.selected() ? this.iconOf(this.selected()!) : Image;
    return Image;
  }

  protected select(r: VerifyAsset): void {
    this.selectedId.set(r.id);
  }

  /** Selects an asset and moves the table to the page that shows it */
  private focus(id: string): void {
    let idx = this.filtered().findIndex((r) => r.id === id);
    if (idx < 0) {
      this.tab.set('verification'); this.search.set(''); this.location.set('All'); this.status.set('All');
      idx = this.scoped().findIndex((r) => r.id === id);
    }
    this.selectedId.set(id);
    this.page.set(Math.floor(idx / this.size()) + 1);
  }

  protected findAsset(): void {
    const q = this.lookup.trim().toLowerCase();
    if (!q) return;
    if (LIVE) {
      const known = this.scoped().find((r) => r.id.toLowerCase() === q || r.serial.toLowerCase() === q);
      if (known) return this.focus(known.id);
      // Tags and other scanned codes are known to the service only
      void this.api.read(async () => {
        const found = await this.api.get<AssetRow>(`asset-audit/verification/${seg(this.code())}/lookup`, { q: this.lookup.trim() });
        if (this.scoped().some((r) => r.id === found.id)) this.focus(found.id);
        else this.toast.show(`${found.id} – ${found.name} is not in the list of the chosen site`);
      });
      return;
    }
    const hit = this.scoped().find((r) => r.id.toLowerCase() === q || r.serial.toLowerCase() === q)
      ?? this.scoped().find((r) => r.id.toLowerCase().endsWith(q.replace(/^a-?0*/, '')));
    if (!hit) {
      this.toast.show(`No asset found for "${this.lookup.trim()}"`);
      return;
    }
    this.focus(hit.id);
  }

  /** Simulates a tag scan: picks the next asset that has not been checked yet */
  protected scanTag(): void {
    if (LIVE) {
      // A barcode / QR scanner types the code and presses Enter
      this.lookup = '';
      document.getElementById('pv-lookup')?.focus();
      this.toast.show('Ready: scan the asset tag now');
      return;
    }
    const next = this.scoped().find((r) => r.status === 'Not Checked');
    if (!next) {
      this.toast.show('All in-scope assets have been checked');
      return;
    }
    this.focus(next.id);
    this.toast.show(`Tag scanned: ${next.id} – ${next.name}`);
  }

  protected toggleCheck(id: string): void {
    const s = new Set(this.checked());
    if (s.has(id)) s.delete(id); else s.add(id);
    this.checked.set(s);
  }

  protected toggleAll(): void {
    const s = new Set(this.checked());
    const all = this.allChecked();
    this.paged().forEach((r) => (all ? s.delete(r.id) : s.add(r.id)));
    this.checked.set(s);
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected bulkVerify(): void {
    const ids = this.checked();
    if (LIVE) {
      const code = this.code();
      void this.api.run(async () => {
        const result = await this.api.post<{ done: number; failed: { asset: string; message: string }[] }>(`asset-audit/verification/${seg(code)}/assets/bulk-verify`, { ids: [...ids] });
        await this.loadAssets(code);
        const failed = result.failed.length ? `, ${result.failed.length} refused: ${result.failed[0]!.message}` : '';
        return `${result.done} asset${result.done === 1 ? '' : 's'} marked Verified${failed}`;
      });
      return;
    }
    const now = aaNow();
    this.assets.update((rows) => rows.map((r) => (ids.has(r.id) ? { ...r, status: 'Verified', verifiedOn: now, verifiedBy: AA_USER } : r)));
    this.toast.show(`${ids.size} asset${ids.size === 1 ? '' : 's'} marked Verified`);
    this.clearChecked();
  }

  /* ----- evidence ----- */
  protected removeEvidence(i: number): void {
    this.evidence.update((list) => list.filter((_, k) => k !== i));
  }

  protected addPhotos(input: HTMLInputElement): void {
    const files = Array.from(input.files ?? []);
    if (LIVE) {
      const id = this.selectedId();
      input.value = '';
      void this.api.run(async () => {
        const saved = await Promise.all(files.map(async (f) => ({ name: f.name, kind: 'photo' as const, url: await this.api.upload(f) })));
        if (this.selectedId() === id) this.evidence.update((list) => [...list, ...saved]);
      });
      return;
    }
    if (files.length) this.evidence.update((list) => [...list, ...files.map((f) => ({ name: f.name, kind: 'photo' as const }))]);
    input.value = '';
  }

  /* ----- save ----- */
  protected save(next = false): void {
    const r = this.selected();
    if (!r) return;
    if (this.action !== 'Verified' && !this.remarks.trim() && this.action !== 'Not Applicable') {
      this.toast.show(`Add remarks explaining the ${this.action.toLowerCase()}`);
      return;
    }
    if (LIVE) {
      const code = this.code();
      const body = { status: this.action, remarks: this.remarks.trim(), evidence: this.evidence() };
      void this.api.run(async () => {
        const list = this.filtered();
        const at = list.findIndex((x) => x.id === r.id);
        const saved = assetOf(await this.api.put<AssetRow>(`asset-audit/verification/${seg(code)}/assets/${seg(r.id)}/result`, body));
        this.assets.update((rows) => rows.map((x) => (x.id === r.id ? saved : x)));
        const target = list[at + 1] ?? list[0];
        if (next && target && target.id !== r.id) this.focus(target.id);
        return `${r.id} saved as ${saved.status}`;
      });
      return;
    }
    const now = aaNow();
    const status: VerifyStatus = this.action;
    this.assets.update((rows) => rows.map((x) => (x.id === r.id ? {
      ...x, status, verifiedOn: now, verifiedBy: AA_USER, remarks: this.remarks.trim(), evidence: [...this.evidence()]
    } : x)));
    this.toast.show(`${r.id} saved as ${status}`);
    if (next) {
      const list = this.filtered();
      const idx = list.findIndex((x) => x.id === r.id);
      const target = list[idx + 1] ?? list[0];
      if (target && target.id !== r.id) this.focus(target.id);
    }
  }

  protected cancel(): void {
    this.loadForm(this.selected());
    this.toast.show('Changes discarded');
  }

  /* ----- header actions ----- */
  protected toggleCheckout(): void {
    if (LIVE) {
      const code = this.code();
      if (!code) return this.toast.show('There is no started campaign to check out');
      const out = !this.checkedOut();
      void this.api.run(async () => {
        await this.api.post(`asset-audit/verification/${seg(code)}/${out ? 'check-out' : 'check-in'}`);
        await this.loadCampaigns();
        return out ? `${code} checked out for offline verification` : `${code} checked in`;
      });
      return;
    }
    this.checkedOut.update((v) => !v);
    this.toast.show(this.checkedOut()
      ? `${this.campaign().split(' – ')[0]} checked out for offline verification`
      : `${this.campaign().split(' – ')[0]} checked in – offline results synced`);
  }

  protected mobileApp(): void {
    if (LIVE) return this.toast.show('Sending a link to the mobile app is not available yet');
    this.toast.show('Link to the Asset360 mobile app sent to your registered device');
  }

  protected settings(): void {
    if (LIVE) {
      void this.api.read(async () => {
        const { photoEvidence } = await this.api.get<{ photoEvidence: boolean }>('asset-audit/settings');
        this.toast.show(`Verification settings: photo evidence ${photoEvidence ? 'required' : 'not required'} for variances (change it in Audit Campaigns)`);
      });
      return;
    }
    this.toast.show('Verification settings: photo evidence required for variances');
  }

  protected exportCsv(): void {
    const picked = this.checked();
    const rows = picked.size ? this.scoped().filter((r) => picked.has(r.id)) : this.filtered();
    if (LIVE) {
      const code = this.code();
      if (!code) return this.toast.show('There is no started campaign to export');
      void this.api.run(async () => {
        await this.api.exportRows(`asset-audit/verification/${seg(code)}/export`, 'physical-verification.csv', rows.map((r) => r.id));
        return `Exported ${num(rows.length)} asset${rows.length === 1 ? '' : 's'}`;
      });
      return;
    }
    downloadCsv('physical-verification', ['Asset ID', 'Asset Name', 'Category', 'Location', 'Serial No.', 'Assigned To', 'Audit Status', 'Verified On', 'Verified By', 'Remarks'],
      rows.map((r) => [r.id, r.name, r.category, r.location, r.serial, r.assignedTo, r.status, r.verifiedOn ? aaDateTime(r.verifiedOn) : '', r.verifiedBy, r.remarks]));
    this.toast.show(`Exported ${num(rows.length)} asset${rows.length === 1 ? '' : 's'}`);
  }
}
