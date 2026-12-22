import { Component, Input } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ClipboardList, Flag, LucideAngularModule } from 'lucide-angular';

/** Basic Information block shared by the Preventive, Predictive and Condition-Based type screens. */
export interface TypeForm {
  type: string;
  code: string;
  name: string;
  description: string;
  category: string;
  priority: string;
  active: boolean;
}

export const MAINTENANCE_TYPE_OPTIONS = ['Preventive (Time/Meter)', 'Predictive', 'Condition-Based', 'Corrective', 'Breakdown', 'Emergency'];
export const CATEGORY_OPTIONS = ['HVAC', 'Electrical', 'Mechanical', 'Plumbing', 'Fire Safety', 'IT & Low Current'];
export const PRIORITY_OPTIONS = ['Low', 'Medium', 'High', 'Critical'];

const FLAG_COLORS: Record<string, string> = { Low: '#16a34a', Medium: '#f59e0b', High: '#ea580c', Critical: '#dc2626' };

/** Labels of the required fields that are still empty */
export function typeFormMissing(f: TypeForm): string[] {
  const missing: string[] = [];
  if (!f.type) missing.push('Maintenance Type');
  if (!f.code.trim()) missing.push('Code');
  if (!f.name.trim()) missing.push('Name');
  return missing;
}

@Component({
  selector: 'mnt-type-basic-info',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css'],
  styles: [`
    :host { display: block; min-width: 0; }
    :host > .card { height: 100%; box-sizing: border-box; }
    .bi { display: grid; grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr); gap: 10px 22px; }
    .bi .span-2 { grid-column: 1 / -1; }
    .bi-tail { grid-column: 1 / -1; display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) minmax(0, 0.8fr); gap: 10px 22px; align-items: end; }
    .bi-tail .switch { height: 40px; }
    textarea.control { min-height: 56px; }
    @media (max-width: 640px) { .bi, .bi-tail { grid-template-columns: minmax(0, 1fr); } }
  `],
  template: `
    <section class="card">
      <div class="card-head"><h2 class="card-title"><lucide-icon [img]="ClipboardList" [size]="20" />Basic Information</h2></div>
      <div class="bi">
        <label class="field">
          <span class="field-label">Maintenance Type <span class="req">*</span></span>
          <select class="control" [(ngModel)]="form.type" [class.invalid]="submitted && !form.type">
            @for (t of types; track t) { <option [value]="t">{{ t }}</option> }
          </select>
          @if (submitted && !form.type) { <span class="field-error">Maintenance type is required</span> }
        </label>
        <label class="field">
          <span class="field-label">Code <span class="req">*</span></span>
          <input class="control" [(ngModel)]="form.code" [class.invalid]="submitted && !form.code.trim()" />
          @if (submitted && !form.code.trim()) { <span class="field-error">Code is required</span> }
        </label>
        <label class="field span-2">
          <span class="field-label">Name <span class="req">*</span></span>
          <input class="control" [(ngModel)]="form.name" [class.invalid]="submitted && !form.name.trim()" />
          @if (submitted && !form.name.trim()) { <span class="field-error">Name is required</span> }
        </label>
        <label class="field span-2">
          <span class="field-label">Description</span>
          <textarea class="control" rows="2" [(ngModel)]="form.description"></textarea>
        </label>
        <div class="bi-tail">
          <label class="field">
            <span class="field-label">Category</span>
            <select class="control" [(ngModel)]="form.category">
              @for (c of categories; track c) { <option [value]="c">{{ c }}</option> }
            </select>
          </label>
          <label class="field">
            <span class="field-label">Priority</span>
            <span class="input-icon">
              <lucide-icon [img]="Flag" [size]="16" [color]="flagColor(form.priority)" />
              <select class="control" [(ngModel)]="form.priority">
                @for (p of priorities; track p) { <option [value]="p">{{ p }}</option> }
              </select>
            </span>
          </label>
          <div class="field">
            <span class="field-label">Status</span>
            <label class="switch"><input type="checkbox" [(ngModel)]="form.active" /><span class="track"></span>{{ form.active ? 'Active' : 'Inactive' }}</label>
          </div>
        </div>
      </div>
    </section>
  `
})
export class TypeBasicInfo {
  /** Mutated in place through ngModel; the page replaces the object to reset it */
  @Input({ required: true }) form!: TypeForm;
  /** Show required-field errors (set after a Save attempt) */
  @Input() submitted = false;

  protected readonly types = MAINTENANCE_TYPE_OPTIONS;
  protected readonly categories = CATEGORY_OPTIONS;
  protected readonly priorities = PRIORITY_OPTIONS;
  protected readonly ClipboardList = ClipboardList;
  protected readonly Flag = Flag;

  flagColor(priority: string): string {
    return FLAG_COLORS[priority] ?? '#6b6880';
  }
}
