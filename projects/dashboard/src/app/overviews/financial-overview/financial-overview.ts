import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { OvLive } from '../../ov/board/ov-api';
import { FinancialOverviewDto, buildFinancialOverview } from './financial-overview.data';

/** Financial Overview: asset value, cost, depreciation and budget (GET /api/dashboards/financial-overview) */
@Component({
  selector: 'app-financial-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="live.page()" [live]="live" />`,
})
export class FinancialOverviewDashboard {
  protected readonly live = new OvLive<FinancialOverviewDto>({ group: 'financial-overview', periodParam: 'period', build: buildFinancialOverview });
}
