import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { OvLive } from '../../ov/board/ov-api';
import { KpisInsightsDto, buildKpisInsights } from './kpis-insights.data';

/** KPIs & Insights: KPIs against targets, trends, insights and focus areas (GET /api/dashboards/kpis-insights) */
@Component({
  selector: 'app-kpis-insights',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="live.page()" [live]="live" />`,
})
export class KpisInsightsDashboard {
  protected readonly live = new OvLive<KpisInsightsDto>({ group: 'kpis-insights', periodParam: 'days', build: buildKpisInsights });
}
