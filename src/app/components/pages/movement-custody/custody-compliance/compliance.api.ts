import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';

/** ComplianceDashboardResponse (GET /api/custody-compliance): header and KPI cards. */
export interface ComplianceDashboard {
  lastCheckedAt: string | null;
  rulesEnabled: number;
  rulesTotal: number;
  score: number;
  target: number;
  rulesAtTarget: number;
  scoreFormula: string;
  custodyCompliance: number;
  activeCustodyRecords: number;
  unacknowledgedHandovers: number;
  invalidCustodians: number;
  overdueReturns: number;
  openDiscrepancies: number;
  missingEvidence: number;
  missingDualCustody: number;
  confirmationsDue: number;
  locationMismatches: number;
  openViolations: number;
  openBySeverity: Record<string, number>;
}

/** ComplianceRuleResponse: a rule (CR-01…CR-08) with the result of the last check. */
export interface ComplianceRule {
  id: string;
  code: string;
  name: string;
  description: string;
  scope: string;
  sources: string[];
  severity: string;
  enabled: boolean;
  hoursLimit: number | null;
  daysLimit: number | null;
  valueThreshold: number | null;
  exceptionTypes: string[];
  assetsChecked: number;
  violations: number;
  compliance: number;
  atTarget: boolean;
  updatedAt: string | null;
  updatedBy: string | null;
}

/** UpdateComplianceRuleRequest: only the fields given change. */
export interface UpdateComplianceRuleRequest {
  severity?: string | null;
  enabled?: boolean | null;
  hoursLimit?: number | null;
  daysLimit?: number | null;
  valueThreshold?: number | null;
  exceptionTypes?: string[] | null;
  name?: string | null;
  description?: string | null;
}

/** ComplianceViolationResponse. status: Open, Acknowledged or Resolved. */
export interface ComplianceViolation {
  id: string;
  violationNumber: string;
  ruleCode: string;
  ruleName: string;
  severity: string;
  status: string;
  assetId: string;
  assetCode: string | null;
  assetName: string | null;
  custodianId: string | null;
  custodianName: string | null;
  custodianType: string | null;
  department: string | null;
  siteId: string | null;
  siteName: string | null;
  subjectType: string;
  subjectId: string;
  subjectNumber: string | null;
  details: string;
  detectedAt: string;
  lastSeenAt: string;
  ageHours: number;
  age: string;
  acknowledgedBy: string | null;
  acknowledgedAt: string | null;
  resolvedBy: string | null;
  resolvedAt: string | null;
  resolution: string | null;
  autoResolved: boolean;
}

export interface ComplianceRuleRun { code: string; enabled: boolean; assetsChecked: number; violations: number; compliance: number; }
/** ComplianceRunResponse (POST /run). */
export interface ComplianceRun {
  id: string; trigger: string; startedAt: string; finishedAt: string; score: number; target: number;
  opened: number; resolved: number; openTotal: number; rules: ComplianceRuleRun[];
}

export interface DepartmentCompliance { department: string; assets: number; open: number; compliance: number; }
export interface CustodianCompliance {
  rank: number; custodianId: string | null; custodianName: string; custodianType: string | null; department: string | null;
  siteName: string | null; inactive: boolean; assets: number; open: number; compliance: number;
}
export interface ComplianceTrendPoint { month: string; label: string; score: number | null; monthToDate: boolean; }
export interface ComplianceTrend { target: number; points: ComplianceTrendPoint[]; }

export interface ComplianceOptionItem { id: string; name: string; }
/** ComplianceOptionsResponse: lists for the filters. */
export interface ComplianceOptions {
  sites: ComplianceOptionItem[];
  departments: string[];
  rules: ComplianceOptionItem[];
  severities: string[];
  statuses: string[];
  sources: Record<string, string>;
  exportTypes: string[];
  target: number;
}

/** Violation filters. status: "Open + Acknowledged" (default), Open, Acknowledged, Resolved or All. */
export interface ViolationFilter {
  search?: string; status?: string; rule?: string; severity?: string; siteId?: string; department?: string; custodianId?: string;
}

const BASE = `${MC_API}custody-compliance`;
const id = (v: string): string => encodeURIComponent(v);

/** Custody Compliance (/api/custody-compliance): rules, compliance check, violations, breakdowns, trend and export. */
@Injectable({ providedIn: 'root' })
export class CustodyComplianceApi {
  private readonly http = inject(HttpClient);

  dashboard(): Observable<ComplianceDashboard> { return this.http.get<ComplianceDashboard>(BASE, { params: mcParams() }); }
  options(): Observable<ComplianceOptions> { return this.http.get<ComplianceOptions>(`${BASE}/options`, { params: mcParams() }); }
  /** Run Compliance Check: evaluates every enabled rule now. */
  run(): Observable<ComplianceRun> { return this.http.post<ComplianceRun>(`${BASE}/run`, null, { params: mcParams() }); }

  rules(): Observable<ComplianceRule[]> { return this.http.get<ComplianceRule[]>(`${BASE}/rules`, { params: mcParams() }); }
  updateRule(code: string, body: UpdateComplianceRuleRequest): Observable<ComplianceRule> {
    return this.http.put<ComplianceRule>(`${BASE}/rules/${id(code)}`, body, { params: mcParams() });
  }

  violations(filter: ViolationFilter = {}): Observable<ComplianceViolation[]> {
    return this.http.get<ComplianceViolation[]>(`${BASE}/violations`, { params: mcParams({ ...filter }) });
  }
  violation(violationId: string): Observable<ComplianceViolation> { return this.http.get<ComplianceViolation>(`${BASE}/violations/${id(violationId)}`); }
  acknowledge(violationId: string, remarks: string | null): Observable<ComplianceViolation> {
    return this.http.post<ComplianceViolation>(`${BASE}/violations/${id(violationId)}/acknowledge`, { remarks });
  }
  resolve(violationId: string, resolution: string | null): Observable<ComplianceViolation> {
    return this.http.post<ComplianceViolation>(`${BASE}/violations/${id(violationId)}/resolve`, { resolution });
  }

  byDepartment(siteId?: string): Observable<DepartmentCompliance[]> {
    return this.http.get<DepartmentCompliance[]>(`${BASE}/by-department`, { params: mcParams({ siteId }) });
  }
  byCustodian(q: { siteId?: string; department?: string; top?: number } = {}): Observable<CustodianCompliance[]> {
    return this.http.get<CustodianCompliance[]>(`${BASE}/by-custodian`, { params: mcParams(q) });
  }
  trend(months = 6): Observable<ComplianceTrend> { return this.http.get<ComplianceTrend>(`${BASE}/trend`, { params: mcParams({ months }) }); }

  /** CSV of violations (default), rules, departments or custodians; the violation filters apply. */
  export(type: string, filter: ViolationFilter = {}): Observable<HttpResponse<Blob>> {
    return this.http.get(`${BASE}/export`, { params: mcParams({ type, ...filter }), responseType: 'blob', observe: 'response' });
  }
}
