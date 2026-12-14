import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, of, switchMap } from 'rxjs';
import { DateScopeService } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';
import { mcError } from '../mc-api';
import { AssetMovement, AssetMovementApi, fmtDateTime, initialsOf, placeText, rangeParams } from '../movement-request/asset-movement.api';

/**
 * Gate Pass. The Movement & Custody service has no gate-pass records yet (no pass numbers, validity, guard scans,
 * RFID portal reads or exit / entry confirmations). This page lists what exists: the movements that pass a gate
 * (approved, dispatched or received), their dispatch details and the documents attached to them (gate pass and
 * delivery note uploads). Everything pass-specific shows as not available.
 */
type Tab = 'all' | 'Approved' | 'In Transit' | 'Received';
const SHOWN = ['Approved', 'In Transit', 'Received'];

@Component({
  selector: 'app-gate-pass',
  standalone: true,
  imports: [FormsModule, MovementNav],
  templateUrl: './gate-pass.html',
  styleUrls: ['../mc-shared.css', './gate-pass.css']
})
export class GatePass {
  private readonly api = inject(AssetMovementApi);
  /** Date range chosen in the header: requests raised in it (sent to the service as from / to). */
  private readonly dateScope = inject(DateScopeService);

  readonly rows = signal<AssetMovement[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly types = signal<string[]>([]);
  readonly statuses: Tab[] = ['Approved', 'In Transit', 'Received'];

  d = signal({ type: '', req: '' });
  applied = signal({ type: '', req: '' });
  tab = signal<Tab>('all'); search = signal(''); pageSize = signal(10); page = signal(1);
  openId = signal<string | null>(null);

  private readonly reload$ = new Subject<void>();

  constructor() {
    this.reload$.pipe(
      switchMap(() => {
        this.loading.set(true); this.error.set('');
        return this.api.list({ ...rangeParams(this.dateScope.range()), movementType: this.applied().type || undefined, search: this.search().trim() || undefined })
          .pipe(catchError((e) => { this.error.set(mcError(e, 'Could not load movements.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((res) => { this.loading.set(false); this.rows.set((res ?? []).filter((r) => SHOWN.includes(r.status ?? ''))); });
    effect(() => { this.dateScope.value(); untracked(() => { this.page.set(1); this.load(); }); });
    this.api.options().pipe(takeUntilDestroyed()).subscribe({ next: (o) => this.types.set(o.movementTypes), error: () => this.types.set([]) });
  }

  private readonly today = (() => { const d = new Date(); d.setHours(0, 0, 0, 0); return d.getTime(); })();
  /** Only what the movement records support: dispatch = exit, receipt = arrival. */
  readonly kpis = computed(() => {
    const l = this.rows(), n = (v: number) => String(v).padStart(2, '0');
    return [
      { label: 'Active Passes', value: '–', tone: 'purple', src: 'BE' },
      { label: 'Pending Approval', value: '–', tone: 'amber', src: 'BE' },
      { label: 'Dispatched Today', value: n(l.filter((r) => r.dispatchedAt && new Date(r.dispatchedAt).getTime() >= this.today).length), tone: 'blue', src: 'LM' },
      { label: 'Returnable Overdue', value: '–', tone: 'red', src: 'BE' },
      { label: 'RFID Mismatches', value: '–', tone: 'lilac', src: 'FD' }
    ];
  });
  readonly tabs = computed(() => [{ k: 'all' as Tab, n: this.rows().length }, ...this.statuses.map((s) => ({ k: s, n: this.rows().filter((r) => r.status === s).length }))]);
  readonly reqs = computed(() => this.rows().map((r) => r.movementNumber));
  readonly filtered = computed(() => {
    const f = this.applied(), tb = this.tab();
    return this.rows().filter((r) => (tb === 'all' || r.status === tb) && (!f.req || r.movementNumber === f.req));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => { const id = this.openId(); return id ? this.rows().find((r) => r.id === id) ?? null : null; });
  /** The movement's history from its own timestamps. */
  readonly history = computed(() => {
    const r = this.sel();
    if (!r) return [];
    return [
      r.requestedAt && { t: 'Movement requested', n: r.requestedByName || r.requestedBy || '–', at: fmtDateTime(r.requestedAt) },
      r.approvedAt && { t: 'Movement approved', n: r.approvedBy || '–', at: fmtDateTime(r.approvedAt) },
      r.dispatchedAt && { t: 'Dispatched (left source)', n: r.dispatchedBy || '–', at: fmtDateTime(r.dispatchedAt) },
      r.receivedAt && { t: 'Received at destination', n: r.receivedBy || '–', at: fmtDateTime(r.receivedAt) }
    ].filter((x): x is { t: string; n: string; at: string } => !!x);
  });

  load(): void { this.reload$.next(); }
  statusClass(s?: string | null): string { return ({ Approved: 'ap', 'In Transit': 'ip', Received: 'cp' } as Record<string, string>)[s ?? ''] ?? 'un'; }
  initials(n?: string | null): string { return initialsOf(n); }
  where(l: AssetMovement['fromLocation'] | undefined): string { return placeText(l); }
  dt(iso?: string | null): string { return fmtDateTime(iso); }
  upd(k: 'type' | 'req', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); this.load(); }
  reset(): void { const e = { type: '', req: '' }; this.d.set(e); this.applied.set(e); this.search.set(''); this.tab.set('all'); this.page.set(1); this.load(); }
  setSearch(v: string): void { this.search.set(v); this.page.set(1); this.load(); }
  setTab(k: Tab): void { this.tab.set(k); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  open(id: string): void { this.openId.set(id); }
  close(): void { this.openId.set(null); }
}
