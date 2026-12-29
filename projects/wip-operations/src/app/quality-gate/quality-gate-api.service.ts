import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { DataSource, QualityStatus } from '../shared/wip-reference.data';
import { localIso } from '../shared/wip-api.service';
import { Check, DefectCode, GateCheckInput, GateDef, GateInspection, GateResult, Ncr, ReworkOrder } from './quality-gate.data';

/**
 * Quality Gate & Rework API (WIP service, /api/quality-gates): gates and their checklists, the gate queue
 * (inspections), checklist progress, decisions (a Fail raises an NCR and, for Rework, a rework order),
 * rework steps / re-inspection, first-pass yield by gate and the defect Pareto.
 */

interface OptionsDto {
  gates: { id: string; code: string; name: string; stage: string | null; station: string | null; workCenterCode: string | null }[];
  defectCodes: { id: string; code: string; name: string; category: string | null }[];
  jobs: { id: string; jobOrderNo: string; jobName: string | null }[];
  workCenters: { id: string; code: string; name: string | null }[];
}

interface GateDto {
  id: string;
  gateCode: string;
  gateName: string;
  stage: string | null;
  station: string | null;
  workCenterCode: string | null;
  reworkRoute: string[] | null;
  checks: { parameter: string; spec: string | null; kind: string; min: number | null; max: number | null; unit: string | null; source: string | null; defectCode: string | null }[] | null;
}

interface InspectionRowDto {
  id: string;
  inspectionNo: string;
  gateCode: string;
  jobOrderNo: string | null;
  wipItemNo: string | null;
  product: string | null;
  quantity: number | null;
  uom: string | null;
  inspector: string | null;
  arrivedAt: string | null;
  waitMinutes: number | null;
  result: string;
  qualityStatus: string | null;
  checksDone: number;
  checksTotal: number;
  checksFailed: number;
  ncrNo: string | null;
  decidedAt: string | null;
}

interface CheckDto {
  index: number;
  parameter: string;
  spec: string | null;
  kind: string;
  min: number | null;
  max: number | null;
  unit: string | null;
  source: string | null;
  defectCode: string | null;
  measured: string | null;
  visual: string | null;
}

interface InspectionDetailDto {
  inspection: InspectionRowDto;
  checks: CheckDto[];
  evidence: string[] | null;
  remarks: string | null;
  reworkRoute: string[] | null;
}

interface NcrDto {
  id: string;
  ncrNo: string;
  inspectionNo: string | null;
  wipItemNo: string | null;
  gateCode: string | null;
  defectCode: string;
  severity: string;
  rootCause: string | null;
  disposition: string;
  quantity: number;
  uom: string | null;
  ncrStatus: string;
  raisedAt: string | null;
}

interface ReworkDto {
  id: string;
  reworkNo: string;
  wipItemNo: string | null;
  jobOrderNo: string | null;
  ncrNo: string | null;
  gateCode: string | null;
  reason: string | null;
  steps: string[] | null;
  currentStep: number;
  workCenterCode: string | null;
  status: string;
  reinspection: string | null;
  reworkCount: number;
}

/** GET /api/quality-gates/summary */
export interface QualitySummary {
  pendingInspections: number;
  firstPassYield: number;
  failRate: number;
  fpyTarget: number;
  onHold: number;
  openNcrs: number;
  openRework: number;
  scrapQuantity: number;
}

export interface FpyRow {
  gateCode: string;
  gateName: string;
  stage: string | null;
  inspected: number;
  firstPass: number;
  failed: number;
  fpy: number;
}

export interface ParetoRow {
  code: string;
  name: string;
  count: number;
  cumulativePercent: number;
}

/** Dropdown data for the screen */
export interface QualityOptions {
  defectCodes: DefectCode[];
  jobs: { code: string; name: string }[];
  workCenters: { code: string; name: string }[];
}

/** Inspection in the list with the counts the API calculates (checks are loaded when the drawer opens). */
export type InspectionRow = GateInspection & { uid: string; done: number; total: number; fails: number; waitMin: number };

/** Inspection drawer data from GET /inspections/{id} */
export interface InspectionDetail {
  checks: Check[];
  evidence: string[];
  remarks: string;
  reworkRoute: string[];
}

/** Body of POST /inspections/{id}/decision */
export interface DecisionBody {
  decision: string;
  inspector: string;
  remarks: string;
  checks: Check[];
  evidence: string[];
  ncr: { defectCode: string; severity: string; rootCause: string; disposition: string; quantity: number; workCenterCode: string } | null;
}

/** Rework order with its API id */
export type ReworkRow = ReworkOrder & { uid: string };

/** Add / Edit Gate form values. reworkRoute is comma separated. */
export interface GateForm {
  code: string;
  name: string;
  stage: string;
  station: string;
  workCenter: string;
  reworkRoute: string;
  checks: GateCheckInput[];
}

const SOURCES: DataSource[] = ['FE', 'BE', 'FD', 'CM', 'EXT'];

function toCheck(c: CheckDto): Check {
  const src = (c.source ?? '').toUpperCase() as DataSource;
  return {
    param: c.parameter,
    spec: c.spec ?? '',
    kind: (c.kind ?? '').toLowerCase() === 'visual' ? 'visual' : 'num',
    min: c.min,
    max: c.max,
    unit: c.unit ?? '',
    src: SOURCES.includes(src) ? src : 'FE',
    defect: c.defectCode ?? '',
    measured: c.measured ?? '',
    visual: c.visual === 'Pass' || c.visual === 'Fail' ? c.visual : '',
  };
}

function checkValues(checks: Check[]) {
  return checks.map((c, index) => ({ index, parameter: c.param, measured: c.kind === 'num' ? c.measured : null, visual: c.kind === 'visual' ? c.visual || null : null }));
}

function toRow(d: InspectionRowDto): InspectionRow {
  return {
    uid: d.id,
    id: d.inspectionNo,
    gate: d.gateCode,
    jobCode: d.jobOrderNo ?? '',
    itemId: d.wipItemNo ?? '',
    product: d.product ?? '',
    qty: d.quantity ?? 0,
    uom: d.uom ?? '',
    inspector: d.inspector ?? '',
    arrived: localIso(d.arrivedAt),
    result: d.result as GateResult,
    quality: (d.qualityStatus ?? 'Pending') as QualityStatus,
    remarks: '',
    decidedAt: localIso(d.decidedAt),
    ncr: d.ncrNo ?? '',
    evidence: [],
    checks: [],
    done: d.checksDone,
    total: d.checksTotal,
    fails: d.checksFailed,
    waitMin: Math.round(d.waitMinutes ?? 0),
  };
}

function toNcr(n: NcrDto): Ncr {
  return {
    uid: n.id,
    id: n.ncrNo,
    inspection: n.inspectionNo ?? '',
    itemId: n.wipItemNo ?? '',
    gate: n.gateCode ?? '',
    defect: n.defectCode,
    severity: n.severity as Ncr['severity'],
    rootCause: (n.rootCause ?? 'Machine') as Ncr['rootCause'],
    disposition: n.disposition as Ncr['disposition'],
    qty: n.quantity,
    uom: n.uom ?? '',
    status: n.ncrStatus === 'Closed' ? 'Closed' : 'Open',
    raised: localIso(n.raisedAt),
  };
}

function toRework(r: ReworkDto): ReworkRow {
  return {
    uid: r.id,
    id: r.reworkNo,
    itemId: r.wipItemNo ?? '',
    jobCode: r.jobOrderNo ?? '',
    ncr: r.ncrNo ?? '',
    gate: r.gateCode ?? '',
    reason: r.reason ?? '',
    steps: r.steps ?? [],
    step: r.currentStep,
    workCenter: r.workCenterCode ?? '',
    status: r.status as ReworkOrder['status'],
    reinspect: (r.reinspection ?? 'Pending') as ReworkOrder['reinspect'],
    count: r.reworkCount,
  };
}

@Injectable({ providedIn: 'root' })
export class QualityGateApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/quality-gates`;

  summary(): Observable<QualitySummary> {
    return this.http.get<QualitySummary>(`${this.base}/summary`);
  }

  options(): Observable<QualityOptions> {
    return this.http.get<OptionsDto>(`${this.base}/form-options`).pipe(
      map((o) => ({
        defectCodes: (o.defectCodes ?? []).map((d) => ({ code: d.code, name: d.name, history: 0 })),
        jobs: (o.jobs ?? []).map((j) => ({ code: j.jobOrderNo, name: j.jobName ?? j.jobOrderNo })),
        workCenters: (o.workCenters ?? []).map((w) => ({ code: w.code, name: w.name ?? w.code })),
      })),
    );
  }

  gates(): Observable<GateDef[]> {
    return this.http.get<GateDto[]>(`${this.base}/gates`).pipe(
      map((list) =>
        (list ?? []).map((g) => ({
          uid: g.id,
          code: g.gateCode,
          name: g.gateName,
          stage: g.stage ?? '',
          station: g.station ?? '',
          workCenter: g.workCenterCode ?? '',
          reworkRoute: g.reworkRoute ?? [],
          checklist: (g.checks ?? []).map((c) => ({
            parameter: c.parameter, spec: c.spec ?? '', kind: c.kind === 'Visual' ? 'Visual' : 'Numeric', min: c.min, max: c.max, unit: c.unit ?? '', source: c.source ?? '', defectCode: c.defectCode ?? '',
          }) as GateCheckInput),
        })),
      ),
    );
  }

  fpy(): Observable<FpyRow[]> {
    return this.http.get<{ items: FpyRow[] }>(`${this.base}/fpy`).pipe(map((r) => r.items ?? []));
  }

  pareto(): Observable<ParetoRow[]> {
    return this.http.get<{ items: ParetoRow[] }>(`${this.base}/pareto`).pipe(map((r) => r.items ?? []));
  }

  inspections(): Observable<InspectionRow[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 500);
    return this.http.get<{ items: InspectionRowDto[] }>(`${this.base}/inspections`, { params }).pipe(map((r) => (r.items ?? []).map(toRow)));
  }

  inspection(uid: string): Observable<InspectionDetail> {
    return this.http.get<InspectionDetailDto>(`${this.base}/inspections/${encodeURIComponent(uid)}`).pipe(
      map((d) => ({
        checks: (d.checks ?? []).map(toCheck),
        evidence: d.evidence ?? [],
        remarks: d.remarks ?? '',
        reworkRoute: d.reworkRoute ?? [],
      })),
    );
  }

  saveProgress(uid: string, checks: Check[], evidence: string[], inspector: string): Observable<unknown> {
    return this.http.put(`${this.base}/inspections/${encodeURIComponent(uid)}/progress`, { checks: checkValues(checks), evidence, inspector: inspector || null });
  }

  decide(uid: string, body: DecisionBody): Observable<{ message?: string }> {
    return this.http.post<{ message?: string }>(`${this.base}/inspections/${encodeURIComponent(uid)}/decision`, {
      decision: body.decision,
      inspector: body.inspector,
      remarks: body.remarks || null,
      checks: checkValues(body.checks),
      evidence: body.evidence,
      ncr: body.ncr,
    });
  }

  ncrs(): Observable<Ncr[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 500);
    return this.http.get<{ items: NcrDto[] }>(`${this.base}/ncrs`, { params }).pipe(map((r) => (r.items ?? []).map(toNcr)));
  }

  reworks(): Observable<ReworkRow[]> {
    const params = new HttpParams().set('openOnly', false);
    return this.http.get<{ items: ReworkDto[] }>(`${this.base}/rework-orders`, { params }).pipe(map((r) => (r.items ?? []).map(toRework)));
  }

  advance(uid: string): Observable<{ message?: string }> {
    return this.http.post<{ message?: string }>(`${this.base}/rework-orders/${encodeURIComponent(uid)}/advance`, {});
  }

  reinspect(uid: string, pass: boolean, inspector: string): Observable<{ message?: string }> {
    return this.http.post<{ message?: string }>(`${this.base}/rework-orders/${encodeURIComponent(uid)}/reinspect`, { pass, inspector: inspector || null, remarks: null });
  }

  /** POST /gates (uid empty) or PUT /gates/{id}: SaveQualityGateRequest. The checklist is replaced by what is sent. */
  saveGate(uid: string, g: GateForm): Observable<unknown> {
    const body = {
      gateCode: g.code.trim(),
      gateName: g.name.trim(),
      stage: g.stage.trim() || null,
      station: g.station.trim() || null,
      workCenterCode: g.workCenter || null,
      reworkRoute: g.reworkRoute.split(',').map((s) => s.trim()).filter(Boolean),
      checks: g.checks.map((c) => ({
        parameter: c.parameter.trim(), spec: c.spec.trim() || null, kind: c.kind,
        min: c.kind === 'Numeric' && c.min !== null && String(c.min) !== '' ? Number(c.min) : null,
        max: c.kind === 'Numeric' && c.max !== null && String(c.max) !== '' ? Number(c.max) : null,
        unit: c.unit.trim() || null, source: c.source.trim() || null, defectCode: c.defectCode || null,
      })),
    };
    return uid ? this.http.put(`${this.base}/gates/${encodeURIComponent(uid)}`, body) : this.http.post(`${this.base}/gates`, body);
  }

  /** DELETE /gates/{id}: refused (409) while items wait at the gate. */
  deleteGate(uid: string): Observable<unknown> {
    return this.http.delete(`${this.base}/gates/${encodeURIComponent(uid)}`);
  }

  /** GET /defect-codes: the defect code master, by code. */
  defectCodes(): Observable<DefectCode[]> {
    return this.http
      .get<{ id: string; code: string; name: string; category: string | null }[]>(`${this.base}/defect-codes`)
      .pipe(map((list) => (list ?? []).map((d) => ({ uid: d.id, code: d.code, name: d.name, category: d.category ?? '', history: 0 }))));
  }

  /** POST /defect-codes */
  createDefect(body: { code: string; name: string; category: string }): Observable<unknown> {
    return this.http.post(`${this.base}/defect-codes`, { code: body.code.trim(), name: body.name.trim(), category: body.category.trim() || null });
  }

  /** PUT /defect-codes/{id} */
  updateDefect(uid: string, body: { code: string; name: string; category: string }): Observable<unknown> {
    return this.http.put(`${this.base}/defect-codes/${encodeURIComponent(uid)}`, { code: body.code.trim(), name: body.name.trim(), category: body.category.trim() || null });
  }

  /** DELETE /defect-codes/{id} */
  deleteDefect(uid: string): Observable<unknown> {
    return this.http.delete(`${this.base}/defect-codes/${encodeURIComponent(uid)}`);
  }

  /** POST /ncrs/{id}/close: refused (409) while its rework order is open. */
  closeNcr(uid: string, remarks: string): Observable<unknown> {
    return this.http.post(`${this.base}/ncrs/${encodeURIComponent(uid)}/close`, { remarks: remarks.trim() || null });
  }
}
