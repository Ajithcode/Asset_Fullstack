import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { QueueEntry, QueuePriority, QueueSla } from './wip-queue-aging.data';

/** Queue row with the figures the WIP service calculated (wait, dwell limit, SLA state, position). */
export interface ApiQueueEntry extends QueueEntry {
  /** API record id of the WIP item (used by move / expedite) */
  uid: string;
  waitMin: number;
  maxDwellMin: number;
  slaState: string;
  position: number;
  queueLength: number;
  carrierType: string;
}

export interface QueueBoard {
  entries: ApiQueueEntry[];
  slas: QueueSla[];
  /** Station codes of the selected work center (or of the queued items when no work center is chosen) */
  stations: string[];
  /** Max dwell per station (work-center station settings, default 30 min) */
  stationMaxDwell: Record<string, number>;
  asOf: string;
}

interface BoardDto {
  asOf: string;
  slas: { code: string; name: string; rule: string; limitMinutes: number }[];
  stations: { stationId: string; maxDwellMinutes: number }[];
  items: {
    wipItemId: string;
    wipItemNo: string | null;
    productCode: string | null;
    jobOrderNo: string | null;
    carrierId: string | null;
    carrierType: string | null;
    workCenterCode: string | null;
    stationId: string;
    arrivedAt: string | null;
    locationSource: string | null;
    priority: string | null;
    position: number;
    queueLength: number;
    expedited: boolean;
    waitMinutes: number;
    maxDwellMinutes: number;
    slaState: string;
    issueId: string | null;
  }[];
}

interface ActionDto {
  message?: string;
}

const PRIORITIES: QueuePriority[] = ['High', 'Medium', 'Low'];

/**
 * WIP Queue & Aging API (WIP service, port 5440): GET /api/live-wip/queue-board, POST /api/live-wip/queues/{station}/move | expedite,
 * POST /api/wip-issues (raise a queue-delay issue).
 */
@Injectable({ providedIn: 'root' })
export class WipQueueAgingApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api`;

  /** All queued items of the work center ('' = every work center); filters are applied on the screen. */
  board(workCenter: string): Observable<QueueBoard> {
    const params = workCenter ? new HttpParams().set('workCenterId', workCenter) : new HttpParams();
    return this.http.get<BoardDto>(`${this.base}/live-wip/queue-board`, { params }).pipe(
      map((r) => {
        const entries = (r.items ?? []).map(
          (i): ApiQueueEntry => ({
            uid: i.wipItemId,
            itemId: i.wipItemNo ?? i.wipItemId,
            productCode: i.productCode ?? '',
            jobCode: i.jobOrderNo ?? '',
            carrier: i.carrierId ?? '',
            carrierType: i.carrierType ?? '',
            workCenter: i.workCenterCode ?? '',
            station: i.stationId,
            arrival: localIso(i.arrivedAt),
            locSource: i.locationSource ?? '',
            priority: (PRIORITIES.find((p) => p.toLowerCase() === (i.priority ?? '').toLowerCase()) ?? 'Medium') as QueuePriority,
            seq: i.position,
            expedited: i.expedited,
            issue: i.issueId ?? '',
            waitMin: i.waitMinutes ?? 0,
            maxDwellMin: i.maxDwellMinutes ?? 30,
            slaState: i.slaState,
            position: i.position,
            queueLength: i.queueLength,
          }),
        );
        const stationMaxDwell: Record<string, number> = {};
        (r.stations ?? []).forEach((s) => (stationMaxDwell[s.stationId] = s.maxDwellMinutes));
        return {
          entries,
          slas: (r.slas ?? []).map((s) => ({ code: s.code, name: s.name, rule: s.rule, limitMin: s.limitMinutes })),
          stations: (r.stations ?? []).map((s) => s.stationId),
          stationMaxDwell,
          asOf: r.asOf,
        };
      }),
    );
  }

  move(station: string, wipItemId: string, direction: 'up' | 'down'): Observable<string> {
    return this.http
      .post<ActionDto>(`${this.base}/live-wip/queues/${encodeURIComponent(station)}/move`, { wipItemId, direction })
      .pipe(map((r) => r?.message ?? ''));
  }

  expedite(station: string, wipItemId: string, reason?: string): Observable<string> {
    return this.http
      .post<ActionDto>(`${this.base}/live-wip/queues/${encodeURIComponent(station)}/expedite`, { wipItemId, reason: reason ?? null })
      .pipe(map((r) => r?.message ?? ''));
  }

  /** Raises a queue-delay issue in Issues & Delays for the item; returns the new issue ID. */
  raiseIssue(e: ApiQueueEntry, title: string, description: string, severity: string): Observable<string> {
    return this.http
      .post<{ issueId?: string; id?: string }>(`${this.base}/wip-issues`, {
        title,
        issueType: 'Queue Delay',
        description,
        severity,
        priority: e.priority,
        stationId: e.station,
        wipItemId: e.uid,
        estimatedDelayMinutes: Math.round(e.waitMin),
        startsDelay: true,
      })
      .pipe(map((r) => r?.issueId ?? r?.id ?? ''));
  }
}
