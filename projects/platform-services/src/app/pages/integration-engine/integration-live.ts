import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ChartNoAxesColumnIncreasing, Download, Layers, Link, LucideAngularModule, Pause, Pencil, Play, Plus, Search, Send, Settings, Trash2, Waypoints, Workflow, X, Zap
} from 'lucide-angular';
import { MkCard, Toast, num } from '../../kit';
import { rangeParams } from '../iot-engine/iot-store';
import { IeJobSetup } from './ie-job-setup';
import {
  ApiChannel, ApiConnector, ApiEngineSettings, ApiFormOptions, ApiJobRow, ApiLogs, ApiMapping, ApiMappingRow, ApiPage, ApiRun, ApiSystem, IntegrationApi, NO_OPTIONS, TRANSFORMS,
  percent, plural, runText, runTone, timeZone, transformHint, transformLabel, when
} from './integration-api';
import { IeSectionKey } from './integration-common';

const TITLES: Record<IeSectionKey, string> = {
  connectors: 'Connectors', 'data-mapping': 'Data Mapping', 'integration-flows': 'Integration Flows', 'message-broker': 'Message Broker', logs: 'Logs & Monitoring', settings: 'Settings'
};
const ICONS = { connectors: Link, 'data-mapping': Waypoints, 'integration-flows': Workflow, 'message-broker': Layers, logs: ChartNoAxesColumnIncreasing, settings: Settings };

const AUTH_NAMES: Record<string, string> = { None: 'None', ApiKey: 'API key', Basic: 'User name and password', Bearer: 'Bearer token', OAuth2: 'OAuth 2.0 (client credentials)' };
const NEW_SYSTEM = {
  name: '', code: '', vendor: '', systemType: 'Other', integrationType: 'REST API', connectorVersion: '', environment: 'Production', baseUrl: '', healthPath: '', timeoutSeconds: null as number | null,
  authType: 'None', authUserName: '', apiKeyHeader: '', tokenUrl: '', tokenScope: '', secret: ''
};
const NO_LOGS: ApiLogs = { items: [], total: 0, page: 1, pageSize: 50, info: 0, warn: 0, error: 0 };
const NO_MAP = { job: '', field: '', external: '', transform: 'None', value: '' };

/** The engine tabs that are not menu pages, with the server's data (api mode; IeSection shows the samples). */
@Component({
  selector: 'ie-section-live',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCard, IeJobSetup],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './integration-common.css', './integration-sections.css'],
  templateUrl: './integration-live.html'
})
export class IeSectionLive {
  readonly key = input.required<IeSectionKey>();
  protected readonly store = inject(IntegrationApi);
  private readonly toast = inject(Toast);
  private readonly dateScope = inject(DateScopeService);

  protected readonly i = { Search, Plus, Trash2, Play, Pause, Zap, Send, Download, Pencil, X };
  protected readonly num = num;
  protected readonly when = when;
  protected readonly percent = percent;
  protected readonly runTone = runTone;
  protected readonly transforms = TRANSFORMS;
  protected readonly transformLabel = transformLabel;
  protected readonly transformHint = transformHint;
  protected readonly authNames = AUTH_NAMES;
  protected readonly title = computed(() => TITLES[this.key()]);
  protected readonly icon = computed(() => ICONS[this.key()]);
  /** What a second click deletes */
  protected readonly confirming = signal('');

  constructor() {
    effect(() => {
      const key = this.key();
      untracked(() => {
        this.confirming.set('');
        if (key === 'connectors') this.readConnectors();
        if (key === 'data-mapping') { this.readMappings(); this.readFlows(); }
        if (key === 'integration-flows') { this.readFlows(); this.readOptions(); }
        if (key === 'message-broker') this.readBroker();
        if (key === 'settings') this.readSettings();
      });
    });
    effect(() => {
      if (this.key() !== 'logs') return;
      const params = { ...this.logParams(), page: this.logPage(), pageSize: 50 };
      untracked(() => this.store.read<ApiLogs>('logs', 'logs', (l) => this.logs.set(l), params));
    });
  }

  /** True on the second click on the same thing */
  private sure(what: string): boolean {
    if (this.confirming() === what) { this.confirming.set(''); return true; }
    this.confirming.set(what);
    return false;
  }

  // ===== Connectors =====
  protected readonly connectors = signal<ApiConnector[]>([]);
  protected readonly conQuery = signal('');
  protected readonly conHealth = signal('');
  protected readonly conRows = computed(() => {
    const q = this.conQuery().trim().toLowerCase();
    return this.connectors().filter((c) => (!q || `${c.name} ${c.code} ${c.system} ${c.protocol ?? ''}`.toLowerCase().includes(q)) && (!this.conHealth() || c.health === this.conHealth()));
  });
  protected readonly conEnabled = computed(() => this.connectors().filter((c) => c.enabled).length);
  protected readonly conOptions = signal<{ environments: string[]; authTypes: string[]; systemTypes: string[]; secretsAvailable: boolean }>({ environments: [], authTypes: [], systemTypes: [], secretsAvailable: true });
  /** The connector being changed: 'new', or the system as it was read */
  protected readonly conEditing = signal<ApiSystem | 'new' | null>(null);
  protected readonly conErrors = signal<Record<string, string>>({});
  protected conForm = { ...NEW_SYSTEM };

  private readConnectors(): void {
    this.store.read<ApiConnector[]>('connectors', 'connectors', (rows) => this.connectors.set(rows));
    this.store.read<ReturnType<typeof this.conOptions>>('con-options', 'systems/options', (o) => this.conOptions.set(o));
  }

  protected healthTone(health: string): string {
    return { Healthy: 'green', Degraded: 'amber', Down: 'red' }[health] ?? 'grey';
  }

  protected secretKept(): string {
    const s = this.conEditing();
    return s && s !== 'new' && s.hasSecret ? `Kept (${s.secretHint ?? 'set'}) – type to replace it` : '';
  }

  protected secretLabel(): string {
    return { ApiKey: 'API Key', Basic: 'Password', Bearer: 'Token', OAuth2: 'Client Secret' }[this.conForm.authType] ?? 'Secret';
  }

  protected newConnector(): void {
    this.conForm = { ...NEW_SYSTEM };
    this.conErrors.set({});
    this.conEditing.set('new');
  }

  protected editConnector(c: ApiConnector): void {
    this.store.read<{ system: ApiSystem }>('connector', `systems/${c.id}`, ({ system: s }) => {
      this.conForm = {
        name: s.name, code: s.code, vendor: s.vendor ?? '', systemType: s.systemType ?? 'Other', integrationType: s.integrationType ?? '', connectorVersion: s.connectorVersion ?? '',
        environment: s.environment, baseUrl: s.baseUrl ?? '', healthPath: s.healthPath ?? '', timeoutSeconds: s.timeoutSeconds, authType: s.authType, authUserName: s.authUserName ?? '',
        apiKeyHeader: s.apiKeyHeader ?? '', tokenUrl: s.tokenUrl ?? '', tokenScope: s.tokenScope ?? '', secret: ''
      };
      this.conErrors.set({});
      this.conEditing.set(s);
    });
  }

  protected saveConnector(): void {
    const was = this.conEditing();
    if (!was) return;
    const f = this.conForm;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'Connector name is required';
    if (f.baseUrl.trim() && !/^https?:\/\/[^\s/]+/i.test(f.baseUrl.trim())) errors['url'] = 'Enter an address that starts with https://';
    if (['Basic', 'OAuth2'].includes(f.authType) && !f.authUserName.trim()) errors['user'] = f.authType === 'Basic' ? 'User name is required' : 'Client ID is required';
    if (f.authType === 'OAuth2' && !f.tokenUrl.trim()) errors['token'] = 'Token URL is required';
    if (f.authType !== 'None' && !f.secret && !(was !== 'new' && was.hasSecret)) errors['secret'] = `${this.secretLabel()} is required`;
    this.conErrors.set(errors);
    if (Object.keys(errors).length) return;
    const text = (v: string) => v.trim() || null;
    const body = {
      ...(was === 'new' ? { status: 'Active' } : { description: was.description, category: was.category, contactName: was.contactName, contactEmail: was.contactEmail, status: was.status, direction: was.direction, dataExchanged: was.dataExchanged }),
      code: text(f.code), name: f.name.trim(), vendor: text(f.vendor), systemType: f.systemType, integrationType: f.integrationType.trim(), connectorVersion: f.connectorVersion.trim(), environment: f.environment,
      baseUrl: text(f.baseUrl), healthPath: text(f.healthPath), timeoutSeconds: f.timeoutSeconds || null, authType: f.authType, authUserName: text(f.authUserName), apiKeyHeader: text(f.apiKeyHeader),
      tokenUrl: text(f.tokenUrl), tokenScope: text(f.tokenScope), secret: f.secret || null
    };
    this.store.save(was === 'new' ? this.store.post('systems', body) : this.store.put(`systems/${was.id}`, body), () => {
      this.toast.show(`Connector "${body.name}" ${was === 'new' ? 'added' : 'saved'}`);
      this.conForm = { ...NEW_SYSTEM };
      this.conEditing.set(null);
      this.readConnectors();
    });
  }

  protected testConnector(c: ApiConnector): void {
    this.store.save(this.store.post<{ success: boolean; statusCode: number | null; durationMs: number; error: string | null }>(`systems/${c.id}/check`),
      (r) => this.toast.show(r.success ? `${c.name}: connection OK (${num(r.durationMs)} ms)` : `${c.name}: ${r.error ?? `answered ${r.statusCode}`}`), () => this.readConnectors());
  }

  protected toggleConnector(c: ApiConnector): void {
    this.store.save(this.store.put(`systems/${c.id}/status`, { status: c.enabled ? 'Inactive' : 'Active' }), () => this.toast.show(`${c.name} ${c.enabled ? 'disabled' : 'enabled'}`), () => this.readConnectors());
  }

  protected removeConnector(c: ApiConnector): void {
    if (!this.sure(c.id)) return;
    this.store.save(this.store.remove(`systems/${c.id}`), () => this.toast.show(`${c.name} removed`), () => this.readConnectors());
  }

  // ===== Data Mapping =====
  protected readonly mappings = signal<ApiMappingRow[]>([]);
  protected readonly mapQuery = signal('');
  protected readonly mapSystem = signal('');
  protected readonly mapSystems = computed(() => [...new Map(this.mappings().map((m) => [m.systemId, m.systemName])).entries()].map(([id, name]) => ({ id, name })));
  protected readonly mapRows = computed(() => {
    const q = this.mapQuery().trim().toLowerCase();
    return this.mappings().filter((m) => (!q || `${m.asset360Field ?? ''} ${m.asset360Label ?? ''} ${m.externalField ?? ''} ${m.jobName}`.toLowerCase().includes(q)) && (!this.mapSystem() || m.systemId === this.mapSystem()));
  });
  protected readonly mapFields = signal<ApiMapping['asset360Fields']>([]);
  protected readonly mapErrors = signal<Record<string, string>>({});
  protected mapForm = { ...NO_MAP };

  private readMappings(): void {
    this.store.read<ApiMappingRow[]>('mappings', 'sync/mappings', (rows) => this.mappings.set(rows));
  }

  protected chooseMapJob(id: string): void {
    this.mapForm.job = id;
    this.mapFields.set([]);
    if (id) this.store.read<ApiMapping>('map-fields', `sync/jobs/${id}/mapping`, (v) => this.mapFields.set(v.asset360Fields));
  }

  protected addMapping(): void {
    const f = this.mapForm;
    const open = ['Constant', 'Formula'].includes(f.transform);
    const outbound = this.flows().find((j) => j.id === f.job)?.syncType === 'Outbound';
    const errors: Record<string, string> = {};
    if (!f.job) errors['job'] = 'Choose the sync job';
    if (!f.field.trim() && !(outbound && open)) errors['source'] = 'Asset360 field is required';
    if (!f.external.trim() && (outbound || !open)) errors['target'] = 'External field is required';
    this.mapErrors.set(errors);
    if (Object.keys(errors).length) return;
    const row = { asset360Field: f.field.trim() || null, externalField: f.external.trim() || null, transform: f.transform, value: transformHint(f.transform) ? f.value.trim() || null : null, required: false };
    this.store.save(this.store.post(`sync/jobs/${f.job}/mapping/rows`, row), () => {
      this.toast.show(`Mapping ${row.asset360Field ?? 'value'} ↔ ${row.externalField ?? 'value'} added`);
      this.mapForm = { ...NO_MAP, job: f.job };
      this.readMappings();
    });
  }

  protected removeMapping(m: ApiMappingRow): void {
    if (!this.sure(`${m.jobId}|${m.asset360Field}|${m.externalField}`)) return;
    const params = { ...(m.asset360Field ? { asset360Field: m.asset360Field } : {}), ...(m.externalField ? { externalField: m.externalField } : {}) };
    this.store.save(this.store.remove(`sync/jobs/${m.jobId}/mapping/rows`, params), () => this.toast.show(`Mapping for ${m.asset360Label ?? m.asset360Field ?? m.externalField} removed`), () => this.readMappings());
  }

  // ===== Integration Flows =====
  protected readonly flows = signal<ApiJobRow[]>([]);
  protected readonly options = signal<ApiFormOptions>(NO_OPTIONS);
  protected readonly flowActive = computed(() => this.flows().filter((f) => f.status !== 'Disabled').length);
  protected readonly flowErrors = signal<Record<string, string>>({});
  protected readonly flowAdding = signal(false);
  /** The flow whose mapping and API are open */
  protected readonly setupFor = signal<string | null>(null);
  protected flowForm = { name: '', system: '', object: '', direction: 'Inbound', schedule: 'Hourly' };

  protected readFlows(): void {
    this.store.read<ApiPage<ApiJobRow>>('flows', 'sync/board', (p) => this.flows.set(p.items), { pageSize: 200 });
  }

  private readOptions(): void {
    this.store.read<ApiFormOptions>('flow-options', 'sync/form-options', (o) => this.options.set(o));
  }

  /** After the setup drawer saved */
  protected saved(): void {
    this.readFlows();
    if (this.key() === 'data-mapping') this.readMappings();
  }

  protected runFlow(f: ApiJobRow): void {
    if (!f.ready) { this.toast.show(`${f.name} needs ${f.missing.join(', ')} first`); this.setupFor.set(f.id); return; }
    this.store.save(this.store.post<ApiRun>(`sync/jobs/${f.id}/run`), (r) => this.toast.show(runText(f.name, r)), () => this.readFlows());
  }

  protected toggleFlow(f: ApiJobRow): void {
    const enabled = f.status === 'Disabled';
    this.store.save(this.store.put(`sync/jobs/${f.id}/enabled`, { enabled }), () => this.toast.show(`${f.name} ${enabled ? 'resumed' : 'paused'}`), () => this.readFlows());
  }

  protected addFlow(): void {
    const f = this.flowForm;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'Flow name is required';
    if (!f.system) errors['system'] = 'Choose the system';
    if (!f.object) errors['object'] = 'Choose the data object';
    this.flowErrors.set(errors);
    if (Object.keys(errors).length) return;
    const data = this.options().dataObjects.find((d) => d.name === f.object);
    const body = { name: f.name.trim(), systemId: f.system, direction: f.direction, entity: f.object, recordType: data?.recordType, targetModule: data?.module, schedule: f.schedule, scheduleTimeZone: timeZone(), enabled: true };
    this.store.save(this.store.post<{ id: string }>('sync/jobs', body), (job) => {
      this.toast.show(`Flow "${body.name}" created – now map its fields`);
      this.flowForm = { name: '', system: '', object: '', direction: 'Inbound', schedule: 'Hourly' };
      this.flowAdding.set(false);
      this.setupFor.set(job.id);
      this.readFlows();
    });
  }

  // ===== Message Broker =====
  protected readonly channels = signal<ApiChannel[]>([]);
  protected readonly throughput = computed(() => this.channels().reduce((a, t) => a + t.ratePerMinute, 0));
  protected readonly consumers = computed(() => this.channels().reduce((a, t) => a + t.consumers, 0));
  protected readonly stuck = computed(() => this.channels().filter((t) => t.failed > 0 || t.waiting >= 100).length);
  protected readonly publishable = computed(() => this.channels().filter((t) => t.canPublish));
  protected readonly pubError = signal('');
  protected pubTopic = '';
  protected pubPayload = '';

  private readBroker(): void {
    this.store.read<ApiChannel[]>('broker', 'broker', (rows) => {
      this.channels.set(rows);
      if (!this.publishable().some((c) => c.id === this.pubTopic)) this.pubTopic = this.publishable()[0]?.id ?? '';
    });
  }

  protected publish(): void {
    const text = this.pubPayload.trim();
    let payload: unknown = text;
    if (!text) { this.pubError.set(this.pubTopic === 'alerts' ? 'Write the alert' : 'Payload is required'); return; }
    if (this.pubTopic !== 'alerts') {
      try { payload = JSON.parse(text); } catch { this.pubError.set('Payload must be valid JSON'); return; }
    }
    this.pubError.set('');
    this.work(this.pubTopic, 'publish', { payload });
  }

  protected work(channel: string, action: 'publish' | 'retry' | 'send', body: unknown = {}): void {
    this.store.save(this.store.post<{ message: string }>(`broker/${encodeURIComponent(channel)}/${action}`, body), (r) => {
      this.toast.show(r.message);
      if (action === 'publish') this.pubPayload = '';
    }, () => this.readBroker());
  }

  // ===== Logs & Monitoring =====
  protected readonly logs = signal<ApiLogs>(NO_LOGS);
  protected readonly logQuery = signal('');
  protected readonly logLevel = signal('');
  protected readonly logPage = signal(1);
  protected readonly logPages = computed(() => Math.max(1, Math.ceil(this.logs().total / 50)));
  private readonly logParams = computed(() => ({
    ...rangeParams(this.dateScope), ...(this.logQuery().trim() ? { search: this.logQuery().trim() } : {}), ...(this.logLevel() ? { level: this.logLevel() } : {})
  }));

  protected filterLogs(which: 'query' | 'level', value: string): void {
    (which === 'query' ? this.logQuery : this.logLevel).set(value);
    this.logPage.set(1);
  }

  protected exportLogs(): void {
    this.store.file('logs/export', 'integration-logs.csv', { ...this.logParams(), format: 'csv' });
  }

  protected duration(ms: number | null): string {
    return ms === null ? '—' : ms >= 1000 ? `${num(ms / 1000, 1)} s` : `${ms} ms`;
  }

  // ===== Settings =====
  protected readonly settings = signal<ApiEngineSettings | null>(null);
  protected readonly settingChoices = signal<{ environments: string[]; backoffs: string[] }>({ environments: [], backoffs: [] });
  protected readonly setErrors = signal<Record<string, string>>({});
  protected setForm: ApiEngineSettings | null = null;

  private readSettings(): void {
    this.store.read<{ settings: ApiEngineSettings; environments: string[]; backoffs: string[] }>('settings', 'settings', (s) => {
      this.settings.set(s.settings);
      this.settingChoices.set(s);
      this.resetSettings();
    });
  }

  protected resetSettings(): void {
    const s = this.settings();
    this.setForm = s ? { ...s } : null;
    this.setErrors.set({});
  }

  protected saveSettings(): void {
    const s = this.setForm;
    if (!s) return;
    const errors: Record<string, string> = {};
    if (!(s.timeoutSec >= 1 && s.timeoutSec <= 300)) errors['timeout'] = 'Enter 1–300 seconds';
    if (!(s.retries !== null && s.retries >= 0 && s.retries <= 10)) errors['retries'] = 'Enter 0–10 retries';
    if (!(s.rateLimit >= 1)) errors['rate'] = 'Rate limit is required';
    const email = (s.alertEmail ?? '').trim();
    if (email && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email)) errors['email'] = 'Enter a valid email address';
    this.setErrors.set(errors);
    if (Object.keys(errors).length) return;
    this.store.save(this.store.put<ApiEngineSettings>('settings', { ...s, alertEmail: email }), (saved) => {
      this.settings.set(saved);
      this.resetSettings();
      this.toast.show('Integration settings saved');
    });
  }

  protected countText(): string {
    switch (this.key()) {
      case 'connectors': return `${this.conEnabled()} of ${this.connectors().length} enabled`;
      case 'data-mapping': return plural(this.mappings().length, 'field mapping');
      case 'integration-flows': return `${this.flowActive()} active · ${this.flows().length - this.flowActive()} paused`;
      case 'message-broker': return 'Topics & queues';
      case 'logs': return plural(this.logs().total, 'entry', 'entries');
      default: return this.settings()?.savedAt ? `Saved ${when(this.settings()!.savedAt)}${this.settings()!.savedBy ? ` by ${this.settings()!.savedBy}` : ''}` : 'Defaults – not changed yet';
    }
  }
}
