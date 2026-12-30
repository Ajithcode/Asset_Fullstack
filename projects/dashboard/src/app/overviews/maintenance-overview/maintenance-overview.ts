import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { OvLive } from '../../ov/board/ov-api';
import { MaintenanceOverviewDto, buildMaintenanceOverview } from './maintenance-overview.data';

/** Maintenance Overview: work orders, PM compliance, MTTR/MTBF, cost and downtime (GET /api/dashboards/maintenance-overview) */
@Component({
  selector: 'app-maintenance-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="live.page()" [live]="live" />`,
})
export class MaintenanceOverviewDashboard {
  protected readonly live = new OvLive<MaintenanceOverviewDto>({ group: 'maintenance-overview', periodParam: 'days', build: buildMaintenanceOverview });
}
