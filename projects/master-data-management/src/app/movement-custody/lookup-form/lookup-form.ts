import { Component, Input, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, X } from 'lucide-angular';
import { MasterForm } from '../../maintenance/form-base';
import { CustodyTypeService, LOOKUP_KINDS, LookupKind, LookupRecord, LookupStore, MovementTypeService, ReasonCodeService, blankLookup } from '../lookup.service';

type Tab = 'basic' | 'settings';

/** Right-hand "Add / Edit Movement Type | Custody Type | Reason Code" panel. */
@Component({
  selector: 'app-lookup-form',
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './lookup-form.html',
  styleUrls: ['../../shared/styles/mdm-drawer.css', '../../shared/styles/mdm-drawer-extras.css', '../../people/people-form.css', '../../maintenance/maintenance-form.css', '../../shared/styles/mdm-purple-theme.css']
})
export class LookupForm extends MasterForm<LookupRecord, Tab> {
  @Input({ required: true }) kind!: LookupKind;
  // Reason code uses from GET /reason-codes/uses (empty for the other lists)
  @Input() uses: string[] = [];

  private readonly stores: Record<LookupKind, LookupStore> = {
    'movement-types': inject(MovementTypeService),
    'custody-types': inject(CustodyTypeService),
    'reason-codes': inject(ReasonCodeService)
  };
  readonly icons = { X };
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'basic', label: 'Basic Information' },
    { id: 'settings', label: 'Settings' }
  ];

  protected store: LookupStore = this.stores['movement-types'];

  override ngOnChanges(): void {
    this.store = this.stores[this.kind];
    super.ngOnChanges();
  }

  get title(): string {
    return LOOKUP_KINDS[this.kind].title;
  }

  get isReason(): boolean {
    return this.kind === 'reason-codes';
  }

  get isMovement(): boolean {
    return this.kind === 'movement-types';
  }

  hasUse(use: string): boolean {
    return this.form.appliesTo.includes(use);
  }

  toggleUse(use: string): void {
    this.form.appliesTo = this.hasUse(use) ? this.form.appliesTo.filter((u) => u !== use) : [...this.form.appliesTo, use];
  }

  protected blank(): LookupRecord {
    return blankLookup();
  }

  // The server does not require unique names
  protected override nameTaken(): boolean {
    return false;
  }

  protected validate(f: LookupRecord) {
    const errors: Record<string, string> = {};
    if (!f.status) errors['status'] = 'Select a status.';
    if (!Number.isInteger(f.sortOrder) || f.sortOrder < 0) errors['sortOrder'] = 'Enter a whole number, 0 or more.';
    return { errors, tab: (errors['status'] ? 'basic' : 'settings') as Tab };
  }

  protected override tidy(f: LookupRecord): LookupRecord {
    return { ...f, description: f.description.trim(), appliesTo: this.isReason ? f.appliesTo : [] };
  }
}
