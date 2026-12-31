import { Injectable } from '@angular/core';
import { FIN_YEAR, FIN_YTD_LABEL, finDate, mockOnly, sampleDay } from 'shared-ui';
import { Register, Row } from './fin.models';

const ytd = FIN_YTD_LABEL;
const stamp = (daysAgo: number, time: string): string => `${finDate(sampleDay(-daysAgo))} ${time}`;
const ahead = (days: number): string => finDate(sampleDay(days));

export interface ReportRun {
  name: string;
  period: string;
  generatedOn: string;
  generatedBy: string;
  format: 'PDF' | 'XLSX' | 'CSV';
  /** Sub module whose register the report exports */
  slug?: string;
  /** Api builds: the stored run (its file and preview are read by id) */
  id?: string;
  status?: string | null;
  recordCount?: number;
  error?: string | null;
}

export interface ReportSchedule {
  /** Api builds: the stored schedule */
  id?: string;
  name: string;
  frequency: string;
  recipients: string;
  format: 'PDF' | 'XLSX' | 'CSV';
  nextRun: string;
}

/**
 * Keeps each Financial page's register rows, report runs and schedules for the session,
 * so changes survive moving between sub modules. Mock builds only: in api builds FinPage reads
 * rows, report runs and schedules from the Financial service and these lists stay empty.
 */
@Injectable({ providedIn: 'root' })
export class FinStore {
  private readonly registers = new Map<string, Row[]>();

  readonly reportHistory: ReportRun[] = mockOnly<ReportRun[]>(() => [
    { name: 'TCO Report', period: ytd, generatedOn: stamp(2, '10:24'), generatedBy: 'Demo Admin', format: 'PDF', slug: 'total-cost-of-ownership' },
    { name: 'Maintenance Cost Report', period: ytd, generatedOn: stamp(3, '16:10'), generatedBy: 'Demo Admin', format: 'XLSX', slug: 'maintenance-cost' },
    { name: 'Budget vs. Actual Report', period: `FY ${FIN_YEAR}`, generatedOn: stamp(4, '11:05'), generatedBy: 'Finance Team', format: 'PDF', slug: 'budget-capex-planning' },
    { name: 'Depreciation Report', period: ytd, generatedOn: stamp(5, '09:30'), generatedBy: 'Demo Admin', format: 'XLSX', slug: 'accumulated-depreciation' },
    { name: 'Disposal & Gain/Loss Report', period: ytd, generatedOn: stamp(7, '14:20'), generatedBy: 'Finance Team', format: 'PDF', slug: 'disposal-value' }
  ], []);

  readonly schedules: ReportSchedule[] = mockOnly<ReportSchedule[]>(() => [
    { name: 'Asset Financial Summary', frequency: 'Monthly', recipients: 'Finance Team', format: 'PDF', nextRun: ahead(7) },
    { name: 'Depreciation & Book Value Report', frequency: 'Monthly', recipients: 'Finance Team', format: 'XLSX', nextRun: ahead(14) },
    { name: 'Maintenance Cost Report', frequency: 'Weekly', recipients: 'Maintenance Team', format: 'PDF', nextRun: ahead(3) }
  ], []);

  /** The page's live rows, seeded from its config the first time (seed rows already hold their calculated values) */
  rows(slug: string, register: Register): Row[] {
    /** `slug` is the page key, 'slug|site' for site scoped pages */
    let rows = this.registers.get(slug);
    if (!rows) {
      rows = register.rows.map((r) => ({ ...r }));
      this.registers.set(slug, rows);
    }
    return rows;
  }

  set(slug: string, rows: Row[]): void {
    this.registers.set(slug, rows);
  }
}
