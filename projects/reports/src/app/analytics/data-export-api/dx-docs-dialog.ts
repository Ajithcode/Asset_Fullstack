import { Component, EventEmitter, Output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { environment } from 'shared-ui';
import { LIVE } from '../shared/analytics-common';

interface Endpoint {
  method: 'GET' | 'POST';
  path: string;
  text: string;
}

/** Reporting API quick reference (in demo mode the planned one, in api mode the endpoints of this service). */
@Component({
  standalone: true,
  selector: 'dx-docs-dialog',
  imports: [RouterLink],
  styleUrls: ['../shared/analytics-page.css', './data-export-api.css'],
  template: `
    <div class="overlay" (click)="closed.emit()">
      <div class="dialog dialog--wide" role="dialog" aria-modal="true" aria-labelledby="dx-docs-title" (click)="$event.stopPropagation()">
        <h2 id="dx-docs-title">Reporting API &amp; Data Export — Documentation</h2>
        <p>
          {{ intro }}
          <code class="dx-mono">{{ base }}</code>. All calls use HTTPS and an
          <code class="dx-mono">Authorization: Bearer &lt;token&gt;</code> header — never put keys in the URL.
        </p>
        <table class="table dx-docs">
          <thead><tr><th>Method</th><th>Endpoint</th><th>Description</th></tr></thead>
          <tbody>
            @for (e of endpoints; track e.path) {
              <tr>
                <td><span class="pill" [attr.data-tone]="e.method === 'GET' ? 'green' : 'blue'">{{ e.method }}</span></td>
                <td class="dx-mono">{{ e.path }}</td>
                <td>{{ e.text }}</td>
              </tr>
            }
          </tbody>
        </table>
        <h3 class="dx-h3">Example</h3>
        <pre class="dx-code">{{ example }}</pre>
        <p class="muted dx-small">
          @if (live) {
            Formats: csv, xlsx, json. Times are ISO 8601 in UTC, schedules in Asia/Dubai, amounts in AED.
          } @else {
            Formats: csv, xlsx, json, parquet. Responses are paginated (<code class="dx-mono">?page=1&amp;pageSize=500</code>), times are
            ISO 8601 in Asia/Dubai, amounts in AED. Rate limit: 600 requests/minute per key.
          }
          API keys, IP allowlist and roles are managed in
          <a class="link" routerLink="/administration/integration-api" (click)="closed.emit()">Administration › Integration &amp; API</a>.
        </p>
        <div class="dialog__actions">
          <button type="button" class="btn btn--primary" (click)="closed.emit()">Close</button>
        </div>
      </div>
    </div>
  `
})
export class DocsDialog {
  @Output() closed = new EventEmitter<void>();

  readonly live = LIVE;
  readonly base = LIVE ? new URL(environment.reportAnalyticsApiUrl, location.origin).href.replace(/\/$/, '') : 'https://api.asset360.purpleiq.com';
  readonly intro = LIVE ? 'Endpoints of the Asset360 data export API. Base URL' : 'DEMO MODE: endpoints below describe the planned Asset360 reporting API. Base URL';

  readonly endpoints: Endpoint[] = LIVE ? [
    { method: 'GET', path: '/api/data-export/datasets', text: 'List datasets with their fields and row counts.' },
    { method: 'POST', path: '/api/data-export/datasets/preview', text: 'The first 25 rows of a dataset, with the fields and filters you choose.' },
    { method: 'GET', path: '/api/data-export/jobs', text: 'List export jobs and their last run.' },
    { method: 'POST', path: '/api/data-export/jobs/{id}/run', text: 'Run an export job now; answers when it is delivered or has failed.' },
    { method: 'GET', path: '/api/data-export/jobs/{id}/runs', text: 'The last 100 runs of an export job.' },
    { method: 'GET', path: '/api/data-export/jobs/{id}/download', text: 'Download the export file, built from the data as it is now.' },
    { method: 'GET', path: '/api/data-export/logs?limit=200', text: 'The latest access log entries.' }
  ] : [
    { method: 'GET', path: '/api/v1/reports', text: 'List standard and custom reports you can access.' },
    { method: 'GET', path: '/api/v1/reports/{id}/export?format=csv', text: 'Download a report in csv, xlsx, json or parquet.' },
    { method: 'GET', path: '/api/v1/datasets', text: 'List datasets with their fields and refresh time.' },
    { method: 'GET', path: '/api/v1/datasets/{id}/rows?updatedSince=2026-10-01T00:00:00+04:00', text: 'Incremental rows for a dataset.' },
    { method: 'GET', path: '/api/v1/exports', text: 'List export jobs and their last run.' },
    { method: 'POST', path: '/api/v1/exports/{id}/run', text: 'Start an export job now; returns a run ID.' },
    { method: 'GET', path: '/api/v1/exports/{id}/runs/{runId}', text: 'Run status and download link (valid 15 minutes).' }
  ];

  readonly example = LIVE ? [
    'curl -H "Authorization: Bearer $ASSET360_TOKEN" \\',
    `  "${this.base}/api/data-export/jobs/EXP-0001/download" \\`,
    '  -o export.csv'
  ].join('\n') : [
    'curl -H "Authorization: Bearer $ASSET360_TOKEN" \\',
    '  "https://api.asset360.purpleiq.com/api/v1/reports/RPT-0012/export?format=csv" \\',
    '  -o asset-register.csv',
    '',
    '# 200 OK  Content-Type: text/csv',
    '# "Asset ID","Asset Name","Category","Location",…',
    '# "AST-2026-DXB-000241","Forklift FL-12","Vehicles","Dubai HQ",…'
  ].join('\n');
}
