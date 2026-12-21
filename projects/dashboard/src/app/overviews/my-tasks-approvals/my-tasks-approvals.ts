import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { MY_TASKS_APPROVALS } from './my-tasks-approvals.data';

/** My Tasks / Approvals Dashboard: assigned tasks, pending approvals and action items across modules */
@Component({
  selector: 'app-my-tasks-approvals',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class MyTasksApprovalsDashboard {
  protected readonly page = MY_TASKS_APPROVALS;
}
