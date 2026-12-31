import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ArrowDown, ArrowUp, ArrowRightLeft, ChevronLeft, ChevronRight, Ellipsis, LucideAngularModule, Plus, Search } from 'lucide-angular';
import { Observable, finalize } from 'rxjs';
import { MASTER_DATA_BASE_PATH } from 'shared-ui';
import { ListPage } from '../shared/list-page';
import { apiErrorMessage } from '../shared/mdm-api';
import { LookupForm } from './lookup-form/lookup-form';
import {
  CustodyTypeService,
  LOOKUP_KINDS,
  LookupKind,
  LookupKindConfig,
  LookupRecord,
  LookupStatus,
  LookupStore,
  MovementTypeService,
  ReasonCodeService
} from './lookup.service';

type SortKey = 'name' | 'code' | 'sortOrder';

interface LookupFilters {
  search: string;
  status: '' | LookupStatus;
}

/**
 * Master Data Management > Movement & Custody > Movement Type | Custody Type | Reason Code. One page for the three
 * pick lists; the route's `kind` data says which.
 */
@Component({
  selector: 'app-mdm-movement-custody-lookup',
  imports: [FormsModule, RouterLink, LucideAngularModule, LookupForm],
  templateUrl: './lookup-page.html',
  styleUrls: ['../shared/styles/mdm-page.css', '../people/people.css', '../maintenance/maintenance.css', '../shared/styles/mdm-purple-theme.css']
})
export class LookupPage extends ListPage<LookupRecord, LookupFilters, SortKey> implements OnInit {
  readonly kind: LookupKind = (inject(ActivatedRoute).snapshot.data['kind'] as LookupKind | undefined) ?? 'movement-types';
  readonly config: LookupKindConfig = LOOKUP_KINDS[this.kind];
  private readonly reasons = inject(ReasonCodeService);
  readonly service: LookupStore =
    this.kind === 'reason-codes' ? this.reasons : this.kind === 'custody-types' ? inject(CustodyTypeService) : inject(MovementTypeService);
  saving = false;
  // Reason code uses for the form (GET /reason-codes/uses)
  uses: string[] = [];
  readonly basePath = MASTER_DATA_BASE_PATH;
  readonly statuses = ['Active', 'Inactive'];
  readonly icons = { ArrowRightLeft, Search, Plus, Ellipsis, ArrowUp, ArrowDown, ChevronLeft, ChevronRight };

  constructor() {
    super({ search: '', status: '' });
    this.sortKey = 'sortOrder';
  }

  ngOnInit(): void {
    this.service.refresh((message) => this.notify(`Could not load ${this.config.plural}: ${message}`));
    if (this.kind === 'reason-codes') {
      this.reasons.uses().subscribe({
        next: (uses) => (this.uses = uses),
        error: (err) => this.notify(`Could not load reason uses: ${apiErrorMessage(err)}`)
      });
    }
  }

  keyOf(r: LookupRecord): string {
    return r.code;
  }

  nameOf(r: LookupRecord): string {
    return r.name;
  }

  protected all(): LookupRecord[] {
    return this.service.all();
  }

  protected matches(r: LookupRecord, f: LookupFilters): boolean {
    const term = f.search.trim().toLowerCase();
    return (!f.status || r.status === f.status) && (!term || [r.name, r.code, r.description].some((v) => v.toLowerCase().includes(term)));
  }

  protected sortValue(r: LookupRecord, key: SortKey): string | number {
    return r[key];
  }

  protected removeRecords(codes: string[]): Observable<unknown> {
    return this.service.delete(codes);
  }

  /** Reason codes: "All uses" when none are ticked. */
  usesOf(r: LookupRecord): string {
    return r.appliesTo.length ? r.appliesTo.join(', ') : 'All uses';
  }

  duplicate(r: LookupRecord): void {
    this.openAdd({ ...structuredClone(r), code: '', name: `${r.name} (Copy)`, isDefault: false, status: 'Active' });
  }

  onSaved(event: { record: LookupRecord; originalCode: string | null; originalName: string | null }): void {
    if (this.saving) return;
    this.saving = true;
    this.service
      .persist(event.record, event.originalCode)
      .pipe(finalize(() => (this.saving = false)))
      .subscribe({
        next: () => {
          this.carrySelection(event.originalCode, event.record.code);
          this.notify(`${event.record.name} ${event.originalCode ? 'updated' : 'added'}.`);
          this.closeForm();
        },
        error: (err) => this.notify(apiErrorMessage(err))
      });
  }

  toggleStatus(r: LookupRecord): void {
    this.menuFor = null;
    const status: LookupStatus = r.status === 'Active' ? 'Inactive' : 'Active';
    this.service.setStatus(r.code, status).subscribe({
      next: () => this.notify(`${r.name} marked ${status}.`),
      error: (err) => this.notify(apiErrorMessage(err))
    });
  }
}
