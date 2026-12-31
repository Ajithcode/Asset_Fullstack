import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { OvLive } from '../../ov/board/ov-api';
import { ExecutiveDto, buildExecutive } from './executive.data';

/** Executive Dashboard: enterprise view of assets, work orders, maintenance and utilization (GET /api/dashboards/executive) */
@Component({
  selector: 'app-executive-dashboard',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="live.page()" [live]="live" />`,
})
export class ExecutiveDashboard {
  protected readonly live = new OvLive<ExecutiveDto>({ group: 'executive', periodParam: 'days', build: buildExecutive });
}
