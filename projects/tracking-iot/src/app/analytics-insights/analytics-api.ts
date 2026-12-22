import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError } from 'rxjs';
import { apiError, tenantParams, trackingUrl } from '../shared/tracking-api';

export interface InsightsZone { zoneId: string; name: string; floorName: string | null; siteName: string | null; occupancyNow: number; visits: number; avgDwellMinutes: number | null; totalDwellHours: number; alerts: number }
export interface InsightsAssetMoves { assetId: string; assetName: string | null; assetType: string | null; total: number; perDay: number[] }
export interface InsightsZoneAlerts { zoneId: string; name: string; total: number; perDay: number[] }
export interface InsightsUtilisation { assetId: string; assetName: string | null; assetType: string | null; inZoneHours: number; percent: number }
export interface InsightsLowBattery { tagId: string; assetId: string | null; assetName: string | null; battery: number }

/** GET /api/real-time-location/analytics: everything Analytics & Insights shows, aggregated server side in ONE call. */
export interface AnalyticsInsightsDto {
  generatedAt: string;
  days: number;
  timeZone: string;
  from: string;
  to: string;
  dayKeys: string[];
  /** Days covered by the uptime / connectivity figures (the data-gap scan is limited to the last 7 days). */
  uptimeDays: number;
  kpis: {
    avgUptimePercent: number | null; coveragePercent: number | null; coverageDelta: number | null; events: number; eventsDeltaPercent: number | null;
    resolutionPercent: number | null; resolutionDelta: number | null; alertsRaised: number; alertsResolved: number;
  };
  devices: { online: number; idle: number; offline: number; notInUse: number };
  connectivity: { date: string; online: number; warning: number; offline: number }[];
  sites: { name: string; devices: number; uptimePercent: number | null; alerts: number }[];
  zones: InsightsZone[];
  movesPerAsset: InsightsAssetMoves[];
  busiestHours: number[];
  /** [2-hour slot 0..11][weekday Mon..Sun] zone entries. */
  heat: number[][];
  alertCategories: { category: string; count: number }[];
  alertsPerZone: InsightsZoneAlerts[];
  utilisation: InsightsUtilisation[];
  utilisationOverallPercent: number | null;
  offlineRise: { site: string; percent: number; device: string } | null;
  lowBattery: InsightsLowBattery[];
}

@Injectable({ providedIn: 'root' })
export class AnalyticsApi {
  private readonly http = inject(HttpClient);

  /** One batch call for the last `days` local days (1-30), optionally limited to a site / asset type / technology. */
  insights(days: number, site: string, assetType: string, tech: string): Observable<AnalyticsInsightsDto> {
    return this.http
      .get<AnalyticsInsightsDto>(trackingUrl('real-time-location/analytics'), { params: tenantParams({ days, site, assetType, tech }) })
      .pipe(catchError((err) => apiError(err, 'Could not load analytics data.')));
  }
}
