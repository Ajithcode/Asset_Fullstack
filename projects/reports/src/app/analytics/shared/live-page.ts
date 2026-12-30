import { Observable, Subscription } from 'rxjs';
import { ActionPlanInput, AnalyticsApiService, AnalyticsGroup, AnalyticsQuery, PageData, apiMessage, viewDates } from './analytics-api.service';
import { AnalyticsPage } from './analytics-common';
import { SavedViews } from './saved-views';

/** What a page in api mode does with its endpoint group: load, save a view, save an action plan. */
export class LivePage<V> {
  private sub: Subscription | null = null;
  private saving = false;
  private savedViews: SavedViews | null = null;

  constructor(
    private readonly api: AnalyticsApiService,
    private readonly group: AnalyticsGroup,
    private readonly host: AnalyticsPage,
    /** e.g. "inventory analytics", for the error messages */
    private readonly name: string
  ) {
    api.loadPeople();
  }

  /** The page's saved views (View dropdown): GET / POST / PUT / DELETE api/{group}/views, loaded on first use. */
  get views(): SavedViews {
    if (!this.savedViews) {
      this.savedViews = new SavedViews(this.api, this.group, (m) => this.host.notify(m));
      this.savedViews.load();
    }
    return this.savedViews;
  }

  /** Loads the page for the filters; a newer call replaces one still running. `show` gets null when it failed. */
  load(query: AnalyticsQuery, compare: boolean, show: (data: PageData<V> | null) => void): void {
    this.sub?.unsubscribe();
    this.host.refreshing = true;
    this.sub = this.api.page<V>(this.group, query, compare).subscribe({
      next: (data) => {
        this.host.refreshing = false;
        this.host.updatedMinutes = 0;
        show(data);
      },
      error: (err) => {
        this.host.refreshing = false;
        show(null);
        this.host.notify(apiMessage(err, `Could not load ${this.name}.`));
      }
    });
  }

  /** Saves the filters as a view of the user's own (it is added to the View dropdown); `done` runs once it is stored. */
  saveView(name: string, period: string, filters: Record<string, string | null | undefined>, done: () => void): void {
    const values = Object.fromEntries(Object.entries(filters).map(([k, v]) => [k, v ?? null]));
    this.views.create(name, { ...values, ...viewDates(period) }, () => done());
  }

  /** Saves an action plan and says its reference; `done` closes the dialog, which stays open when saving fails. */
  savePlan(plan: ActionPlanInput, done: () => void): void {
    this.once(
      this.api.createActionPlan(this.group, plan),
      (saved) => {
        done();
        this.host.notify(`Action plan ${saved.planId} “${plan.title}” created for ${plan.owner}, due ${plan.due}.`);
      },
      'Could not save the action plan.'
    );
  }

  /** Runs one save at a time, so a double click does not save twice. */
  once<T>(call: Observable<T>, done: (v: T) => void, failed: string): void {
    if (this.saving) return;
    this.saving = true;
    call.subscribe({
      next: (v) => {
        this.saving = false;
        done(v);
      },
      error: (err) => {
        this.saving = false;
        this.host.notify(apiMessage(err, failed));
      }
    });
  }

  stop(): void {
    this.sub?.unsubscribe();
  }
}
