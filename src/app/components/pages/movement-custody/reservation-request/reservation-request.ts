import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { Observable, switchMap } from 'rxjs';
import { mcError } from '../mc-api';
import { initials, policyRows } from '../reservation.data';
import {
  AvailabilityCheckResponse, AvailabilityConflict, CalendarFilters, Reservation, ReservationApi, ReservationAssetOption, ReservationFilters,
  ReservationOptions, ReservationRequestBody, ReservationUtilization, localDay
} from '../reservation.api';

interface Clash { assetId: string; kind: 'conflict' | 'maint' | 'warning'; text: string; }
interface AltRec { forId: string; asset: ReservationAssetOption; }
interface PickedAsset { id: string; code: string; name: string; category: string; status: string; }

/** 'YYYY-MM-DDTHH:mm' (datetime-local) of a date. */
const toLocalInput = (d: Date) => `${localDay(d)}T${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
const tomorrowAt = (h: number) => { const d = new Date(); d.setDate(d.getDate() + 1); d.setHours(h, 0, 0, 0); return toLocalInput(d); };

@Component({
  selector: 'app-reservation-request',
  standalone: true,
  imports: [FormsModule, RouterLink, RouterLinkActive],
  templateUrl: './reservation-request.html',
  styleUrls: ['./reservation-request.css', '../reservation-calendar/res-ext.css']
})
export class ReservationRequest {
  private readonly api = inject(ReservationApi);
  private readonly route = inject(ActivatedRoute);

  constructor(private router: Router) {
    this.api.options().subscribe({ next: (o) => { this.options.set(o); if (!this.requestType()) this.requestType.set(o.requestTypes[0] ?? ''); }, error: (e) => this.flash(mcError(e, 'Could not load the reservation options.')) });
    this.api.boardFilters().subscribe({ next: (f) => this.boardFilters.set(f), error: () => this.boardFilters.set(null) });
    this.api.calendarFilters().subscribe({ next: (f) => this.calFilters.set(f), error: () => this.calFilters.set(null) });
    const q = this.route.snapshot.queryParamMap;
    const id = q.get('id'), asset = q.get('asset'), replace = q.get('replace');
    if (id) this.loadReservation(id, replace, asset);
    else { if (asset) this.selectedIds.set([asset]); this.refreshAssets(); }
  }

  readonly options = signal<ReservationOptions | null>(null);
  readonly boardFilters = signal<ReservationFilters | null>(null);
  readonly calFilters = signal<CalendarFilters | null>(null);
  readonly assetOptions = signal<ReservationAssetOption[]>([]);
  /** Asset details by _id, from the asset options or the loaded reservation. */
  private readonly known = signal<Record<string, PickedAsset>>({});
  readonly check = signal<AvailabilityCheckResponse | null>(null);
  readonly checkError = signal('');
  readonly checking = signal(false);
  readonly altOptions = signal<ReservationAssetOption[]>([]);
  readonly util = signal<ReservationUtilization | null>(null);
  readonly saving = signal(false);

  readonly people = computed(() => this.boardFilters()?.requestors ?? []);
  readonly departments = computed(() => this.boardFilters()?.departments ?? []);
  readonly requestTypes = computed(() => this.options()?.requestTypes ?? []);
  readonly patterns = computed(() => this.options()?.recurrencePatterns ?? []);
  readonly categories = computed(() => this.calFilters()?.categories ?? []);
  readonly locations = computed(() => this.calFilters()?.locations ?? []);
  readonly policy = computed(() => policyRows(this.options()?.policy ?? null));
  readonly approvers = computed(() => this.options()?.defaultApprovers ?? []);
  readonly steps = [{ n: 1, t: 'Request Details', s: 'Enter reservation information' }, { n: 2, t: 'Select Assets', s: 'Choose assets to reserve' }, { n: 3, t: 'Review & Submit', s: 'Verify details and submit' }];

  step = signal(1);
  editId = signal('');
  editNumber = signal('');
  status = signal('Draft');
  requestType = signal('');
  purpose = signal('');
  requestor = signal('');
  dept = signal('');
  costCenter = signal('');
  project = signal('');
  remarks = signal('');
  category = signal('');
  from = signal(tomorrowAt(9));
  to = signal(tomorrowAt(17));
  recurring = signal(false);
  pattern = signal('Weekly');
  occurrences = signal(2);
  location = signal('');
  reserveFor = signal('');
  autoOut = signal(false);
  autoIn = signal(false);
  selectedIds = signal<string[]>([]);
  showPolicy = signal(false);
  toast = signal('');

  readonly assets = computed<PickedAsset[]>(() => this.selectedIds().map((id) => {
    const k = this.known()[id], r = this.check()?.assets.find((a) => a.assetId === id);
    return { id, code: k?.code ?? r?.assetCode ?? id, name: k?.name ?? r?.assetName ?? '–', category: k?.category ?? r?.category ?? '–', status: r?.status ?? k?.status ?? '–' };
  }));
  readonly addable = computed(() => this.assetOptions().filter((a) => !this.selectedIds().includes(a.assetId)));
  readonly valid = computed(() => new Date(this.to()) > new Date(this.from()));
  readonly durationText = computed(() => {
    const ms = new Date(this.to()).getTime() - new Date(this.from()).getTime();
    if (!(ms > 0)) return 'Invalid period';
    const mins = Math.round(ms / 60000), d = Math.floor(mins / 1440), h = Math.floor((mins % 1440) / 60), m = mins % 60;
    return [d ? `${d} Day${d > 1 ? 's' : ''}` : '', h || m ? `${h}${m ? '.' + Math.round((m / 60) * 10) : ''} Hours` : ''].filter(Boolean).join(' ');
  });
  readonly requiredQty = computed(() => this.assets().length);

  /** Conflicts (blocking) and warnings from the service's availability check. */
  readonly clashes = computed<Clash[]>(() => {
    const out: Clash[] = [];
    for (const a of this.check()?.assets ?? []) {
      const code = a.assetCode ?? a.assetId;
      for (const c of a.conflicts) out.push({ assetId: a.assetId, kind: c.type === 'Maintenance' ? 'maint' : 'conflict', text: this.clashText(code, c) });
      for (const w of a.warnings) out.push({ assetId: a.assetId, kind: 'warning', text: this.clashText(code, w) });
    }
    return out;
  });
  readonly conflicts = computed(() => this.clashes().filter((c) => c.kind === 'conflict'));
  readonly maintWarnings = computed(() => this.clashes().filter((c) => c.kind === 'maint'));
  readonly warnings = computed(() => this.clashes().filter((c) => c.kind === 'warning'));
  readonly hasBlocking = computed(() => this.conflicts().length > 0 || this.maintWarnings().length > 0);
  isBlocked(id: string): boolean { return this.clashes().some((c) => c.assetId === id && c.kind !== 'warning'); }

  /** Free assets of the same category for the period, for each blocked asset (up to two each). */
  readonly alternatives = computed<AltRec[]>(() => {
    const out: AltRec[] = [];
    const taken = new Set(this.selectedIds());
    for (const id of [...new Set(this.clashes().filter((c) => c.kind !== 'warning').map((c) => c.assetId))]) {
      const cat = this.assets().find((a) => a.id === id)?.category;
      for (const o of this.altOptions().filter((x) => x.available && x.category === cat && !taken.has(x.assetId)).slice(0, 2)) { out.push({ forId: id, asset: o }); taken.add(o.assetId); }
    }
    return out;
  });
  readonly altBlocked = computed(() => [...new Set(this.clashes().filter((c) => c.kind !== 'warning').map((c) => c.assetId))].filter((id) => !this.alternatives().some((a) => a.forId === id)));
  useAlternative(a: AltRec): void {
    this.remember([a.asset]);
    this.selectedIds.update((l) => l.map((x) => (x === a.forId ? a.asset.assetId : x)));
    this.flash(`${a.asset.assetCode} selected as alternative for ${this.code(a.forId)}.`);
    this.recheck();
  }

  initials = initials;
  code(id: string): string { return this.known()[id]?.code ?? id; }
  fmt(v: string): string { const d = new Date(v); return isNaN(d.getTime()) ? '–' : d.toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true }).toUpperCase(); }
  private clashText(code: string, c: AvailabilityConflict): string {
    const when = c.from && c.to ? ` (${this.fmt(c.from)} – ${this.fmt(c.to)})` : '';
    return `${code}: ${c.message}${c.reference ? ' – ' + c.reference : ''}${c.holder ? ' · ' + c.holder : ''}${when}`;
  }

  // ---- loading ----
  private remember(list: { assetId: string; assetCode?: string | null; assetName?: string | null; category?: string | null; status?: string }[]): void {
    this.known.update((m) => { const n = { ...m }; for (const a of list) n[a.assetId] = { id: a.assetId, code: a.assetCode ?? a.assetId, name: a.assetName ?? '–', category: a.category ?? '–', status: a.status ?? '–' }; return n; });
  }
  private isoFrom(): string | undefined { return this.valid() ? new Date(this.from()).toISOString() : undefined; }
  private isoTo(): string | undefined { return this.valid() ? new Date(this.to()).toISOString() : undefined; }
  /** The Add Assets list for the chosen period and category. */
  refreshAssets(): void {
    this.api.assetOptions({ category: this.category(), from: this.isoFrom(), to: this.isoTo(), excludeReservationId: this.editId() || undefined, limit: 100 }).subscribe({
      next: (l) => { this.assetOptions.set(l); this.remember(l); this.recheck(); },
      error: (e) => { this.assetOptions.set([]); this.flash(mcError(e, 'Could not load the assets.')); this.recheck(); }
    });
  }
  private checkTimer: ReturnType<typeof setTimeout> | undefined;
  /** Re-runs the availability check (debounced) and the utilization panel. */
  recheck(): void {
    clearTimeout(this.checkTimer);
    this.checkTimer = setTimeout(() => this.runCheck(), 350);
  }
  private runCheck(): void {
    const ids = this.selectedIds();
    this.util.set(null);
    this.api.utilization({ assetIds: ids.join(','), month: this.valid() ? this.from().slice(0, 7) : undefined }).subscribe({ next: (u) => this.util.set(u), error: () => this.util.set(null) });
    if (!ids.length || !this.valid()) { this.check.set(null); this.checkError.set(''); this.altOptions.set([]); return; }
    this.checking.set(true); this.checkError.set('');
    this.api.checkAvailability({ assetIds: ids, from: this.isoFrom()!, to: this.isoTo()!, recurrence: this.recurrence(), excludeReservationId: this.editId() || null }).subscribe({
      next: (r) => {
        this.checking.set(false); this.check.set(r);
        const blocked = r.assets.filter((a) => !a.available);
        if (!blocked.length) { this.altOptions.set([]); return; }
        const cats = [...new Set(blocked.map((a) => a.category).filter((c): c is string => !!c))];
        this.altOptions.set([]);
        for (const c of cats) {
          this.api.assetOptions({ category: c, from: this.isoFrom(), to: this.isoTo(), excludeReservationId: this.editId() || undefined, limit: 20 })
            .subscribe({ next: (l) => this.altOptions.update((x) => [...x, ...l]), error: () => undefined });
        }
      },
      error: (e) => { this.checking.set(false); this.check.set(null); this.checkError.set(mcError(e, 'The availability check failed.')); }
    });
  }
  private loadReservation(id: string, replace: string | null, asset: string | null): void {
    this.api.get(id).subscribe({
      next: (r) => { this.fill(r); if (replace && asset) this.selectedIds.update((l) => l.map((x) => (x === replace ? asset : x))); this.refreshAssets(); },
      error: (e) => this.flash(mcError(e, 'Could not load the reservation.'))
    });
  }
  private fill(r: Reservation): void {
    this.editId.set(r.id); this.editNumber.set(r.reservationNumber ?? ''); this.status.set(r.status);
    this.requestType.set(r.requestType); this.purpose.set(r.purpose ?? ''); this.requestor.set(r.requestor?.custodianName ?? '');
    this.dept.set(r.department ?? ''); this.costCenter.set(r.costCenter ?? ''); this.project.set(r.projectReference ?? ''); this.remarks.set(r.remarks ?? '');
    if (r.from) this.from.set(toLocalInput(new Date(r.from)));
    if (r.to) this.to.set(toLocalInput(new Date(r.to)));
    this.recurring.set(!!r.recurrence);
    if (r.recurrence) { this.pattern.set(r.recurrence.pattern); this.occurrences.set(r.recurrence.occurrences ?? r.periods.length); }
    this.location.set(r.location?.name ?? ''); this.reserveFor.set(r.reserveFor?.custodianName ?? '');
    this.autoOut.set(r.autoCheckOut); this.autoIn.set(r.autoCheckIn);
    this.remember(r.items.map((i) => ({ assetId: i.assetId, assetCode: i.assetCode, assetName: i.assetName, category: i.category })));
    this.selectedIds.set(r.items.map((i) => i.assetId));
  }

  // ---- form changes ----
  setPeriod(k: 'from' | 'to', v: string): void { this[k].set(v); this.refreshAssets(); }
  setCategory(v: string): void { this.category.set(v); this.refreshAssets(); }
  setRecurring(v: boolean): void { this.recurring.set(v); this.recheck(); }
  setRequestor(n: string): void { if (!this.reserveFor() || this.reserveFor() === this.requestor()) this.reserveFor.set(n); this.requestor.set(n); }
  addAsset(id: string): void { if (id) { this.selectedIds.update((l) => [...l, id]); this.recheck(); } }
  removeAsset(id: string): void { this.selectedIds.update((l) => l.filter((x) => x !== id)); this.recheck(); }
  private recurrence() { return this.recurring() ? { pattern: this.pattern(), interval: 1, occurrences: Math.max(2, +this.occurrences() || 2) } : null; }

  // ---- save ----
  private body(submit: boolean, changeReason?: string): ReservationRequestBody {
    const person = (n: string) => (n.trim() ? { custodianType: 'Employee', custodianName: n.trim() } : null);
    return {
      requestType: this.requestType() || null, purpose: this.purpose().trim() || null, requestor: person(this.requestor()), department: this.dept().trim() || null,
      costCenter: this.costCenter().trim() || null, projectReference: this.project().trim() || null, remarks: this.remarks().trim() || null,
      from: this.isoFrom() ?? null, to: this.isoTo() ?? null, recurrence: this.recurrence(), location: this.location() ? { name: this.location() } : null,
      reserveFor: person(this.reserveFor()), autoCheckOut: this.autoOut(), autoCheckIn: this.autoIn(), assetIds: this.selectedIds(), submit, changeReason: changeReason ?? null
    };
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 4000); }
  private save(call: Observable<Reservation>, done: (r: Reservation) => string): void {
    this.saving.set(true);
    call.subscribe({
      next: (r) => { this.saving.set(false); this.editId.set(r.id); this.editNumber.set(r.reservationNumber ?? ''); this.status.set(r.status); this.flash(done(r)); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The reservation could not be saved.')); }
    });
  }
  /** A change to an approved or booked reservation needs a reason (kept in its change history). */
  private changeReason(): string | null | undefined {
    if (!['Approved', 'Booked'].includes(this.status())) return undefined;
    const r = window.prompt(`Reason for changing ${this.editNumber() || 'the booking'}:`)?.trim();
    if (!r) { if (r === '') this.flash('A change reason is required.'); return null; }
    return r;
  }
  readonly isDraft = computed(() => !this.editId() || this.status() === 'Draft');
  cancel(): void { this.router.navigateByUrl('/movement-custody/reservation-management/approval-booking'); }
  saveDraft(): void {
    if (this.isDraft()) {
      const id = this.editId();
      this.save(id ? this.api.update(id, this.body(false)) : this.api.create(this.body(false)), (r) => `Saved as draft${r.reservationNumber ? ' (' + r.reservationNumber + ')' : ''}.`);
      return;
    }
    const reason = this.changeReason();
    if (reason === null) return;
    this.save(this.api.update(this.editId(), this.body(false, reason)), (r) => `${r.reservationNumber ?? 'Reservation'} updated – status ${r.status}.`);
  }
  submit(): void {
    if (!this.valid()) { this.flash('Reservation To must be after Reservation From.'); return; }
    if (!this.assets().length) { this.flash('Add at least one asset.'); return; }
    if (this.hasBlocking()) { this.flash('Some assets are not available for this period. Change the dates or choose an alternative asset.'); return; }
    if (!this.isDraft()) { this.saveDraft(); return; }
    const id = this.editId();
    this.save(id ? this.api.update(id, this.body(false)).pipe(switchMap(() => this.api.submit(id))) : this.api.create(this.body(true)), (r) => `${r.reservationNumber ?? 'Reservation'} submitted – status ${r.status}.`);
  }
}
