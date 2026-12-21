import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { KPIS_INSIGHTS } from './kpis-insights.data';

/** KPIs & Insights: consolidated performance metrics, trends and actionable insights */
@Component({
  selector: 'app-kpis-insights',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class KpisInsightsDashboard {
  protected readonly page = KPIS_INSIGHTS;
}
