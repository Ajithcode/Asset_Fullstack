import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { OvLive } from '../../ov/board/ov-api';
import { MyTasksDto, buildMyTasksApprovals } from './my-tasks-approvals.data';

/** My Tasks / Approvals: the signed-in user's open tasks and pending approvals (GET /api/dashboards/my-tasks-approvals) */
@Component({
  selector: 'app-my-tasks-approvals',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="live.page()" [live]="live" />`,
})
export class MyTasksApprovalsDashboard {
  protected readonly live = new OvLive<MyTasksDto>({ group: 'my-tasks-approvals', periodParam: 'period', build: buildMyTasksApprovals });
}
