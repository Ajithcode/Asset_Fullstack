import { Component, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { forkJoin } from 'rxjs';
import { LucideAngularModule, ChevronLeft, CircleCheck, CircleX, ClipboardList, Clock, MapPin, Search, TriangleAlert } from 'lucide-angular';
import { pushToast } from 'shared-ui';
import {
  AssetAuditDto, AssetAuditService, AuditAssetDto, AuditResultDto, AuditResultInput, AuditResultsSummaryDto,
} from '../asset-audit.service';
import { apiErrorMessage } from '../../services/asset-api';

/** One asset of the audit with its last recorded result and the values being entered. */
interface ResultRow {
  asset: AuditAssetDto;
  recorded: AuditResultDto | null;
  result: string;
  verifiedLocation: string;
  condition: string;
  remarks: string;
}

/** The API takes at most 500 results per call. */
const BATCH = 500;
/** Statuses in which the API accepts results (Overdue is a scheduled audit past its date). */
const OPEN_STATUSES = ['Scheduled', 'Overdue', 'In Progress'];

/**
 * Audit Execution / Results: what the auditor found for each asset of an audit.
 * Assets: GET /api/asset-audits/{id}/assets · results: GET/POST /api/asset-audits/{id}/results · choices: GET /result-options.
 */
@Component({
  selector: 'app-audit-results',
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './audit-results.html',
  styleUrls: ['../asset-audit/asset-audit.css', './audit-results.css'],
})
export class AuditResults {
  private readonly api = inject(AssetAuditService);
  private readonly router = inject(Router);
  readonly icons = { ChevronLeft, CircleCheck, CircleX, ClipboardList, Clock, MapPin, Search, TriangleAlert };

  readonly auditId = inject(ActivatedRoute).snapshot.paramMap.get('id') ?? '';
  readonly audit = signal<AssetAuditDto | null>(null);
  readonly summary = signal<AuditResultsSummaryDto | null>(null);
  readonly options = signal<string[]>([]);
  readonly rows = signal<ResultRow[]>([]);
  readonly loading = signal(true);
  readonly loadError = signal('');
  readonly saving = signal(false);
  readonly saveError = signal('');
  readonly search = signal('');
  readonly resultFilter = signal('');
  /** Bumped on every edit so the dirty count recomputes (rows are edited in place by ngModel). */
  private readonly edits = signal(0);

  readonly editable = computed(() => OPEN_STATUSES.includes(this.audit()?.status ?? ''));

  readonly shownRows = computed(() => {
    this.edits();
    const q = this.search().trim().toLowerCase();
    const filter = this.resultFilter();
    return this.rows().filter((r) => {
      if (filter === 'Pending' ? !!r.recorded : filter && r.recorded?.result !== filter) return false;
      if (!q) return true;
      return [r.asset.assetTag, r.asset.assetName, r.asset.category, r.asset.location].some((v) => v?.toLowerCase().includes(q));
    });
  });

  readonly changedRows = computed(() => {
    this.edits();
    return this.rows().filter((r) => isChanged(r));
  });

  constructor() {
    this.load();
  }

  load(): void {
    if (!this.auditId) {
      this.loading.set(false);
      this.loadError.set('No audit was given.');
      return;
    }
    this.loading.set(true);
    this.loadError.set('');
    forkJoin({
      audit: this.api.get(this.auditId),
      assets: this.api.allAuditAssets(this.auditId),
      options: this.api.resultOptions(),
      summary: this.api.results(this.auditId),
    }).subscribe({
      next: ({ audit, assets, options, summary }) => {
        this.audit.set(audit);
        this.options.set(options);
        this.applySummary(summary, assets);
        this.loading.set(false);
      },
      error: (err) => {
        this.loadError.set(apiErrorMessage(err, 'The audit results could not be loaded.'));
        this.loading.set(false);
      },
    });
  }

  /** Rows from the audit's assets and the latest recorded result of each. */
  private applySummary(summary: AuditResultsSummaryDto, assets: AuditAssetDto[]): void {
    this.summary.set(summary);
    const latest = new Map<string, AuditResultDto>();
    for (const r of summary.results ?? []) {
      const key = r.assetRegistrationId.toLowerCase();
      const seen = latest.get(key);
      if (!seen || new Date(r.verifiedAt).getTime() >= new Date(seen.verifiedAt).getTime()) latest.set(key, r);
    }
    this.rows.set(assets.map((asset) => {
      const recorded = latest.get(asset.assetRegistrationId.toLowerCase()) ?? null;
      return {
        asset,
        recorded,
        result: recorded?.result ?? '',
        verifiedLocation: recorded?.verifiedLocation ?? '',
        condition: recorded?.condition ?? '',
        remarks: recorded?.remarks ?? '',
      };
    }));
    this.edits.update((n) => n + 1);
  }

  touched(): void {
    this.edits.update((n) => n + 1);
    this.saveError.set('');
  }

  /** Marks every shown asset without a result as Found (the usual case), for review before saving. */
  markShownFound(): void {
    if (!this.options().includes('Found')) return;
    for (const r of this.shownRows()) if (!r.recorded && !r.result) r.result = 'Found';
    this.touched();
  }

  rowError(r: ResultRow): string {
    if (r.result === 'Misplaced' && !r.verifiedLocation.trim()) return 'Say where it was found';
    return '';
  }

  save(): void {
    const changed = this.changedRows();
    if (!changed.length || this.saving() || !this.editable()) return;
    if (changed.some((r) => this.rowError(r))) {
      this.saveError.set('Enter where each misplaced asset was found.');
      return;
    }
    const inputs: AuditResultInput[] = changed.map((r) => ({
      assetId: r.asset.assetRegistrationId,
      result: r.result,
      verifiedLocation: r.result === 'Missing' ? null : r.verifiedLocation.trim() || null,
      condition: r.condition.trim() || null,
      remarks: r.remarks.trim() || null,
      verificationMethod: 'Manual',
    }));
    const calls = [];
    for (let i = 0; i < inputs.length; i += BATCH) calls.push(this.api.recordResults(this.auditId, inputs.slice(i, i + BATCH)));
    this.saving.set(true);
    this.saveError.set('');
    forkJoin(calls).subscribe({
      next: () => {
        // Recording a result starts a scheduled audit: reload status, counts and results
        forkJoin({ audit: this.api.get(this.auditId), summary: this.api.results(this.auditId) }).subscribe({
          next: ({ audit, summary }) => {
            this.audit.set(audit);
            this.applySummary(summary, this.rows().map((r) => r.asset));
            this.saving.set(false);
            pushToast(`${inputs.length} result${inputs.length === 1 ? '' : 's'} saved.`);
          },
          error: () => {
            this.saving.set(false);
            this.load();
          },
        });
      },
      error: (err) => {
        this.saving.set(false);
        this.saveError.set(apiErrorMessage(err, 'The results could not be saved.'));
      },
    });
  }

  back(): void {
    this.router.navigate(['/assets/audit']);
  }

  resultClass(result: string | null | undefined): string {
    return result ? 'res--' + result.toLowerCase() : '';
  }
}

function isChanged(r: ResultRow): boolean {
  if (!r.result) return false;
  const rec = r.recorded;
  if (!rec) return true;
  return rec.result !== r.result || (rec.verifiedLocation ?? '') !== r.verifiedLocation.trim()
    || (rec.condition ?? '') !== r.condition.trim() || (rec.remarks ?? '') !== r.remarks.trim();
}
