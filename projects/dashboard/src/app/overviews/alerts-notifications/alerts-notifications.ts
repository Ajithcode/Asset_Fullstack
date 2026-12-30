import { Component } from '@angular/core';
import { OvBoard } from '../../ov/board/ov-board';
import { OvLive } from '../../ov/board/ov-api';
import { AlertsNotificationsDto, buildAlertsNotifications } from './alerts-notifications.data';

/** Alerts & Notifications: alerts by module, severity, site and age, and notification delivery (GET /api/dashboards/alerts-notifications) */
@Component({
  selector: 'app-alerts-notifications',
  standalone: true,
  imports: [OvBoard],
  template: `<ov-board [page]="live.page()" [live]="live" />`,
})
export class AlertsNotificationsDashboard {
  protected readonly live = new OvLive<AlertsNotificationsDto>({ group: 'alerts-notifications', periodParam: 'days', defaultPeriod: '7', build: buildAlertsNotifications });
}
