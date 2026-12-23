import { Component, Injectable, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, isMockMode } from 'shared-ui';
import {
  ChartNoAxesColumnIncreasing, Download, Layers, Link, LucideAngularModule, Pause, Play, Plus, Search, Send, Settings, Trash2, Waypoints, Workflow, Zap
} from 'lucide-angular';
import { MkCard, Toast, downloadCsv, nextId, num } from '../../kit';
import { IeSectionKey, randomInt, stampNow } from './integration-common';
import { IeSectionLive } from './integration-live';
import {
  CONNECTORS, CONNECTOR_TYPES, Connector, ConnectorType, DEFAULT_SETTINGS, EngineSettings, FLOWS, FLOW_TRIGGERS, FieldMapping, FlowTrigger,
  IntegrationFlow, LOGS, LogEntry, LogLevel, MAPPINGS, TOPICS, TRANSFORMATIONS, Transformation
} from './integration-sections.data';

/** Copies of the sample rows; none with a server */
const sample = <T extends object>(rows: T[]): T[] => (isMockMode() ? rows.map((r) => ({ ...r })) : []);

/** Engine-wide state shared by all Integration Engine pages, so in-page tabs keep their edits when moving between pages. */
@Injectable({ providedIn: 'root' })
export class IntegrationStore {
  readonly connectors = signal<Connector[]>(sample(CONNECTORS));
  readonly mappings = signal<FieldMapping[]>(sample(MAPPINGS));
  readonly flows = signal<IntegrationFlow[]>(sample(FLOWS));
  readonly topics = signal(sample(TOPICS));
  readonly logs = signal<LogEntry[]>(LOGS.map((l) => ({ ...l })));
  readonly settings = signal<EngineSettings>({ ...DEFAULT_SETTINGS });

  /** Adds an entry to the top of Logs & Monitoring */
  log(level: LogLevel, source: string, message: string, ms = 0): void {
    this.logs.update((list) => [{ time: stampNow(), level, source, message, ms }, ...list]);
  }
}

const SECTION_TITLES: Record<IeSectionKey, string> = {
  connectors: 'Connectors',
  'data-mapping': 'Data Mapping',
  'integration-flows': 'Integration Flows',
  'message-broker': 'Message Broker',
  logs: 'Logs & Monitoring',
  settings: 'Settings'
};

/** Content of the engine tabs that are not menu pages (shown in place of the page body). */
@Component({
  selector: 'ie-section',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCard, IeSectionLive],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './integration-common.css', './integration-sections.css'],
  templateUrl: './integration-sections.html'
})
export class IeSection {
  readonly key = input.required<IeSectionKey>();
  /** With a server the tabs show its data (IeSectionLive) */
  protected readonly api = !isMockMode();
  protected readonly store = inject(IntegrationStore);
  private readonly toast = inject(Toast);
  /** Date range chosen in the header (logs, by log time) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly Search = Search;
  protected readonly Plus = Plus;
  protected readonly Trash2 = Trash2;
  protected readonly Play = Play;
  protected readonly Pause = Pause;
  protected readonly Zap = Zap;
  protected readonly Send = Send;
  protected readonly Download = Download;
  protected readonly num = num;
  protected readonly connectorTypes = CONNECTOR_TYPES;
  protected readonly transformations = TRANSFORMATIONS;
  protected readonly triggers = FLOW_TRIGGERS;

  protected readonly title = computed(() => SECTION_TITLES[this.key()]);
  protected readonly icon = computed(() => {
    const map = { connectors: Link, 'data-mapping': Waypoints, 'integration-flows': Workflow, 'message-broker': Layers, logs: ChartNoAxesColumnIncreasing, settings: Settings };
    return map[this.key()];
  });

  // ===== Connectors =====
  protected readonly conQuery = signal('');
  protected readonly conHealth = signal('');
  protected readonly conRows = computed(() => {
    const q = this.conQuery().trim().toLowerCase();
    return this.store.connectors().filter((c) =>
      (!q || `${c.name} ${c.system} ${c.type}`.toLowerCase().includes(q)) && (!this.conHealth() || c.health === this.conHealth()));
  });
  protected readonly conEnabled = computed(() => this.store.connectors().filter((c) => c.enabled).length);
  protected conForm = { name: '', system: '', type: 'REST' as ConnectorType };
  protected readonly conErrors = signal<Record<string, string>>({});
  protected readonly conAdding = signal(false);

  protected addConnector(): void {
    const errors: Record<string, string> = {};
    if (!this.conForm.name.trim()) errors['name'] = 'Connector name is required';
    if (!this.conForm.system.trim()) errors['system'] = 'Target system is required';
    this.conErrors.set(errors);
    if (Object.keys(errors).length) return;
    const id = nextId(this.store.connectors().map((c) => c.id), 'CON-', 3);
    this.store.connectors.update((list) => [
      { id, name: this.conForm.name.trim(), system: this.conForm.system.trim(), type: this.conForm.type, version: '1.0.0', health: 'Healthy', enabled: true, lastCheck: stampNow() },
      ...list
    ]);
    this.toast.show(`Connector "${this.conForm.name.trim()}" added`);
    this.cancelConnector();
  }

  protected cancelConnector(): void {
    this.conForm = { name: '', system: '', type: 'REST' };
    this.conErrors.set({});
    this.conAdding.set(false);
  }

  protected testConnector(c: Connector): void {
    const ms = randomInt(90, 420);
    const ok = c.enabled;
    this.store.connectors.update((list) => list.map((x) => (x.id === c.id ? { ...x, lastCheck: stampNow(), health: ok ? 'Healthy' : x.health } : x)));
    this.store.log(ok ? 'INFO' : 'ERROR', c.name, ok ? 'Connection test passed' : 'Connection test failed: connector disabled', ms);
    this.toast.show(ok ? `${c.name}: connection OK (${ms} ms)` : `${c.name} is disabled — enable it to test`);
  }

  protected toggleConnector(c: Connector): void {
    this.store.connectors.update((list) => list.map((x) => (x.id === c.id ? { ...x, enabled: !x.enabled } : x)));
    this.toast.show(`${c.name} ${c.enabled ? 'disabled' : 'enabled'}`);
  }

  protected removeConnector(c: Connector): void {
    this.store.connectors.update((list) => list.filter((x) => x.id !== c.id));
    this.toast.show(`${c.name} removed`);
  }

  // ===== Data Mapping =====
  protected readonly mapQuery = signal('');
  protected readonly mapSystem = signal('');
  protected readonly mapSystems = computed(() => [...new Set(this.store.mappings().map((m) => m.system))]);
  protected readonly mapRows = computed(() => {
    const q = this.mapQuery().trim().toLowerCase();
    return this.store.mappings().filter((m) =>
      (!q || `${m.source} ${m.target}`.toLowerCase().includes(q)) && (!this.mapSystem() || m.system === this.mapSystem()));
  });
  protected mapForm = { source: '', target: '', system: 'SAP S/4HANA', transformation: 'Direct' as Transformation };
  protected readonly mapErrors = signal<Record<string, string>>({});

  protected addMapping(): void {
    const errors: Record<string, string> = {};
    if (!this.mapForm.source.trim()) errors['source'] = 'Asset360 field is required';
    if (!this.mapForm.target.trim()) errors['target'] = 'External field is required';
    this.mapErrors.set(errors);
    if (Object.keys(errors).length) return;
    const id = nextId(this.store.mappings().map((m) => m.id), 'MAP-', 3);
    this.store.mappings.update((list) => [...list, { id, ...this.mapForm, source: this.mapForm.source.trim(), target: this.mapForm.target.trim().toUpperCase() }]);
    this.toast.show(`Mapping ${this.mapForm.source.trim()} ↔ ${this.mapForm.target.trim().toUpperCase()} added`);
    this.mapForm = { source: '', target: '', system: this.mapForm.system, transformation: 'Direct' };
  }

  protected removeMapping(m: FieldMapping): void {
    this.store.mappings.update((list) => list.filter((x) => x.id !== m.id));
    this.toast.show(`Mapping for ${m.source} removed`);
  }

  protected exportMappings(): void {
    downloadCsv('field-mappings', ['Asset360 Field', 'External Field', 'System', 'Transformation'],
      this.mapRows().map((m) => [m.source, m.target, m.system, m.transformation]));
  }

  // ===== Integration Flows =====
  protected readonly flowActive = computed(() => this.store.flows().filter((f) => f.status === 'Active').length);
  protected flowForm = { name: '', system: '', trigger: 'Scheduled' as FlowTrigger };
  protected readonly flowErrors = signal<Record<string, string>>({});
  protected readonly flowAdding = signal(false);

  protected runFlow(f: IntegrationFlow): void {
    if (f.status === 'Paused') {
      this.toast.show(`${f.name} is paused — resume it first`);
      return;
    }
    const records = randomInt(200, 9000);
    this.store.flows.update((list) => list.map((x) => (x.id === f.id ? { ...x, lastRun: stampNow() } : x)));
    this.store.log('INFO', f.name, `Manual run completed: ${num(records)} records`, randomInt(20_000, 180_000));
    this.toast.show(`${f.name} ran successfully (${num(records)} records)`);
  }

  protected toggleFlow(f: IntegrationFlow): void {
    const status = f.status === 'Active' ? 'Paused' : 'Active';
    this.store.flows.update((list) => list.map((x) => (x.id === f.id ? { ...x, status } : x)));
    this.toast.show(`${f.name} ${status === 'Active' ? 'resumed' : 'paused'}`);
  }

  protected addFlow(): void {
    const errors: Record<string, string> = {};
    if (!this.flowForm.name.trim()) errors['name'] = 'Flow name is required';
    if (!this.flowForm.system.trim()) errors['system'] = 'System is required';
    this.flowErrors.set(errors);
    if (Object.keys(errors).length) return;
    const id = nextId(this.store.flows().map((f) => f.id), 'FLW-', 3);
    this.store.flows.update((list) => [{ id, name: this.flowForm.name.trim(), system: this.flowForm.system.trim(), trigger: this.flowForm.trigger, steps: 3, status: 'Active', lastRun: '—' }, ...list]);
    this.toast.show(`Flow "${this.flowForm.name.trim()}" created`);
    this.flowForm = { name: '', system: '', trigger: 'Scheduled' };
    this.flowAdding.set(false);
  }

  // ===== Message Broker =====
  protected readonly throughput = computed(() => this.store.topics().reduce((a, t) => a + t.ratePerMin, 0));
  protected readonly consumers = computed(() => this.store.topics().reduce((a, t) => a + t.consumers, 0));
  protected readonly lagging = computed(() => this.store.topics().filter((t) => t.lag >= 100).length);
  protected pubTopic = TOPICS[0]?.name ?? '';
  protected pubPayload = '{\n  "event": "asset.updated",\n  "assetId": "AS-10045"\n}';
  protected readonly pubError = signal('');

  protected publish(): void {
    if (!this.pubPayload.trim()) {
      this.pubError.set('Payload is required');
      return;
    }
    try {
      JSON.parse(this.pubPayload);
    } catch {
      this.pubError.set('Payload must be valid JSON');
      return;
    }
    this.pubError.set('');
    this.store.topics.update((list) => list.map((t) => (t.name === this.pubTopic ? { ...t, published: t.published + 1 } : t)));
    this.store.log('INFO', this.pubTopic, 'Test message published', randomInt(2, 25));
    this.toast.show(`Test message published to ${this.pubTopic}`);
  }

  protected drain(name: string): void {
    this.store.topics.update((list) => list.map((t) => (t.name === name ? { ...t, lag: 0 } : t)));
    this.toast.show(`Consumers caught up on ${name}`);
  }

  // ===== Logs & Monitoring =====
  protected readonly logQuery = signal('');
  protected readonly logLevel = signal<LogLevel | ''>('');
  /** Logs written in the header date range */
  protected readonly scopedLogs = computed(() => this.dateScope.filter(this.store.logs(), (l) => l.time));
  protected readonly logRows = computed(() => {
    const q = this.logQuery().trim().toLowerCase();
    return this.scopedLogs().filter((l) =>
      (!q || `${l.source} ${l.message}`.toLowerCase().includes(q)) && (!this.logLevel() || l.level === this.logLevel()));
  });
  protected readonly logCount = (level: LogLevel) => this.scopedLogs().filter((l) => l.level === level).length;

  protected exportLogs(): void {
    downloadCsv('integration-logs', ['Time', 'Level', 'Source', 'Message', 'Duration (ms)'],
      this.logRows().map((l) => [l.time, l.level, l.source, l.message, l.ms]));
  }

  protected duration(ms: number): string {
    if (!ms) return '—';
    return ms >= 1000 ? `${num(ms / 1000, 1)} s` : `${ms} ms`;
  }

  // ===== Settings =====
  protected setForm: EngineSettings = { ...this.store.settings() };
  protected readonly setErrors = signal<Record<string, string>>({});

  protected saveSettings(): void {
    const s = this.setForm;
    const errors: Record<string, string> = {};
    if (!(s.timeoutSec >= 1 && s.timeoutSec <= 300)) errors['timeout'] = 'Enter 1–300 seconds';
    if (!(s.retries >= 0 && s.retries <= 10)) errors['retries'] = 'Enter 0–10 retries';
    if (!(s.rateLimit >= 1)) errors['rate'] = 'Rate limit is required';
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(s.alertEmail.trim())) errors['email'] = 'Enter a valid email address';
    this.setErrors.set(errors);
    if (Object.keys(errors).length) return;
    this.store.settings.set({ ...s, alertEmail: s.alertEmail.trim() });
    this.toast.show('Integration settings saved');
  }

  protected resetSettings(): void {
    this.setForm = { ...this.store.settings() };
    this.setErrors.set({});
  }
}
