import type { AnalyticsGroup, AnalyticsQuery } from './analytics-api.service';
import { ASSET_PERFORMANCE_STATIC } from '../asset-performance/asset-performance.static';
import { MAINTENANCE_ANALYTICS_STATIC } from '../maintenance-analytics/maintenance-analytics.static';
import { INSPECTION_ANALYTICS_STATIC } from '../inspection-analytics/inspection-analytics.static';
import { PRODUCTION_ANALYTICS_STATIC } from '../wip-production-analytics/wip-production-analytics.static';

// STATIC DEMO: the Report Analytics endpoint groups AnalyticsApiService answers in the browser.

/** One endpoint group of the Report Analytics API, served from static demo data. */
export interface AnalyticsStaticSource {
  /** GET api/{group}/filters */
  filters(): unknown;
  /** GET api/{group}/overview */
  overview(query: AnalyticsQuery): unknown;
  /** Any other GET api/{group}/{path} (e.g. assets, backlog, orders, compare-periods); undefined when the path is not served. */
  get(path: string, query: AnalyticsQuery): unknown;
}

export const ANALYTICS_STATIC: Record<AnalyticsGroup, AnalyticsStaticSource> = {
  'asset-performance': ASSET_PERFORMANCE_STATIC,
  'maintenance-analytics': MAINTENANCE_ANALYTICS_STATIC,
  'inspection-analytics': INSPECTION_ANALYTICS_STATIC,
  'production-analytics': PRODUCTION_ANALYTICS_STATIC
};
