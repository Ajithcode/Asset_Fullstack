import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { MAINTENANCE_OVERVIEW } from './maintenance-overview.data';

/** Maintenance Overview: work orders, PM compliance, MTTR/MTBF, cost and downtime */
@Component({
  selector: 'app-maintenance-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class MaintenanceOverviewDashboard {
  protected readonly page = MAINTENANCE_OVERVIEW;
}
