import { Injectable } from '@angular/core';
import { FinStore, ReportRun, ReportSchedule } from '../shared/fin-store';

/** Report history and schedules of the service instead of the sample ones; each page fills its own. */
@Injectable()
export class FinLiveStore extends FinStore {
  override readonly reportHistory: ReportRun[] = [];
  override readonly schedules: ReportSchedule[] = [];
}
