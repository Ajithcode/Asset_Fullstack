import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { ALERTS_NOTIFICATIONS } from './alerts-notifications.data';

/** Alerts & Notifications Dashboard: real-time alerts, exceptions and notification delivery */
@Component({
  selector: 'app-alerts-notifications',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="page" />`,
})
export class AlertsNotificationsDashboard {
  protected readonly page = ALERTS_NOTIFICATIONS;
}
