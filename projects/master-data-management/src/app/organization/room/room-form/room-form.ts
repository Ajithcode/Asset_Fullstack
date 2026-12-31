import { Component, EventEmitter, Input, OnChanges, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, X } from 'lucide-angular';
import { BfzService } from '../../building-floor-zone/bfz.service';
import { BfzRecord } from '../../building-floor-zone/bfz.model';
import { RoomRecord, blankRoom } from '../room.model';
import { RoomService } from '../room.service';

type Tab = 'basic' | 'details';

/** Right-hand "Add / Edit Room" panel. Emits the finished record; the page saves it. */
@Component({
  selector: 'app-room-form',
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './room-form.html',
  styleUrls: ['../../../shared/styles/mdm-drawer.css', '../../../shared/styles/mdm-drawer-extras.css', '../../../people/people-form.css', '../../../maintenance/maintenance-form.css', '../../../shared/styles/mdm-purple-theme.css']
})
export class RoomForm implements OnChanges {
  // 'edit' changes `record`; 'add' creates a new one, pre-filled from it if given (Duplicate)
  @Input() mode: 'add' | 'edit' = 'add';
  @Input() record: RoomRecord | null = null;
  @Output() saved = new EventEmitter<RoomRecord>();
  @Output() cancelled = new EventEmitter<void>();

  private readonly store = inject(RoomService);
  private readonly spaces = inject(BfzService);
  readonly icons = { X };
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'basic', label: 'Basic Information' },
    { id: 'details', label: 'Additional Details' }
  ];

  tab: Tab = 'basic';
  form: RoomRecord = blankRoom();
  errors: Record<string, string> = {};
  // Pickers work on the Building / Floor / Zone codes; the ids are looked up on save
  buildingCode = '';
  floorCode = '';
  zoneCode = '';
  // "Site › Building › Floor › Zone › Room" from GET location-path, for a saved room
  path = '';
  private original: RoomRecord | null = null;

  constructor() {
    this.spaces.ensureLoaded().subscribe({ next: () => this.pickFromRecord(), error: () => undefined });
  }

  ngOnChanges(): void {
    this.original = this.mode === 'edit' ? this.record : null;
    this.form = this.record ? structuredClone(this.record) : blankRoom();
    if (!this.isEdit) this.form.id = '';
    this.errors = {};
    this.tab = 'basic';
    this.path = '';
    this.pickFromRecord();
    const id = this.original?.id;
    if (id) {
      this.store.path(id).subscribe({
        next: (p) => {
          if (this.original?.id === id) this.path = p.path;
        },
        error: () => undefined
      });
    }
  }

  get isEdit(): boolean {
    return this.original !== null;
  }

  get isLastTab(): boolean {
    return this.tab === this.tabs[this.tabs.length - 1].id;
  }

  get buildings(): BfzRecord[] {
    return this.spaces.buildings().filter((b) => b.status === 'Active' || b.code === this.buildingCode);
  }

  get floors(): BfzRecord[] {
    return this.buildingCode ? this.spaces.floorsOf(this.buildingCode).filter((f) => f.status === 'Active' || f.code === this.floorCode) : [];
  }

  /** Zones on the chosen floor, plus zones that cover the whole building (no floor); the server accepts only these. */
  get zones(): BfzRecord[] {
    if (!this.buildingCode || !this.floorCode) return [];
    return this.spaces
      .zonesOfBuilding(this.buildingCode)
      .filter((z) => (z.floorCode === this.floorCode || !z.floorCode) && (z.status === 'Active' || z.code === this.zoneCode));
  }

  get roomTypes(): string[] {
    return this.store.roomTypes();
  }

  buildingChanged(): void {
    this.floorCode = '';
    this.zoneCode = '';
  }

  floorChanged(): void {
    if (this.zoneCode && !this.zones.some((z) => z.code === this.zoneCode)) this.zoneCode = '';
  }

  submit(): void {
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'Enter a name.';
    if (!f.code.trim()) errors['code'] = 'Enter a code.';
    if (!this.buildingCode) errors['building'] = 'Select a building.';
    if (!this.floorCode) errors['floor'] = 'Select a floor.';
    else if (f.code.trim() && this.store.isCodeTaken(f.code, this.spaces.idOf(this.floorCode) ?? '', this.original?.id ?? ''))
      errors['code'] = `${f.code.trim().toUpperCase()} is already used on this floor.`;
    if (!f.status) errors['status'] = 'Select a status.';
    const details: Record<string, string> = {};
    if (f.capacity !== null && f.capacity < 0) details['capacity'] = 'Capacity cannot be negative.';
    if (f.area !== null && f.area < 0) details['area'] = 'Area cannot be negative.';

    // Next: the basic step must be valid first
    if (!this.isLastTab) {
      this.errors = errors;
      if (!Object.keys(errors).length) this.tab = 'details';
      return;
    }
    this.errors = { ...errors, ...details };
    if (Object.keys(errors).length) {
      this.tab = 'basic';
      return;
    }
    if (Object.keys(details).length) return;

    const building = this.spaces.find(this.buildingCode);
    const floor = this.spaces.find(this.floorCode);
    const zone = this.spaces.find(this.zoneCode || null);
    this.saved.emit({
      ...f,
      name: f.name.trim(),
      code: f.code.trim().toUpperCase(),
      roomType: f.roomType.trim(),
      description: f.description.trim(),
      buildingId: this.spaces.idOf(this.buildingCode) ?? '',
      buildingName: building?.name ?? '',
      floorId: this.spaces.idOf(this.floorCode) ?? '',
      floorName: floor?.name ?? '',
      zoneId: (zone && this.spaces.idOf(zone.code)) ?? '',
      zoneName: zone?.name ?? ''
    });
  }

  /** Sets the pickers from the record's building, floor and zone ids (once the spaces have loaded). */
  private pickFromRecord(): void {
    const codeOf = (id: string) => (id ? (this.spaces.all().find((r) => this.spaces.idOf(r.code) === id)?.code ?? '') : '');
    this.buildingCode = codeOf(this.form.buildingId);
    this.floorCode = codeOf(this.form.floorId);
    this.zoneCode = codeOf(this.form.zoneId);
  }
}
