import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { EXECUTIVE } from './executive.data';

/** Executive Dashboard: enterprise view of assets, work orders, maintenance and utilization */
@Component({
  selector: 'app-executive-dashboard',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class ExecutiveDashboard {
  protected readonly page = EXECUTIVE;
}
