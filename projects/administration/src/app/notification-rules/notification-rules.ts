import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BellRing, CircleCheck, Mail, Pencil, Plus, Search, Trash2, LucideAngularModule, X } from 'lucide-angular';
import { AdminPage } from '../shared/admin-common';
import { RoleAccessService } from '../role-access-control/role-access.service';
import { UserAdminService } from '../user-management/user-management.service';
import {
  NotificationRuleDto, NotificationRuleOptions, NotificationRuleService, SaveNotificationRuleRequest, eventTypeLabel, eventTypeParts,
  fieldErrors, ruleApiError, toRequest
} from './notification-rules.service';

/** The create / edit form. Lists are edited as sets; source modules as a comma-separated line. */
interface RuleDraft {
  id: string | null;
  name: string;
  eventTypes: Set<string>;
  sourceModules: string;
  minSeverity: string;
  recipientRoles: Set<string>;
  recipientUsers: Set<string>;
  channels: Set<string>;
  enabled: boolean;
}

/** Event types grouped by the module they come from (prefix before the dot), for the checkbox list. */
interface EventGroup {
  module: string;
  types: { value: string; label: string }[];
}

/**
 * Administration > Notification Rules: who is told about which events, on which channels. Rules live in the Notifications
 * service (api/notification-rules) and are applied to every event other services post there; the in-app ones land in the
 * header bell. Recipient roles come from Role & Access Control, users from User Management.
 */
@Component({
  standalone: true,
  selector: 'app-admin-notification-rules',
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './notification-rules.html',
  styleUrls: ['../shared/admin-workspace.css', './notification-rules.css']
})
export class NotificationRulesPage extends AdminPage implements OnInit {
  private readonly service = inject(NotificationRuleService);
  private readonly roleService = inject(RoleAccessService);
  private readonly userService = inject(UserAdminService);

  readonly icons = { BellRing, CircleCheck, Mail, Pencil, Plus, Search, Trash2, X };
  readonly eventLabel = eventTypeLabel;

  readonly rules = signal<NotificationRuleDto[]>([]);
  readonly loading = signal(true);
  readonly loadError = signal<string | null>(null);
  readonly options = signal<NotificationRuleOptions>({ eventTypes: [], severities: [], channels: [] });
  search = '';

  /** Role names for the recipient picker (Role & Access Control). */
  readonly roleNames = computed(() =>
    this.roleService.all().filter((r) => !/^inactive$/i.test(String(r.status))).map((r) => r.name).filter(Boolean).sort((a, b) => a.localeCompare(b))
  );
  /** Users for the recipient picker: the value stored is the email (the Notifications service matches it to the signed-in user). */
  readonly users = computed(() =>
    this.userService.all().filter((u) => !!u.email).map((u) => ({ value: u.email, label: u.name ? `${u.name} (${u.email})` : u.email }))
      .sort((a, b) => a.label.localeCompare(b.label))
  );
  readonly eventGroups = computed<EventGroup[]>(() => {
    const groups = new Map<string, EventGroup>();
    for (const t of this.options().eventTypes) {
      const p = eventTypeParts(t);
      const g = groups.get(p.module) ?? { module: p.module, types: [] };
      g.types.push({ value: t, label: p.event });
      groups.set(p.module, g);
    }
    return [...groups.values()];
  });

  get filtered(): NotificationRuleDto[] {
    const q = this.search.trim().toLowerCase();
    if (!q) return this.rules();
    return this.rules().filter((r) =>
      [r.name, r.minSeverity, ...r.eventTypes, ...r.sourceModules, ...r.recipientRoles, ...r.recipientUsers, ...r.channels].some((v) => v?.toLowerCase().includes(q))
    );
  }

  get enabledCount(): number {
    return this.rules().filter((r) => r.enabled).length;
  }

  get emailCount(): number {
    return this.rules().filter((r) => r.channels.some((c) => c.toLowerCase() === 'email')).length;
  }

  // Dialog
  draft: RuleDraft | null = null;
  errors: Record<string, string> = {};
  formError = '';
  saving = false;
  confirmDelete: NotificationRuleDto | null = null;
  /** ids of rules whose enable switch is being saved */
  readonly toggling = signal<Set<string>>(new Set());

  ngOnInit(): void {
    this.reload();
    this.service.options().subscribe({
      next: (o) => this.options.set({ eventTypes: o?.eventTypes ?? [], severities: o?.severities ?? [], channels: o?.channels ?? [] }),
      error: (err) => this.notify(ruleApiError(err, "Couldn't load the rule options."), 'error')
    });
    this.roleService.ensureLoaded().subscribe({ error: () => this.notify("Couldn't load roles for the recipient list.", 'error') });
  }

  reload(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.service.list().subscribe({
      next: (rows) => {
        this.rules.set(rows ?? []);
        this.loading.set(false);
      },
      error: (err) => {
        this.loading.set(false);
        this.loadError.set(ruleApiError(err, "Couldn't load notification rules."));
      }
    });
  }

  // ----- Table helpers -----
  summary(list: string[], all: string, label: (v: string) => string = (v) => v): string {
    if (!list?.length) return all;
    const shown = list.slice(0, 2).map(label).join(', ');
    return list.length > 2 ? `${shown} +${list.length - 2}` : shown;
  }

  recipients(r: NotificationRuleDto): string {
    const parts = [...r.recipientRoles.map((x) => `Role: ${x}`), ...r.recipientUsers];
    return this.summary(parts, '–');
  }

  severityTone(s: string): string {
    switch (s?.toLowerCase()) {
      case 'critical': return 'red';
      case 'high': return 'orange';
      case 'medium': return 'blue';
      default: return 'grey';
    }
  }

  isToggling(id: string): boolean {
    return this.toggling().has(id);
  }

  /** Enable / disable from the table: PUT with the rule as stored and the new flag. */
  toggle(rule: NotificationRuleDto, input: HTMLInputElement): void {
    const enabled = input.checked;
    this.toggling.update((s) => new Set(s).add(rule.id));
    this.service.update(rule.id, toRequest(rule, { enabled })).subscribe({
      next: (saved) => {
        this.done(rule.id);
        this.rules.update((list) => list.map((r) => (r.id === rule.id ? saved : r)));
        this.notify(`${saved.name} is now ${saved.enabled ? 'enabled' : 'disabled'}.`, 'success');
      },
      error: (err) => {
        this.done(rule.id);
        input.checked = rule.enabled; // put the switch back
        this.notify(ruleApiError(err, `Couldn't update ${rule.name}.`), 'error');
      }
    });
  }

  private done(id: string): void {
    this.toggling.update((s) => {
      const next = new Set(s);
      next.delete(id);
      return next;
    });
  }

  // ----- Dialog -----
  openNew(): void {
    const sev = this.options().severities;
    this.draft = {
      id: null,
      name: '',
      eventTypes: new Set(),
      sourceModules: '',
      minSeverity: sev.includes('Info') ? 'Info' : (sev[0] ?? 'Info'),
      recipientRoles: new Set(),
      recipientUsers: new Set(),
      channels: new Set(this.options().channels.includes('InApp') ? ['InApp'] : []),
      enabled: true
    };
    this.errors = {};
    this.formError = '';
  }

  openEdit(r: NotificationRuleDto): void {
    this.draft = {
      id: r.id,
      name: r.name,
      eventTypes: new Set(r.eventTypes),
      sourceModules: r.sourceModules.join(', '),
      minSeverity: r.minSeverity,
      recipientRoles: new Set(r.recipientRoles),
      recipientUsers: new Set(r.recipientUsers),
      channels: new Set(r.channels),
      enabled: r.enabled
    };
    this.errors = {};
    this.formError = '';
  }

  close(): void {
    if (this.saving) return;
    this.draft = null;
  }

  toggleIn(set: Set<string>, value: string, on: boolean): void {
    if (on) set.add(value);
    else set.delete(value);
  }

  /** Values stored on the rule that are not in the current pick lists (e.g. a role renamed since), so they stay visible. */
  extra(set: Set<string>, known: string[]): string[] {
    return [...set].filter((v) => !known.some((k) => k.toLowerCase() === v.toLowerCase()));
  }

  get knownUsers(): string[] {
    return this.users().map((u) => u.value);
  }

  save(): void {
    const d = this.draft;
    if (!d || this.saving) return;
    this.errors = {};
    this.formError = '';
    if (!d.name.trim()) this.errors['name'] = 'Name is required';
    if (!d.recipientRoles.size && !d.recipientUsers.size) this.errors['recipientRoles'] = 'Name at least one role or user';
    if (!d.channels.size) this.errors['channels'] = 'Pick at least one channel';
    if (Object.keys(this.errors).length) return;

    const body: SaveNotificationRuleRequest = {
      name: d.name.trim(),
      eventTypes: [...d.eventTypes],
      sourceModules: d.sourceModules.split(',').map((s) => s.trim()).filter(Boolean),
      minSeverity: d.minSeverity,
      recipientRoles: [...d.recipientRoles],
      recipientUsers: [...d.recipientUsers],
      channels: [...d.channels],
      enabled: d.enabled
    };
    this.saving = true;
    const call = d.id ? this.service.update(d.id, body) : this.service.create(body);
    call.subscribe({
      next: (saved) => {
        this.saving = false;
        this.rules.update((list) => (d.id ? list.map((r) => (r.id === d.id ? saved : r)) : [...list, saved]));
        this.draft = null;
        this.notify(`${saved.name} ${d.id ? 'saved' : 'created'}.`, 'success');
      },
      error: (err) => {
        this.saving = false;
        const fields = fieldErrors(err);
        if (fields) this.errors = fields;
        this.formError = fields ? '' : ruleApiError(err, `Couldn't ${d.id ? 'save' : 'create'} the rule.`);
      }
    });
  }

  // ----- Delete -----
  askDelete(r: NotificationRuleDto): void {
    this.confirmDelete = r;
  }

  deleteConfirmed(): void {
    const r = this.confirmDelete;
    if (!r) return;
    this.confirmDelete = null;
    this.service.delete(r.id).subscribe({
      next: () => {
        this.rules.update((list) => list.filter((x) => x.id !== r.id));
        this.notify(`${r.name} deleted.`, 'success');
      },
      error: (err) => this.notify(ruleApiError(err, `Couldn't delete ${r.name}.`), 'error')
    });
  }
}
