import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, X } from 'lucide-angular';
import { MasterForm } from '../../../maintenance/form-base';
import { SOURCE_TYPES, blankUpdateSource } from '../../system-config.data';
import { UpdateSourceRecord } from '../../system-config.model';
import { UpdateSourceService } from '../../system-config.service';

type Tab = 'basic';

/** Right-hand "Add / Edit Update Source" panel. */
@Component({
  selector: 'app-update-source-form',
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './update-source-form.html',
  styleUrls: ['../../../shared/styles/mdm-drawer.css', '../../../shared/styles/mdm-drawer-extras.css', '../../../people/people-form.css', '../../../shared/styles/mdm-purple-theme.css']
})
export class UpdateSourceForm extends MasterForm<UpdateSourceRecord, Tab> {
  protected readonly store = inject(UpdateSourceService);
  readonly icons = { X };
  /** Types from GET /update-sources/options (the built-in list until it answers). */
  types: string[] = SOURCE_TYPES;
  readonly tabs: { id: Tab; label: string }[] = [{ id: 'basic', label: 'Basic Information' }];

  constructor() {
    super();
    this.store.options().subscribe({
      next: (o) => {
        if (o.types?.length) this.types = o.types;
      },
      error: () => undefined
    });
  }

  /** A new record (or a duplicate) gets the next free code from GET /next-code; the user can still change it. */
  override ngOnChanges(): void {
    super.ngOnChanges();
    if (this.isEdit || this.form.code) return;
    const form = this.form;
    this.store.nextCode().subscribe({
      next: (code) => {
        if (this.form === form && !form.code) form.code = code;
      },
      error: () => undefined
    });
  }

  protected blank(): UpdateSourceRecord {
    return blankUpdateSource();
  }

  protected validate(f: UpdateSourceRecord) {
    const errors: Record<string, string> = {};
    if (!f.type) errors['type'] = 'Select a type.';
    if (!f.status) errors['status'] = 'Select a status.';
    return { errors };
  }

  protected override tidy(f: UpdateSourceRecord): UpdateSourceRecord {
    return { ...f, description: f.description.trim() };
  }
}
