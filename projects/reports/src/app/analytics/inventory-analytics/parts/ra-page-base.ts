import { Directive, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { AnalyticsApiService, PurchaseLine, apiMessage } from '../../shared/analytics-api.service';
import { AnalyticsPage, CURRENT_USER, LIVE, RA_USERS, exportTable } from '../../shared/analytics-common';
import { KpiMenuAction } from './kpi-card';
import { DetailsDialogData, FormDialogData, KpiCardData, ListDialogData, splitTotal, sumOf } from './ra-parts';

type FormValues = Record<string, string | number>;

const PRIORITIES = ['High', 'Medium', 'Low'];
// DEMO MODE: reference numbers for requests raised from the insights; in api mode the services issue them
let requestSeq = 0;

/**
 * Adds what the Inventory, Financial and WIP / Production pages share on top of AnalyticsPage:
 * the Compare Periods switch, the list / details / form dialogs and the standard request forms.
 */
@Directive()
export abstract class RaDashboardPage extends AnalyticsPage {
  protected readonly requests = inject(AnalyticsApiService);
  compare = false;
  listDialog: ListDialogData | null = null;
  detailsDialog: DetailsDialogData | null = null;
  formDialog: FormDialogData | null = null;
  private formDone: ((values: FormValues) => string | Observable<string>) | null = null;
  private formSaving = false;

  constructor() {
    super();
    this.requests.loadPeople();
  }

  /** Used for file names, e.g. "inventory-analytics" */
  protected abstract readonly slug: string;

  get scopeText(): string {
    if (LIVE) return `${this.periodLabel} · ${this.organizationLabel} · ${this.locationLabel}`;
    return `${this.period} · ${this.organization} · ${this.location}`;
  }

  // ===== Dialogs =====

  openList(data: ListDialogData): void {
    this.listDialog = data;
  }

  openDetails(data: DetailsDialogData): void {
    this.detailsDialog = data;
  }

  /** `done` returns the message to show; when it saves through a service, the form closes once that succeeded. */
  openForm(data: FormDialogData, done: (values: FormValues) => string | Observable<string>): void {
    this.formDialog = data;
    this.formDone = done;
  }

  closeForm(): void {
    this.formDialog = null;
    this.formDone = null;
  }

  formSubmitted(values: FormValues): void {
    if (this.formSaving) return;
    const result = this.formDone ? this.formDone(values) : '';
    if (typeof result === 'string') {
      this.closeForm();
      if (result) this.notify(result);
      return;
    }
    this.formSaving = true;
    result.subscribe({
      next: (message) => {
        this.formSaving = false;
        this.closeForm();
        this.notify(message);
      },
      error: (err) => {
        this.formSaving = false;
        this.notify(apiMessage(err, 'Could not save the request.'));
      }
    });
  }

  openSaveView(): void {
    this.openForm(
      {
        title: 'Save View',
        intro: `Saves the current filters (${this.scopeText}) as a named view.`,
        submitLabel: 'Save View',
        fields: [{ key: 'name', label: 'View name', type: 'text', value: '', required: true, hint: 'e.g. UAE sites – this quarter' }]
      },
      (v) => {
        this.saveView(String(v['name']));
        return '';
      }
    );
  }

  // ===== KPI menu =====

  kpiAction(k: KpiCardData, action: KpiMenuAction): void {
    const change = k.delta === null ? '—' : `${k.delta > 0 ? '+' : ''}${k.delta.toFixed(1)}%`;
    const [period, organization, location] = LIVE
      ? [this.periodLabel, this.organizationLabel, this.locationLabel] : [this.period, this.organization, this.location];
    if (action === 'details') {
      this.openDetails({
        title: k.label,
        subtitle: this.scopeText,
        items: [
          { label: 'Current period', value: k.value },
          { label: 'Previous period', value: k.previous },
          { label: 'Change', value: k.delta === null || (LIVE && !k.delta) ? change : `${change} (${k.delta > 0 === k.goodWhenUp ? 'favourable' : 'unfavourable'})` },
          { label: 'Period', value: period },
          { label: 'Organization', value: organization },
          { label: 'Location', value: location }
        ]
      });
    } else {
      exportTable(`${this.slug}-${k.id}.csv`, ['KPI', 'Value', 'Previous period', 'Change', 'Period', 'Organization', 'Location'], [
        [k.label, k.value, k.previous, change, period, organization, location]
      ]);
    }
  }

  // ===== Standard request forms =====

  protected nextRef(prefix: string): string {
    requestSeq += 1;
    return `${prefix}-${new Date().getFullYear()}-${String(requestSeq).padStart(5, '0')}`;
  }

  /** `lines` are the stock rows behind the form; in api mode they are what is ordered. */
  openPurchaseRequest(item: string, quantity: number, supplier: string, priority = 'High', lines: PurchaseLine[] = []): void {
    this.openForm(
      {
        title: 'Create Purchase Request',
        intro: 'Raises a purchase request in Procurement for the selected stock.',
        submitLabel: 'Create Request',
        fields: [
          { key: 'item', label: 'Item(s)', type: 'text', value: item, required: true },
          { key: 'quantity', label: 'Quantity', type: 'number', value: quantity, required: true },
          { key: 'supplier', label: 'Preferred supplier', type: 'text', value: supplier },
          { key: 'needBy', label: 'Needed by', type: 'date', value: '', required: true },
          { key: 'priority', label: 'Priority', type: 'select', value: priority, options: PRIORITIES },
          { key: 'requester', label: 'Requested by', type: 'select', value: CURRENT_USER.name, options: RA_USERS },
          { key: 'notes', label: 'Justification', type: 'textarea', value: '' }
        ]
      },
      (v) => (LIVE ? this.sendPurchaseRequest(v, supplier, lines) : `Purchase request ${this.nextRef('PR')} created for ${v['item']} (demo mode).`)
    );
  }

  private sendPurchaseRequest(v: FormValues, supplier: string, lines: PurchaseLine[]): Observable<string> {
    // One quantity for several items is shared out in the proportions suggested
    const total = Number(v['quantity']);
    const parts = lines.length > 1 && total !== sumOf(lines.map((l) => l.quantity)) ? splitTotal(total, lines.map((l) => l.quantity)).map((q) => Math.max(1, q)) : null;
    const rows = lines.map((l, i) => ({ ...l, quantity: parts ? parts[i] : lines.length === 1 ? total : l.quantity }));
    const asked = String(v['supplier'] ?? '');
    const remarks = [`Priority: ${v['priority']}`, `Requested by ${v['requester']}`, asked && asked !== supplier ? `Preferred supplier: ${asked}` : '', String(v['notes'] ?? '')];
    return this.requests.createPurchaseRequests(rows, String(v['needBy']), remarks.filter(Boolean).join('. ')).pipe(
      map(({ requestNumbers: n, skipped }) => {
        const left = skipped ? ` ${skipped} item${skipped === 1 ? ' was' : 's were'} left out (already on an open request or not accepted).` : '';
        return `${n.length === 1 ? `Purchase request ${n[0]}` : `${n.length} purchase requests (${n[0]} to ${n[n.length - 1]})`} created.${left}`;
      })
    );
  }

  openActionPlan(subject: string, owner = RA_USERS[0] ?? ''): void {
    this.openForm(
      {
        title: 'Create Action Plan',
        intro: subject,
        submitLabel: 'Create Action Plan',
        fields: [
          { key: 'title', label: 'Action title', type: 'text', value: subject, required: true },
          { key: 'owner', label: 'Owner', type: 'select', value: owner, options: RA_USERS, required: true },
          { key: 'due', label: 'Due date', type: 'date', value: '', required: true },
          { key: 'priority', label: 'Priority', type: 'select', value: 'High', options: PRIORITIES },
          { key: 'notes', label: 'Planned actions', type: 'textarea', value: '', required: true, hint: 'What will be done and how success is measured.' }
        ]
      },
      (v) =>
        LIVE
          ? this.requests
              .createActionPlan(this.slug, { title: String(v['title']), owner: String(v['owner']), due: String(v['due']), priority: String(v['priority']), notes: String(v['notes']), context: subject })
              .pipe(map((p) => `Action plan ${p.planId} assigned to ${v['owner']}.`))
          : `Action plan ${this.nextRef('AP')} assigned to ${v['owner']} (demo mode).`
    );
  }
}
