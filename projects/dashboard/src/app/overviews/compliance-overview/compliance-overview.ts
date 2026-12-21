import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { COMPLIANCE_OVERVIEW } from './compliance-overview.data';

/** Compliance Overview: regulatory, statutory and internal compliance across assets, sites and operations */
@Component({
  selector: 'app-compliance-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class ComplianceOverviewDashboard {
  protected readonly page = COMPLIANCE_OVERVIEW;
}
