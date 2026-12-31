import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { OvLive } from '../../ov/board/ov-api';
import { InspectionOverviewDto, buildInspectionOverview } from './inspection-overview.data';

/** Inspection Overview: inspections, compliance, findings and corrective actions (GET /api/dashboards/inspection-overview) */
@Component({
  selector: 'app-inspection-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="live.page()" [live]="live" />`,
})
export class InspectionOverviewDashboard {
  protected readonly live = new OvLive<InspectionOverviewDto>({ group: 'inspection-overview', periodParam: 'days', build: buildInspectionOverview });
}
