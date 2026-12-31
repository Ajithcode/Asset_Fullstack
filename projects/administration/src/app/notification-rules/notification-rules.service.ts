import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from 'shared-ui';

/* ===== Shapes of {notificationsApiUrl}api/notification-rules (NotificationRuleEndpoints.cs, Notifications service) ===== */

/** NotificationRuleResponse */
export interface NotificationRuleDto {
  id: string;
  name: string;
  /** Event types the rule applies to; empty = every event type */
  eventTypes: string[];
  /** Source modules the rule applies to (e.g. "Movement & Custody"); empty = every module */
  sourceModules: string[];
  /** Info, Low, Medium, High or Critical: events below it are ignored */
  minSeverity: string;
  /** Role names (as in Role & Access Control) */
  recipientRoles: string[];
  /** User ids, sign-in names or email addresses */
  recipientUsers: string[];
  /** InApp and / or Email */
  channels: string[];
  enabled: boolean;
}

/** SaveNotificationRuleRequest (POST and PUT /{id}). At least one recipient role or user is required. */
export interface SaveNotificationRuleRequest {
  name: string;
  eventTypes: string[];
  sourceModules: string[];
  minSeverity: string;
  recipientRoles: string[];
  recipientUsers: string[];
  channels: string[];
  enabled: boolean;
}

/** GET /options */
export interface NotificationRuleOptions {
  eventTypes: string[];
  severities: string[];
  channels: string[];
}

/** Who is told about which events, on which channels (Notifications service). Managing rules needs the Administration permission. */
@Injectable({ providedIn: 'root' })
export class NotificationRuleService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.notificationsApiUrl}api/notification-rules`;

  /** GET api/notification-rules: the caller's client's rules. */
  list(): Observable<NotificationRuleDto[]> {
    return this.http.get<NotificationRuleDto[]>(this.url);
  }

  /** GET api/notification-rules/options: event types, severities and channels the server accepts. */
  options(): Observable<NotificationRuleOptions> {
    return this.http.get<NotificationRuleOptions>(`${this.url}/options`);
  }

  create(body: SaveNotificationRuleRequest): Observable<NotificationRuleDto> {
    return this.http.post<NotificationRuleDto>(this.url, body);
  }

  update(id: string, body: SaveNotificationRuleRequest): Observable<NotificationRuleDto> {
    return this.http.put<NotificationRuleDto>(`${this.url}/${encodeURIComponent(id)}`, body);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${encodeURIComponent(id)}`);
  }
}

/** The request body for a rule as it is stored (e.g. to flip `enabled` without the dialog). */
export function toRequest(rule: NotificationRuleDto, changes: Partial<SaveNotificationRuleRequest> = {}): SaveNotificationRuleRequest {
  return {
    name: rule.name,
    eventTypes: [...(rule.eventTypes ?? [])],
    sourceModules: [...(rule.sourceModules ?? [])],
    minSeverity: rule.minSeverity,
    recipientRoles: [...(rule.recipientRoles ?? [])],
    recipientUsers: [...(rule.recipientUsers ?? [])],
    channels: [...(rule.channels ?? [])],
    enabled: rule.enabled,
    ...changes
  };
}

/** Field errors of a 400 ValidationProblem (field name -> first message), or null when the error is not one. */
export function fieldErrors(err: unknown): Record<string, string> | null {
  if (!(err instanceof HttpErrorResponse) || err.status !== 400 || !err.error?.errors) return null;
  const out: Record<string, string> = {};
  for (const [k, v] of Object.entries(err.error.errors as Record<string, string[]>)) {
    if (v?.length) out[k.charAt(0).toLowerCase() + k.slice(1)] = v[0];
  }
  return out;
}

/** One line for a failed call: validation message, the server's message (403 permission text), or the status. */
export function ruleApiError(err: unknown, fallback: string): string {
  if (err instanceof HttpErrorResponse) {
    const body = err.error;
    if (body?.errors) {
      const first = Object.values(body.errors as Record<string, string[]>)[0];
      if (first?.length) return first[0];
    }
    if (typeof body?.message === 'string' && body.message) return body.message;
    if (typeof body?.detail === 'string' && body.detail) return body.detail;
    switch (err.status) {
      case 0: return 'The Notifications service is unreachable. Check that the backend is running.';
      case 401: return 'Your session has expired. Sign in again.';
      case 403: return "Your role doesn't allow you to manage notification rules.";
      case 404: return 'The rule no longer exists on the server.';
    }
  }
  return fallback;
}

/** "movement-custody.exception-raised" -> { module: "Movement Custody", event: "Exception raised" } */
export function eventTypeParts(type: string): { module: string; event: string } {
  const [mod, ...rest] = type.split('.');
  const words = (s: string) => s.split('-').filter(Boolean);
  const title = (s: string) => words(s).map((w) => w.charAt(0).toUpperCase() + w.slice(1)).join(' ');
  const sentence = (s: string) => {
    const w = words(s).join(' ');
    return w.charAt(0).toUpperCase() + w.slice(1);
  };
  return rest.length ? { module: title(mod), event: sentence(rest.join('.')) } : { module: 'Other', event: sentence(mod) };
}

export function eventTypeLabel(type: string): string {
  const p = eventTypeParts(type);
  return `${p.module} · ${p.event}`;
}
