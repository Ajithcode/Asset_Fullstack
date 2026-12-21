import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { INSPECTION_OVERVIEW } from './inspection-overview.data';

/** Inspection Overview: inspection status, compliance, findings and schedule */
@Component({
  selector: 'app-inspection-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class InspectionOverviewDashboard {
  protected readonly page = INSPECTION_OVERVIEW;
}
