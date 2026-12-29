import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, tap } from 'rxjs';
import { environment } from 'shared-ui';
import { CURRENT_USER, LIVE } from '../shared/analytics-common';
import { DATASETS, NEXT_BY_FREQUENCY, RunStats, datasetFields, emptyRunStats, gulfStamp, localStamp } from './data-export-api.data';
import {
  AccessLog, ApiConnection, ConnectionType, Dataset, DatasetField, ExportDraft, ExportJob, ExportStatus, LogResult
} from './data-export-api.model';

/** New-connection form. The secret is only checked for presence and then dropped. */
export interface ConnectionForm {
  name: string;
  type: ConnectionType;
  baseUrl: string;
  auth: string;
  clientId: string;
  secret: string;
}

export const DESTINATION_LABEL: Record<string, string> = { S3: 'S3', 'Secure FTP': 'SFTP', Email: 'Email', API: 'API' };

interface OptionDto {
  value: string;
  /** Why the server cannot do it; null when it can */
  problem: string | null;
}

type JobDto = Omit<ExportJob, 'owner' | 'lastError'> & { owner: string | null; lastError: string | null };
type ConnectionDto = Omit<ApiConnection, 'owner' | 'syncDelayMin'> & { owner: string | null; syncDelayMin: number | null; message: string | null };

/** GET api/data-export/overview */
interface OverviewDto {
  jobs: JobDto[];
  connections: ConnectionDto[];
  logs: AccessLog[];
  stats7: RunStats;
  stats30: RunStats;
  deliveredTb: number;
  security: { apiKeys: number; allowlistedIps: number; roles: number };
  options: { formats: OptionDto[]; deliveries: OptionDto[] };
}

// Api mode: jobs, connections, logs and figures come from api/data-export (the methods under "Api mode").
// Demo mode: they live in memory and start empty; runs and connection tests are simulated.
@Injectable({ providedIn: 'root' })
export class DataExportService {
  readonly datasets: Dataset[] = DATASETS;
  jobs: ExportJob[] = [];
  connections: ApiConnection[] = [];
  logs: AccessLog[] = [];
  stats7 = emptyRunStats();
  stats30 = emptyRunStats();
  /** Data delivered over the last 30 days, in TB */
  deliveredTb = 0;
  /** null until they are loaded */
  apiKeys: number | null = LIVE ? null : 0;
  allowlistedIps: number | null = LIVE ? null : 0;
  roles: number | null = LIVE ? null : 0;
  /** False when the last load failed */
  online = true;

  private seq = 1;
  private logSeq = 1;
  private conSeq = 1;

  // ----- Api mode -----

  private readonly http = inject(HttpClient);
  private readonly url = `${environment.reportAnalyticsApiUrl}api/data-export`;
  private options: OverviewDto['options'] = { formats: [], deliveries: [] };

  /** Loads everything the page shows. */
  load(): Observable<void> {
    return this.http.get<OverviewDto>(`${this.url}/overview`).pipe(
      tap({ error: () => (this.online = false) }),
      map((o) => {
        this.online = true;
        this.jobs = o.jobs.map((j) => this.toJob(j));
        this.connections = o.connections.map((c) => this.toConnection(c));
        this.logs = o.logs.map((l) => ({ ...l, at: gulfStamp(l.at) ?? '', client: /^Mozilla\//.test(l.client) ? 'Web console' : l.client || '—', ip: l.ip || '—' }));
        this.stats7 = o.stats7;
        this.stats30 = o.stats30;
        this.deliveredTb = o.deliveredTb;
        this.apiKeys = o.security.apiKeys;
        this.allowlistedIps = o.security.allowlistedIps;
        this.roles = o.security.roles;
        this.options = o.options;
      })
    );
  }

  /** Row counts of the datasets; their fields are the same in both modes. */
  loadDatasets(): Observable<void> {
    return this.http.get<{ datasets: { id: string; rows: number; refreshed: string }[] }>(`${this.url}/datasets`).pipe(
      map(({ datasets }) => {
        for (const d of datasets) {
          const own = this.dataset(d.id);
          if (own) [own.rows, own.refreshed] = [d.rows, gulfStamp(d.refreshed)];
        }
      })
    );
  }

  private toJob(j: JobDto): ExportJob {
    return {
      ...j, module: this.dataset(j.datasetId)?.modules[0] ?? j.module, owner: j.owner ?? '—', lastRun: gulfStamp(j.lastRun), nextRun: gulfStamp(j.nextRun),
      lastError: j.lastError ?? undefined
    };
  }

  private toConnection(c: ConnectionDto): ApiConnection {
    return { ...c, status: c.lastTested ? c.status : 'Not tested', lastTested: gulfStamp(c.lastTested), owner: c.owner ?? '—', syncDelayMin: c.syncDelayMin ?? 0 };
  }

  /** Why the server cannot write this format or deliver this way; '' when it can. */
  problem(kind: 'formats' | 'deliveries', value: string): string {
    return this.options[kind].find((o) => o.value === value)?.problem ?? '';
  }

  storeJob(d: ExportDraft, saveAsDraft: boolean): Observable<ExportJob> {
    const body = {
      name: d.name.trim(), datasetId: d.datasetId, format: d.format, fields: d.fields, filters: d.filters, delivery: d.delivery, target: d.target.trim(),
      frequency: d.frequency, time: d.time, encrypted: d.encrypted, saveAsDraft
    };
    return this.toJobs(d.id ? this.http.put<JobDto>(`${this.url}/jobs/${d.id}`, body) : this.http.post<JobDto>(`${this.url}/jobs`, body));
  }

  /** Runs, pauses or resumes a job; a run answers when it is delivered or has failed. */
  jobAction(job: ExportJob, action: 'run' | 'pause' | 'resume'): Observable<ExportJob> {
    return this.toJobs(this.http.post<JobDto>(`${this.url}/jobs/${job.id}/${action}`, null));
  }

  removeJob(job: ExportJob): Observable<unknown> {
    return this.http.delete(`${this.url}/jobs/${job.id}`).pipe(tap(() => (this.jobs = this.jobs.filter((j) => j.id !== job.id))));
  }

  /** Keeps the list in step with the job the server answered with. */
  private toJobs(call: Observable<JobDto>): Observable<ExportJob> {
    return call.pipe(
      map((dto) => {
        const job = this.toJob(dto);
        this.jobs = this.jobs.some((j) => j.id === job.id) ? this.jobs.map((j) => (j.id === job.id ? job : j)) : [job, ...this.jobs];
        return job;
      })
    );
  }

  /** The secret is never sent: the service has no use for one and stores none. */
  storeConnection(form: ConnectionForm): Observable<ApiConnection> {
    return this.http
      .post<ConnectionDto>(`${this.url}/connections`, { name: form.name.trim(), type: form.type, baseUrl: form.baseUrl.trim().replace(/\/+$/, ''), auth: form.auth })
      .pipe(
        map((dto) => this.toConnection(dto)),
        tap((c) => (this.connections = [...this.connections, c]))
      );
  }

  /** Tests a connection; the result carries the server's message. */
  testStored(con: ApiConnection): Observable<{ connection: ApiConnection; message: string }> {
    return this.http.post<ConnectionDto>(`${this.url}/connections/${con.id}/test`, null).pipe(
      map((dto) => {
        const connection = this.toConnection(dto);
        this.connections = this.connections.map((c) => (c.id === connection.id ? connection : c));
        return { connection, message: dto.message ?? '' };
      })
    );
  }

  removeConnection(con: ApiConnection): Observable<unknown> {
    return this.http.delete(`${this.url}/connections/${con.id}`).pipe(tap(() => (this.connections = this.connections.filter((c) => c.id !== con.id))));
  }

  /** The first rows of a dataset (at most 25), in the column order of sample(). */
  previewRows(datasetId: string, fields: string[] | null, filters: ExportDraft['filters'] = []): Observable<(string | number)[][]> {
    const columns = this.sample(datasetId, fields).header;
    const cell = (v: string | number | null | undefined) =>
      typeof v === 'string' && /^\d{4}-\d{2}-\d{2}T/.test(v) ? (gulfStamp(v) ?? '').slice(0, 10) : (v ?? '');
    return this.http
      .post<{ rows: Record<string, string | number | null>[] }>(`${this.url}/datasets/preview`, { datasetId, fields: fields ?? [], filters })
      .pipe(map((r) => r.rows.map((row) => columns.map((name) => cell(row[name])))));
  }

  dataset(id: string): Dataset | undefined {
    return this.datasets.find((d) => d.id === id);
  }

  fields(datasetId: string): DatasetField[] {
    const ds = this.dataset(datasetId);
    return ds ? datasetFields(ds) : [];
  }

  nameTaken(name: string, exceptId: string | null): boolean {
    const n = name.trim().toLowerCase();
    return this.jobs.some((j) => j.id !== exceptId && j.name.toLowerCase() === n);
  }

  connectionNameTaken(name: string): boolean {
    const n = name.trim().toLowerCase();
    return this.connections.some((c) => c.name.toLowerCase() === n);
  }

  log(action: string, resource: string, client: string, result: LogResult = 'Success'): void {
    this.logs.unshift({
      id: `LOG-${this.logSeq++}`,
      at: localStamp(new Date()),
      actor: CURRENT_USER.name,
      action,
      resource,
      client,
      ip: '—',
      result
    });
  }

  // ----- Export jobs -----

  /** Creates or updates a job from the Export Builder. */
  saveJob(draft: ExportDraft, status: ExportStatus): ExportJob {
    const ds = this.dataset(draft.datasetId) ?? this.datasets[0];
    const destination = draft.delivery === 'API' ? draft.target : DESTINATION_LABEL[draft.delivery];
    const values = {
      name: draft.name.trim(),
      module: ds.modules[0],
      datasetId: ds.id,
      format: draft.format,
      delivery: draft.delivery,
      target: draft.target.trim(),
      destination,
      frequency: draft.frequency,
      time: draft.frequency === 'Real-time' ? 'Continuous' : draft.time,
      fields: draft.fields.slice(),
      filters: draft.filters.map((x) => ({ ...x })),
      encrypted: draft.encrypted
    };
    const existing = draft.id ? this.jobs.find((j) => j.id === draft.id) : undefined;
    if (existing) {
      Object.assign(existing, values);
      if (existing.status === 'Draft' || status === 'Draft') existing.status = status;
      existing.nextRun = this.nextRun(existing);
      this.log('Export updated', existing.name, 'Web console');
      return existing;
    }
    const job: ExportJob = {
      id: `EXP-${this.seq++}`,
      ...values,
      lastRun: null,
      nextRun: null,
      status,
      owner: CURRENT_USER.name,
      sizeGb: Number((((ds.sizeGb ?? 0) * draft.fields.length) / Math.max(1, this.fields(ds.id).length)).toFixed(2))
    };
    job.nextRun = this.nextRun(job);
    this.jobs.unshift(job);
    this.log(status === 'Draft' ? 'Export draft saved' : 'Export created', job.name, 'Web console');
    return job;
  }

  startRun(job: ExportJob): void {
    job.status = 'Running';
    job.lastError = undefined;
    this.log('Export run started', job.name, 'Web console');
  }

  /** Settles a simulated run. Jobs whose target connection is down fail. */
  finishRun(job: ExportJob): void {
    const con = this.connections.find((c) => c.name === job.target);
    const ok = !con || con.status !== 'Disconnected';
    job.lastRun = localStamp(new Date());
    job.nextRun = this.nextRun(job);
    const last = this.stats7.success.length - 1;
    const last30 = this.stats30.success.length - 1;
    const bump = (arr: number[], i: number) => {
      if (i >= 0) arr[i]++;
    };
    if (ok) {
      job.status = job.frequency === 'Real-time' ? 'Scheduled' : 'Success';
      bump(this.stats7.success, last);
      bump(this.stats30.success, last30);
      this.deliveredTb = Number((this.deliveredTb + job.sizeGb / 1000).toFixed(3));
      this.log('Export delivered', job.name, job.destination);
    } else {
      job.status = 'Failed';
      job.lastError = `${con?.name} is disconnected. Test the connection and retry.`;
      bump(this.stats7.failed, last);
      bump(this.stats30.failed, last30);
      this.log('Export failed', job.name, job.destination, 'Failed');
    }
  }

  pause(job: ExportJob): void {
    job.status = 'Paused';
    job.nextRun = null;
    this.log('Export paused', job.name, 'Web console');
  }

  resume(job: ExportJob): void {
    job.status = 'Scheduled';
    job.lastError = undefined;
    job.nextRun = this.nextRun(job);
    this.log('Export resumed', job.name, 'Web console');
  }

  deleteJob(job: ExportJob): void {
    this.jobs = this.jobs.filter((j) => j.id !== job.id);
    this.log('Export deleted', job.name, 'Web console');
  }

  private nextRun(job: ExportJob): string | null {
    const step = NEXT_BY_FREQUENCY[job.frequency];
    if (step <= 0 || job.status === 'Paused' || job.status === 'Draft') return null;
    return localStamp(new Date(Date.now() + step));
  }

  /** Header + sample rows for a dataset (optionally limited to some fields). Rows are empty until the API supplies data. */
  sample(datasetId: string, fieldNames: string[] | null, _rows = 12): { header: string[]; rows: (string | number)[][] } {
    let fields = this.fields(datasetId);
    if (fieldNames && fieldNames.length) fields = fields.filter((x) => fieldNames.includes(x.name));
    return { header: fields.map((x) => x.name), rows: [] };
  }

  // ----- Connections -----

  addConnection(form: ConnectionForm): ApiConnection {
    // The secret is not stored: in production it goes straight to the secrets vault (Administration > Integration & API)
    const con: ApiConnection = {
      id: `CON-${String(this.conSeq++).padStart(2, '0')}`,
      name: form.name.trim(),
      type: form.type,
      baseUrl: form.baseUrl.trim().replace(/\/+$/, ''),
      auth: form.auth,
      status: 'Connected',
      uptime: 100,
      lastTested: localStamp(new Date()),
      secretStored: form.secret.length > 0,
      certExpiresInDays: 365,
      syncDelayMin: 0,
      owner: CURRENT_USER.name
    };
    this.connections.push(con);
    this.log('API connection added', con.name, con.type);
    return con;
  }

  deleteConnection(con: ApiConnection): void {
    this.connections = this.connections.filter((c) => c.id !== con.id);
    this.log('API connection removed', con.name, con.type);
  }

  startTest(con: ApiConnection): void {
    con.status = 'Testing';
  }

  /** Simulated test result: a connection recovers, but an expiring certificate keeps it in Warning. */
  finishTest(con: ApiConnection): string {
    con.lastTested = localStamp(new Date());
    con.syncDelayMin = 0;
    if (con.certExpiresInDays !== null && con.certExpiresInDays <= 30) {
      con.status = 'Warning';
      this.log('Connection test', con.name, con.name);
      return `${con.name} responded, but its certificate expires in ${con.certExpiresInDays} days.`;
    }
    const uptime = con.uptime ?? 100;
    const wasDown = uptime < 90;
    con.status = 'Connected';
    con.uptime = wasDown ? 95.0 : Math.min(99.9, Number((uptime + 0.1).toFixed(1)));
    this.log('Connection test', con.name, con.name);
    return wasDown ? `${con.name} is reachable again.` : `${con.name} connection is healthy.`;
  }

  rotateCertificate(con: ApiConnection): void {
    con.certExpiresInDays = 365;
    if (con.status === 'Warning') con.status = 'Connected';
    this.log('Certificate rotated', con.name, con.name);
  }

  // ----- Headline figures -----

  get activeExports(): number {
    return this.jobs.filter((j) => j.status !== 'Paused' && j.status !== 'Draft').length;
  }

  get scheduledJobs(): number {
    return this.jobs.filter((j) => j.frequency !== 'On demand' && j.status !== 'Paused' && j.status !== 'Draft').length;
  }

  /** Share of successful runs over the last 30 days; null when there are no runs */
  get successRate(): number | null {
    let ok = 0;
    let all = 0;
    this.stats30.success.forEach((v, i) => {
      ok += v;
      all += v + this.stats30.failed[i];
    });
    return all ? (ok / all) * 100 : null;
  }
}
