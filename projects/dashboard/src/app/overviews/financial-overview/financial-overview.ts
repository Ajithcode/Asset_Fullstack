import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { FINANCIAL_OVERVIEW } from './financial-overview.data';

/** Financial Overview: asset investment, cost, depreciation, budget and ROI */
@Component({
  selector: 'app-financial-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class FinancialOverviewDashboard {
  protected readonly page = FINANCIAL_OVERVIEW;
}
