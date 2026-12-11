import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { RES_ASSETS, RES_DEPARTMENTS, RES_PEOPLE, RES_POLICY, RES_SCHEDULE, RES_UTILIZATION, ResAsset, entryRange, initials } from '../reservation.data';
import { RES_ALT_ASSETS, RES_WAITLIST, ResWaitEntry, anyResAsset, recommendAlternatives, waitPosition } from '../reservation.data';
import { SiteScopeService, shellDateText } from 'shared-ui';

interface Clash { assetId: string; kind: 'conflict' | 'maint'; text: string; rv?: string; date?: string; }
interface AltRec { forId: string; asset: ResAsset; score: number; why: string; }

const TODAY = shellDateText('2026-11-19T00:00', '2026-11-19');
const MAX_DAYS = 3;
const ADVANCE_DAYS = 30;

@Component({
  selector: 'app-reservation-request',
  standalone: true,
  imports: [FormsModule, RouterLink, RouterLinkActive],
  templateUrl: './reservation-request.html',
  styleUrls: ['./reservation-request.css', '../reservation-calendar/res-ext.css']
})
export class ReservationRequest {
  constructor(private router: Router) {}

  readonly people = RES_PEOPLE;
  readonly departments = RES_DEPARTMENTS;
  /** Site chosen in the header: only assets of that site can be picked. */
  private readonly siteScope = inject(SiteScopeService);
  readonly allAssets$ = computed(() => RES_ASSETS.filter((a) => this.siteScope.matches(a.location)));
  readonly categories = [...new Set(RES_ASSETS.map((a) => a.category))];
  readonly policy = RES_POLICY;
  readonly util = RES_UTILIZATION;
  readonly purposes = ['Project Work', 'Training Session', 'Tech Park Office', 'Event Coverage', 'Plant Maintenance', 'Townhall Meeting'];
  readonly locations = ['Tech Park Office › Floor 1', 'Tech Park Office › Floor 1', 'Tech Park Office › Floor 1', 'Riverside Plant › Store'];
  readonly priorities = ['Low', 'Normal', 'High', 'Urgent'];
  readonly altPrefs = ['Any available asset in same category', 'Same model only', 'No alternative – specific asset only'];
  readonly steps = [{ n: 1, t: 'Request Details', s: 'Enter reservation information' }, { n: 2, t: 'Select Assets', s: 'Choose assets to reserve' }, { n: 3, t: 'Review & Submit', s: 'Verify details and submit' }];

  step = signal(1);
  requestType = signal('Asset Reservation');
  purpose = signal('Project Work');
  requestor = signal('Rohan Desai');
  dept = signal('IT Department');
  costCenter = signal('CC-IT-002');
  project = signal('PRJ-2026-014');
  remarks = signal('Reserved for client presentation and demo at Tech Park Office.');
  priority = signal('Normal');
  altPref = signal('Any available asset in same category');
  reserveBy = signal<'asset' | 'category'>('asset');
  category = signal('IT Equipment');
  qty = signal(1);
  from = signal(shellDateText('2026-11-19T09:00', '2026-11-19'));
  to = signal(shellDateText('2026-11-20T17:30', '2026-11-19'));
  recurring = signal(false);
  location = signal('Tech Park Office › Floor 1');
  returnLocation = signal('Tech Park Office › Floor 1');
  reserveFor = signal('Rohan Desai');
  autoOut = signal(true);
  autoIn = signal(true);
  selectedIds = signal<string[]>(['AST-0049', 'AST-0050', 'AST-0028']);
  attachments = signal([{ name: 'Project_Brief.pdf', size: '780 KB', type: 'pdf' }, { name: 'Presentation_Agenda.pptx', size: '2.4 MB', type: 'ppt' }]);
  status = signal<'Draft' | 'Pending Approval'>('Draft');
  showPolicy = signal(false);
  toast = signal('');

  readonly assets = computed<ResAsset[]>(() => this.selectedIds().map((id) => anyResAsset(id)));
  readonly addable = computed(() => this.allAssets$().filter((a) => !this.selectedIds().includes(a.id)));
  readonly unavailable = computed(() => (this.reserveBy() === 'asset' ? this.assets() : []).filter((a) => a.status !== 'Available'));
  readonly durationText = computed(() => {
    const ms = new Date(this.to()).getTime() - new Date(this.from()).getTime();
    if (!(ms > 0)) return 'Invalid period';
    const mins = Math.round(ms / 60000), d = Math.floor(mins / 1440), h = Math.floor((mins % 1440) / 60), m = mins % 60;
    return [d ? `${d} Day${d > 1 ? 's' : ''}` : '', h || m ? `${h}${m ? '.' + Math.round((m / 60) * 10) : ''} Hours` : ''].filter(Boolean).join(' ');
  });
  readonly valid = computed(() => new Date(this.to()) > new Date(this.from()));
  readonly requiredQty = computed(() => (this.reserveBy() === 'asset' ? this.assets().length : Math.max(1, +this.qty() || 1)));

  /** Overlaps with existing bookings / active check-outs, and maintenance blocks, for the chosen period. */
  private clashesFor(ids: string[]): Clash[] {
    const from = this.from(), to = this.to();
    if (!this.valid()) return [];
    return RES_SCHEDULE.filter((e) => ids.includes(e.assetId)).filter((e) => { const r = entryRange(e); return r.from < to && r.to > from; }).map((e) => {
      const when = `${this.fmtDay(e.date)}${e.start ? ', ' + e.start + ' – ' + e.end : ' (All Day)'}`;
      if (e.kind === 'maint') return { assetId: e.assetId, kind: 'maint' as const, date: e.date, text: `${e.assetId} has a maintenance block on ${when}${e.note ? ' – ' + e.note : ''}.` };
      const what = e.kind === 'inuse' ? 'is checked-out' : 'is already booked';
      return { assetId: e.assetId, kind: 'conflict' as const, rv: e.rv, date: e.date, text: `${e.assetId} ${what}${e.rv ? ' (' + e.rv + ')' : ''} on ${when}.` };
    });
  }
  readonly categoryAssets = computed(() => this.allAssets$().filter((a) => a.category === this.category()));
  readonly clashes = computed<Clash[]>(() => this.clashesFor(this.reserveBy() === 'asset' ? this.selectedIds() : this.categoryAssets().map((a) => a.id)));
  readonly conflicts = computed(() => this.clashes().filter((c) => c.kind === 'conflict'));
  readonly maintWarnings = computed(() => this.clashes().filter((c) => c.kind === 'maint'));
  /** Category mode: assets of the category free for the whole period. */
  readonly freeInCategory = computed(() => {
    const blocked = new Set(this.clashes().map((c) => c.assetId));
    return this.categoryAssets().filter((a) => a.status === 'Available' && !blocked.has(a.id));
  });
  readonly shortfall = computed(() => this.reserveBy() === 'category' && this.freeInCategory().length < this.requiredQty());
  readonly policyWarnings = computed(() => {
    const out: string[] = [];
    if (!this.valid()) return out;
    const days = (new Date(this.to()).getTime() - new Date(this.from()).getTime()) / 86400000;
    if (days > MAX_DAYS) out.push(`Duration exceeds the max booking duration of ${MAX_DAYS} days.`);
    if ((new Date(this.from()).getTime() - new Date(TODAY).getTime()) / 86400000 > ADVANCE_DAYS) out.push(`Start date is beyond the ${ADVANCE_DAYS}-day advance booking period.`);
    return out;
  });
  readonly hasBlocking = computed(() => this.conflicts().length > 0 || this.maintWarnings().length > 0 || this.shortfall());
  readonly allowAlternative = computed(() => !this.altPref().startsWith('No alternative'));
  isBlocked(id: string): boolean { return this.clashes().some((c) => c.assetId === id); }

  /** Alternative asset recommendation: free assets of the same category (Asset Master), ranked by model and site match. */
  readonly alternatives = computed<AltRec[]>(() => {
    if (!this.valid() || !this.allowAlternative()) return [];
    const isFree = (id: string) => !this.clashesFor([id]).length;
    if (this.reserveBy() === 'category') {
      if (!this.shortfall()) return [];
      return RES_ALT_ASSETS.filter((a) => a.category === this.category() && a.status === 'Available' && isFree(a.id))
        .map((a) => ({ forId: this.category(), asset: a, score: 80, why: 'Same category · free for the full period' }));
    }
    const blocked = [...new Set(this.clashes().map((c) => c.assetId))];
    const taken: string[] = [...this.selectedIds()];
    const out: AltRec[] = [];
    for (const id of blocked) {
      for (const r of recommendAlternatives(id, taken, isFree).slice(0, 2)) { out.push({ forId: id, ...r }); taken.push(r.asset.id); }
    }
    return out;
  });
  readonly altBlocked = computed(() => [...new Set(this.clashes().map((c) => c.assetId))].filter((id) => !this.alternatives().some((a) => a.forId === id)));
  useAlternative(a: AltRec): void {
    if (this.reserveBy() === 'category') { this.reserveBy.set('asset'); this.selectedIds.set([a.asset.id]); }
    else this.selectedIds.update((l) => l.map((x) => (x === a.forId ? a.asset.id : x)));
    this.flash(`${a.asset.id} selected as alternative${this.reserveBy() === 'asset' && a.forId !== a.asset.id ? ' for ' + a.forId : ''}.`);
  }

  /** Waitlist: join the queue for a slot that is already booked; the request is promoted when the slot is freed. */
  readonly waitlist = RES_WAITLIST;
  myWait(c: Clash): ResWaitEntry | undefined {
    return this.waitlist().find((w) => w.status === 'Waiting' && w.assetId === c.assetId && w.requestor === this.requestor() && w.blockingRv === (c.rv ?? 'Active check-out'));
  }
  position(w: ResWaitEntry): number { return waitPosition(w, this.waitlist()); }
  queueLength(c: Clash): number { return this.waitlist().filter((w) => w.status === 'Waiting' && w.assetId === c.assetId && w.date === c.date).length; }
  joinWaitlist(c: Clash): void {
    if (this.myWait(c)) return;
    const n = 33 + this.waitlist().length;
    const [date, start] = this.from().split('T');
    const entry: ResWaitEntry = { id: `WL-2026-${String(n).padStart(4, '0')}`, assetId: c.assetId, date: c.date ?? date, start, end: this.to().split('T')[1], requestor: this.requestor(), dept: this.dept(),
      purpose: this.purpose(), joined: this.fmt(new Date().toISOString().slice(0, 16)), blockingRv: c.rv ?? 'Active check-out', status: 'Waiting' };
    this.waitlist.update((l) => [...l, entry]);
    this.flash(`${this.requestor()} joined the waitlist for ${c.assetId} – position #${this.position(entry)}.`);
  }
  leaveWaitlist(w: ResWaitEntry): void {
    this.waitlist.update((l) => l.map((x) => (x.id === w.id ? { ...x, status: 'Withdrawn' as const } : x)));
    this.flash(`Left the waitlist for ${w.assetId}.`);
  }

  initials = initials;
  fmt(v: string): string { return new Date(v).toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true }).replace(',', '').replace(/(\d{4}) /, '$1, ').toUpperCase().replace('AM', 'AM').replace('PM', 'PM'); }
  fmtDay(k: string): string { const [y, m, d] = k.split('-').map(Number); return new Date(y, m - 1, d).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }); }
  setRequestor(n: string): void { this.requestor.set(n); const p = this.people.find((x) => x.name === n); if (p) this.dept.set(p.dept); this.reserveFor.set(n); }
  addAsset(id: string): void { if (id) this.selectedIds.update((l) => [...l, id]); }
  removeAsset(id: string): void { this.selectedIds.update((l) => l.filter((x) => x !== id)); }
  upload(ev: Event): void {
    const f = (ev.target as HTMLInputElement).files;
    if (!f) return;
    this.attachments.update((l) => [...l, ...Array.from(f).map((x) => ({ name: x.name, size: (x.size / 1024 > 1024 ? (x.size / 1048576).toFixed(1) + ' MB' : Math.round(x.size / 1024) + ' KB'), type: x.name.endsWith('.pdf') ? 'pdf' : 'ppt' }))]);
    (ev.target as HTMLInputElement).value = '';
  }
  removeAttachment(i: number): void { this.attachments.update((l) => l.filter((_, x) => x !== i)); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
  cancel(): void { this.router.navigateByUrl('/movement-custody/reservation-management/approval-booking'); }
  saveDraft(): void { this.status.set('Draft'); this.flash('Saved as draft.'); }
  submit(): void {
    if (!this.valid()) { this.flash('Reservation To must be after Reservation From.'); return; }
    if (this.reserveBy() === 'asset' && !this.assets().length) { this.flash('Add at least one asset.'); return; }
    if (this.unavailable().length) { this.flash(`${this.unavailable()[0].id} is not available for the requested period.`); return; }
    if (this.hasBlocking() && !this.allowAlternative()) {
      this.flash('Overlapping booking / maintenance block found. Change the dates or allow an alternative asset.');
      return;
    }
    this.status.set('Pending Approval');
    this.flash(this.hasBlocking()
      ? 'Reservation submitted for approval – conflicting items flagged for alternative asset allocation.'
      : 'Reservation submitted for approval.');
  }
}
