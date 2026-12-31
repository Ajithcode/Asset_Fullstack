import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ArrowDown, ArrowUp, ChevronLeft, ChevronRight, DoorOpen, Ellipsis, LucideAngularModule, Plus, Search } from 'lucide-angular';
import { Observable, finalize } from 'rxjs';
import { MASTER_DATA_BASE_PATH } from 'shared-ui';
import { ListPage } from '../../shared/list-page';
import { apiErrorMessage } from '../../shared/mdm-api';
import { BfzService } from '../building-floor-zone/bfz.service';
import { RoomForm } from './room-form/room-form';
import { RoomFilters, RoomRecord } from './room.model';
import { RoomService } from './room.service';

type SortKey = 'name' | 'code' | 'buildingName' | 'floorName' | 'capacity';

/** Master Data Management > Organization > Room (/api/master-data/rooms) */
@Component({
  selector: 'app-mdm-organization-room',
  imports: [FormsModule, RouterLink, LucideAngularModule, RoomForm],
  templateUrl: './room.html',
  styleUrls: ['../../shared/styles/mdm-page.css', '../../people/people.css', '../../maintenance/maintenance.css', '../../shared/styles/mdm-purple-theme.css']
})
export class RoomPage extends ListPage<RoomRecord, RoomFilters, SortKey> implements OnInit {
  readonly service = inject(RoomService);
  private readonly spaces = inject(BfzService);
  saving = false;
  readonly basePath = MASTER_DATA_BASE_PATH;
  readonly statuses = ['Active', 'Inactive'];
  readonly icons = { DoorOpen, Search, Plus, Ellipsis, ArrowUp, ArrowDown, ChevronLeft, ChevronRight };

  constructor() {
    super({ search: '', buildingId: '', status: '' });
  }

  ngOnInit(): void {
    this.service.load().subscribe({ error: (err) => this.notify(`Could not load rooms: ${apiErrorMessage(err)}`) });
    this.spaces.ensureLoaded().subscribe({ error: () => undefined });
  }

  /** Buildings the loaded rooms are in, for the filter. */
  get buildings(): { id: string; name: string }[] {
    const seen = new Map<string, string>();
    for (const r of this.service.all()) if (r.buildingId && !seen.has(r.buildingId)) seen.set(r.buildingId, r.buildingName);
    return [...seen].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name));
  }

  keyOf(r: RoomRecord): string {
    return r.id;
  }

  nameOf(r: RoomRecord): string {
    return r.name;
  }

  protected all(): RoomRecord[] {
    return this.service.all();
  }

  protected matches(r: RoomRecord, f: RoomFilters): boolean {
    const term = f.search.trim().toLowerCase();
    return (
      (!f.buildingId || r.buildingId === f.buildingId) &&
      (!f.status || r.status === f.status) &&
      (!term || [r.name, r.code, r.roomType, r.floorName, r.zoneName, r.description].some((v) => v.toLowerCase().includes(term)))
    );
  }

  protected sortValue(r: RoomRecord, key: SortKey): string | number {
    return key === 'capacity' ? (r.capacity ?? -1) : r[key];
  }

  protected removeRecords(ids: string[]): Observable<unknown> {
    return this.service.delete(ids);
  }

  // A copy keeps the floor, zone and details; the code must be new on the floor
  duplicate(r: RoomRecord): void {
    this.openAdd({ ...structuredClone(r), id: '', code: '', name: `${r.name} (Copy)`, status: 'Active' });
  }

  onSaved(record: RoomRecord): void {
    if (this.saving) return;
    this.saving = true;
    const isNew = !record.id;
    this.service
      .persist(record)
      .pipe(finalize(() => (this.saving = false)))
      .subscribe({
        next: () => {
          this.notify(`${record.name} ${isNew ? 'added' : 'updated'}.`);
          this.closeForm();
        },
        error: (err) => this.notify(apiErrorMessage(err))
      });
  }

  toggleStatus(r: RoomRecord): void {
    this.menuFor = null;
    const status = r.status === 'Active' ? 'Inactive' : 'Active';
    this.service.setStatus(r, status).subscribe({
      next: () => this.notify(`${r.name} marked ${status}.`),
      error: (err) => this.notify(apiErrorMessage(err))
    });
  }
}
