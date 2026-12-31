import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { OvLive } from '../../ov/board/ov-api';
import { ComplianceOverviewDto, buildComplianceOverview } from './compliance-overview.data';

/** Compliance Overview: compliance by category, site and standard, certificates and non-compliance (GET /api/dashboards/compliance-overview) */
@Component({
  selector: 'app-compliance-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="live.page()" [live]="live" />`,
})
export class ComplianceOverviewDashboard {
  protected readonly live = new OvLive<ComplianceOverviewDto>({ group: 'compliance-overview', periodParam: 'days', build: buildComplianceOverview });
}
