import { Component, ElementRef, OnInit, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CircleCheck, Flag, GitBranch, List, LucideAngularModule, Pencil, Plus, RotateCcw, Search, ShieldCheck, Trash2 } from 'lucide-angular';
import { Observable, concat, defaultIfEmpty, forkJoin, last, of, switchMap } from 'rxjs';
import { LifecycleConfigService, LifecycleStage, MASTER_DATA_BASE_PATH } from 'shared-ui';
import { apiErrorMessage } from '../../shared/mdm-api';
import { LifecycleApiService, LifecycleStageDto, LifecycleSummaryDto, TransitionMapItemDto, toStage } from './lifecycle-api.service';
import { LifecycleForm, LifecycleFormResult } from './lifecycle-form/lifecycle-form';

/** Master Data Management > Asset > Asset Lifecycle Configuration (/api/master-data/asset-lifecycle-stages). */
@Component({
  selector: 'app-mdm-asset-lifecycle-config',
  imports: [FormsModule, RouterLink, LucideAngularModule, LifecycleForm],
  templateUrl: './lifecycle-config.html',
  styleUrls: ['../../shared/styles/mdm-page.css', '../level-page.css', './lifecycle-config.css', '../../shared/styles/mdm-purple-theme.css']
})
export class LifecycleConfigPage implements OnInit {
  private readonly api = inject(LifecycleApiService);
  /** Shared copy read by Assets > Asset Lifecycle; kept in step with the server after every load. */
  private readonly shared = inject(LifecycleConfigService);
  readonly basePath = MASTER_DATA_BASE_PATH;
  readonly icons = { GitBranch, List, CircleCheck, ShieldCheck, Flag, Search, Plus, Pencil, Trash2, RotateCcw };

  @ViewChild('formEl', { read: ElementRef }) formEl?: ElementRef<HTMLElement>;

  search = '';
  status: '' | 'Active' | 'Inactive' = '';

  formOpen = false;
  formStage: LifecycleStage | null = null;

  pendingDelete: LifecycleStage | null = null;
  confirmReset = false;
  toast = '';
  loading = false;
  busy = false;
  loadError = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  stages: LifecycleStage[] = [];
  transitionMap: TransitionMapItemDto[] = [];
  private summary: LifecycleSummaryDto | null = null;
  /** Server copy of each stage by code (id and fields the form does not edit). */
  private saved = new Map<string, LifecycleStageDto>();

  ngOnInit(): void {
    this.reload();
  }

  /** GET the stages, the summary cards and the transition map. */
  reload(): void {
    this.loading = true;
    forkJoin([this.api.list(), this.api.summary(), this.api.transitionMap()]).subscribe({
      next: ([list, summary, map]) => {
        this.saved = new Map(list.map((d) => [d.code, d]));
        this.stages = list.map(toStage).sort((a, b) => a.sequence - b.sequence);
        this.summary = summary;
        this.transitionMap = [...map].sort((a, b) => a.sequence - b.sequence);
        this.loadError = '';
        this.loading = false;
        this.syncShared();
      },
      error: (err) => {
        this.loading = false;
        this.loadError = `Could not load the lifecycle stages. ${apiErrorMessage(err)}`;
      }
    });
  }

  get stats() {
    const s = this.summary;
    if (s) return { total: s.lifecycleStages, active: s.active, approval: s.requiringApproval, terminal: s.terminal };
    const all = this.stages;
    return {
      total: all.length,
      active: all.filter((x) => x.status === 'Active').length,
      approval: all.filter((x) => x.approvalRequired).length,
      terminal: all.filter((x) => x.terminal).length
    };
  }

  get rows(): LifecycleStage[] {
    const q = this.search.trim().toLowerCase();
    return this.stages.filter(
      (s) =>
        (!this.status || s.status === this.status) &&
        (!q || s.code.toLowerCase().includes(q) || s.name.toLowerCase().includes(q) || s.description.toLowerCase().includes(q))
    );
  }

  /** Stages whose allowed next stages include `code`. */
  previousOf(code: string): LifecycleStage[] {
    return this.stages.filter((s) => s.next.includes(code));
  }

  nextOf(stage: LifecycleStage): LifecycleStage[] {
    return stage.next.map((c) => this.stages.find((s) => s.code === c)).filter((s): s is LifecycleStage => !!s);
  }

  stageOf(code: string): LifecycleStage | undefined {
    return this.stages.find((s) => s.code === code);
  }

  openEditCode(code: string): void {
    const stage = this.stageOf(code);
    if (stage) this.openEdit(stage);
  }

  clear(): void {
    this.search = '';
    this.status = '';
  }

  openAdd(): void {
    this.formStage = null;
    this.openForm();
  }

  openEdit(stage: LifecycleStage): void {
    this.formStage = stage;
    this.openForm();
  }

  private openForm(): void {
    // re-create the drawer so it resets even if it was already open
    this.formOpen = false;
    setTimeout(() => {
      this.formOpen = true;
      setTimeout(() => this.formEl?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' }));
    });
  }

  closeForm(): void {
    this.formOpen = false;
    this.formStage = null;
  }

  /**
   * Saves the stage (POST or PUT), then the other stages whose next list must change so the chosen previous
   * stages lead into it (the API keeps transitions as each stage's next stages).
   */
  onSaved({ stage, originalCode, previous }: LifecycleFormResult): void {
    if (this.busy) return;
    this.busy = true;
    const others = this.stages.filter((s) => s.code !== stage.code && s.code !== originalCode);
    const followUps = (): Observable<unknown> => {
      const calls = others
        .map((s) => {
          const next = originalCode ? s.next.map((c) => (c === originalCode ? stage.code : c)) : s.next;
          const points = next.includes(stage.code);
          const should = previous.includes(s.code) && !s.terminal;
          if (points === should) return null;
          const updated = { ...s, next: should ? [...next, stage.code] : next.filter((c) => c !== stage.code) };
          return this.api.save(updated, this.saved.get(s.code));
        })
        .filter((c): c is Observable<LifecycleStageDto> => !!c);
      return calls.length ? concat(...calls).pipe(last()) : of(null);
    };
    this.api
      .save(stage, originalCode ? this.saved.get(originalCode) : undefined)
      .pipe(switchMap(() => followUps()), defaultIfEmpty(null))
      .subscribe({
        next: () => {
          this.busy = false;
          this.notify(`${stage.name} ${originalCode ? 'updated' : 'added'}.`);
          this.closeForm();
          this.reload();
        },
        error: (err) => {
          this.busy = false;
          this.notify(`Could not save ${stage.name}. ${apiErrorMessage(err)}`);
          this.reload();
        }
      });
  }

  askDelete(stage: LifecycleStage): void {
    this.pendingDelete = stage;
  }

  /** DELETE /{id}; the API refuses while assets are in the stage or another stage can only move to it. */
  confirmDelete(): void {
    const stage = this.pendingDelete;
    const id = stage && this.saved.get(stage.code)?.id;
    if (!stage || !id || this.busy) return;
    this.busy = true;
    this.api.remove(id).subscribe({
      next: () => {
        this.busy = false;
        if (this.formStage?.code === stage.code) this.closeForm();
        this.pendingDelete = null;
        this.notify(`${stage.name} deleted.`);
        this.reload();
      },
      error: (err) => {
        this.busy = false;
        this.pendingDelete = null;
        this.notify(`Could not delete ${stage.name}. ${apiErrorMessage(err)}`);
      }
    });
  }

  /** POST /reset. */
  resetDefaults(): void {
    if (this.busy) return;
    this.busy = true;
    this.api.reset().subscribe({
      next: () => {
        this.busy = false;
        this.confirmReset = false;
        this.closeForm();
        this.notify('Lifecycle stages reset to the defaults.');
        this.reload();
      },
      error: (err) => {
        this.busy = false;
        this.confirmReset = false;
        this.notify(`Could not reset the stages. ${apiErrorMessage(err)}`);
      }
    });
  }

  notify(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }

  /** Copies the server stages into the shared configuration the Assets module reads. */
  private syncShared(): void {
    const codes = new Set(this.stages.map((s) => s.code));
    for (const s of this.stages) this.shared.save(s);
    for (const s of this.shared.stages()) if (!codes.has(s.code)) this.shared.remove(s.code);
  }
}
