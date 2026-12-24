import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { BomLine, MatCategory } from './material-requirements.data';

/** Material Requirements / BOM API of the WIP service (port 5440): /api/material-requirements. */

/** BomRow (camelCase JSON): the line with required qty, shortage and status worked out by the API. */
interface BomRowDto {
  id: string;
  level: number;
  parentLineId: string | null;
  hasChildren: boolean;
  materialCode: string;
  description: string | null;
  uom: string | null;
  category: string | null;
  qtyPerUnit: number;
  scrapPercent: number;
  required: number;
  onHand: number;
  reserved: number;
  issued: number;
  consumed: number;
  shortage: number;
  coverPercent: number;
  status: string;
  warehouse: string | null;
  bin: string | null;
  stage: string | null;
  alternateCode: string | null;
  alternateDescription: string | null;
  alternateNote: string | null;
  alternateOnHand: number;
  substitutedFrom: string | null;
  purchaseOrder: string | null;
  purchaseOrderEta: string | null;
  supplier: string | null;
  purchaseRequisition: string | null;
  issueRequestNo: string | null;
}

export type BomStatus = 'Fully Available' | 'Partial' | 'Shortage' | 'Issued';

/** A BOM line plus the API's figures. */
export interface BomRowData {
  l: BomLine;
  required: number;
  shortage: number;
  status: BomStatus;
  hasChildren: boolean;
  coverPct: number;
  alternate: { code: string; description: string; onHand: number; note: string } | null;
}

export interface MrJob {
  id: string;
  code: string;
  name: string;
  product: string;
  plannedQty: number;
  uom: string;
  status: string;
  workCenterId: string;
  plannedStart: string;
  templateCode: string;
  templateName: string;
  lines: number;
  shortages: number;
  issuedPct: number;
}

export interface MrKpis {
  jobs: number;
  lines: number;
  shortages: number;
  reservedPct: number;
  issuedPct: number;
  awaiting: number;
}

export interface MrStage {
  stage: string;
  station: string;
  start: string;
  lineIds: string[];
}

export interface MrJobBom {
  jobId: string;
  jobCode: string;
  scheduledStart: string;
  bomRev: string;
  rows: BomRowData[];
  stages: MrStage[];
}

export interface MrShortage {
  row: BomRowData;
  jobId: string;
  jobCode: string;
  needBy: string;
  /** Minutes the expected receipt delays the stage; -1 when no receipt is expected. */
  impactMin: number;
}

export interface MrOptions {
  workCenters: { id: string; code: string; name: string }[];
  categories: string[];
}

export interface MirInput {
  jobOrderId: string;
  stage: string;
  deliverTo: string;
  /** Local yyyy-MM-ddTHH:mm */
  neededBy: string;
  priority: string;
  remarks: string;
  lines: { bomLineId: string; quantity: number }[];
}

const pad = (n: number) => String(n).padStart(2, '0');
/** UTC ISO from the API → local yyyy-MM-ddTHH:mm as the screen keeps it. */
function local(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return '';
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

function toRow(r: BomRowDto, jobCode: string): BomRowData {
  const l: BomLine = {
    id: r.id,
    jobCode,
    level: r.level,
    parent: r.parentLineId ?? '',
    code: r.materialCode,
    description: r.description ?? '',
    uom: r.uom ?? '',
    category: (r.category ?? 'Raw Material') as MatCategory,
    qtyPerUnit: r.qtyPerUnit,
    scrapPct: r.scrapPercent,
    onHand: r.onHand,
    reserved: r.reserved,
    issued: r.issued,
    consumed: r.consumed,
    warehouse: r.warehouse ?? '',
    bin: r.bin ?? '',
    alternate: r.alternateCode ?? '',
    stage: r.stage ?? '',
    po: r.purchaseOrder ?? '',
    poEta: local(r.purchaseOrderEta),
    supplier: r.supplier ?? '',
    pr: r.purchaseRequisition ?? '',
    mir: r.issueRequestNo ?? '',
    substitutedFrom: r.substitutedFrom ?? '',
  };
  return {
    l,
    required: r.required,
    shortage: r.shortage,
    status: r.status as BomStatus,
    hasChildren: r.hasChildren,
    coverPct: r.coverPercent,
    alternate: r.alternateCode
      ? { code: r.alternateCode, description: r.alternateDescription ?? '', onHand: r.alternateOnHand ?? 0, note: r.alternateNote ?? '' }
      : null,
  };
}

function toKpis(k: Record<string, number> | null | undefined): MrKpis {
  return {
    jobs: k?.['jobs'] ?? 0,
    lines: k?.['lines'] ?? 0,
    shortages: k?.['shortages'] ?? 0,
    reservedPct: k?.['reservedPercent'] ?? 0,
    issuedPct: k?.['issuedPercent'] ?? 0,
    awaiting: k?.['awaitingIssue'] ?? 0,
  };
}

type Message = { message?: string; result?: { message?: string } };
const messageOf = (r: Message, fallback: string) => r?.result?.message ?? r?.message ?? fallback;

@Injectable({ providedIn: 'root' })
export class MaterialRequirementsApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/material-requirements`;

  options(): Observable<MrOptions> {
    return this.http
      .get<{ workCenters?: MrOptions['workCenters']; categories?: string[] }>(`${this.url}/form-options`)
      .pipe(map((o) => ({ workCenters: o.workCenters ?? [], categories: o.categories ?? [] })));
  }

  /** Jobs with a BOM (optionally in one work center) and the KPI cards for that scope. */
  jobs(workCenter: string): Observable<{ jobs: MrJob[]; kpis: MrKpis }> {
    let params = new HttpParams();
    if (workCenter) params = params.set('workCenter', workCenter);
    return this.http.get<{ items: any[]; kpis: Record<string, number> }>(`${this.url}/jobs`, { params }).pipe(
      map((r) => ({
        kpis: toKpis(r.kpis),
        jobs: (r.items ?? []).map((j) => ({
          id: j.id,
          code: j.jobOrderNo ?? j.id,
          name: j.jobName ?? '',
          product: j.product ?? '',
          plannedQty: j.plannedQuantity ?? 0,
          uom: j.uom ?? '',
          status: j.status ?? '',
          workCenterId: j.workCenterId ?? '',
          plannedStart: local(j.plannedStart),
          templateCode: j.templateCode ?? '',
          templateName: j.templateName ?? '',
          lines: j.lines ?? 0,
          shortages: j.shortages ?? 0,
          issuedPct: j.issuedPercent ?? 0,
        })),
      })),
    );
  }

  /** One job's BOM (created from the Job Master materials the first time), stage needs included. */
  jobBom(jobId: string): Observable<MrJobBom> {
    return this.http.get<any>(`${this.url}/jobs/${encodeURIComponent(jobId)}`).pipe(
      map((r) => {
        const code = r.job?.jobOrderNo ?? jobId;
        return {
          jobId: r.job?.id ?? jobId,
          jobCode: code,
          scheduledStart: local(r.job?.scheduledStart),
          bomRev: r.job?.bomRevision ?? '–',
          rows: ((r.lines ?? []) as BomRowDto[]).map((x) => toRow(x, code)),
          stages: ((r.stageNeeds ?? []) as any[]).map((s) => ({
            stage: s.stage ?? '',
            station: s.station ?? '',
            start: local(s.start),
            lineIds: ((s.materials ?? []) as any[]).map((m) => m.id),
          })),
        };
      }),
    );
  }

  /** Shortage lines of every job in scope, with their expected receipts. */
  shortages(workCenter: string): Observable<MrShortage[]> {
    let params = new HttpParams();
    if (workCenter) params = params.set('workCenter', workCenter);
    return this.http.get<{ items: any[] }>(`${this.url}/shortages`, { params }).pipe(
      map((r) =>
        (r.items ?? []).map((s) => {
          const row = toRow(
            {
              id: s.lineId, level: 1, parentLineId: null, hasChildren: false, materialCode: s.materialCode, description: s.description, uom: s.uom, category: null,
              qtyPerUnit: 0, scrapPercent: 0, required: s.required ?? 0, onHand: 0, reserved: 0, issued: 0, consumed: 0, shortage: s.shortage ?? 0, coverPercent: 0,
              status: 'Shortage', warehouse: null, bin: null, stage: s.stage, alternateCode: s.alternateCode, alternateDescription: null, alternateNote: null,
              alternateOnHand: 0, substitutedFrom: s.canSubstitute === false && s.alternateCode ? s.alternateCode : null, purchaseOrder: s.purchaseOrder,
              purchaseOrderEta: s.purchaseOrderEta, supplier: s.supplier, purchaseRequisition: s.purchaseRequisition, issueRequestNo: null,
            },
            s.jobOrderNo ?? '',
          );
          return {
            row,
            jobId: s.jobOrderId,
            jobCode: s.jobOrderNo ?? '',
            needBy: local(s.needBy),
            impactMin: s.noReceiptExpected ? -1 : Math.round(s.delayMinutes ?? 0),
          };
        }),
      ),
    );
  }

  reserveLine(lineId: string): Observable<string> {
    return this.http.post<Message>(`${this.url}/lines/${encodeURIComponent(lineId)}/reserve`, {}).pipe(map((r) => messageOf(r, 'Stock reserved.')));
  }

  reserveAll(jobId: string): Observable<string> {
    return this.http.post<Message>(`${this.url}/jobs/${encodeURIComponent(jobId)}/reserve-all`, {}).pipe(map((r) => messageOf(r, 'Stock reserved.')));
  }

  substitute(lineId: string): Observable<string> {
    return this.http.post<Message>(`${this.url}/lines/${encodeURIComponent(lineId)}/substitute`, {}).pipe(map((r) => messageOf(r, 'Alternate substituted.')));
  }

  raisePr(lineId: string): Observable<string> {
    return this.http
      .post<Message>(`${this.url}/lines/${encodeURIComponent(lineId)}/purchase-requisition`, {})
      .pipe(map((r) => messageOf(r, 'Purchase requisition raised.')));
  }

  createIssueRequest(f: MirInput): Observable<string> {
    const neededBy = f.neededBy ? new Date(f.neededBy).toISOString() : null;
    return this.http
      .post<Message>(`${this.url}/issue-requests`, {
        jobOrderId: f.jobOrderId,
        stage: f.stage || null,
        deliverTo: f.deliverTo,
        neededBy,
        priority: f.priority,
        remarks: f.remarks.trim() || null,
        lines: f.lines,
      })
      .pipe(map((r) => messageOf(r, 'Material issue request sent.')));
  }
}
