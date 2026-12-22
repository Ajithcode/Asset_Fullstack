import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { WIP_OPERATIONS_OVERVIEW } from './wip-operations-overview.data';

/** WIP / Operations Overview: work in progress, throughput and operational status */
@Component({
  selector: 'app-wip-operations-overview',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class WipOperationsOverviewDashboard {
  protected readonly page = WIP_OPERATIONS_OVERVIEW;
}
