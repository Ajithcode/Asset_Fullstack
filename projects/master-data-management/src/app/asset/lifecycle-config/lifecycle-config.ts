import { Component, ElementRef, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CircleCheck, Flag, GitBranch, List, LucideAngularModule, Pencil, Plus, RotateCcw, Search, ShieldCheck, Trash2 } from 'lucide-angular';
import { ASSET_RECORDS, LifecycleConfigService, LifecycleStage, MASTER_DATA_BASE_PATH } from 'shared-ui';
import { LifecycleForm, LifecycleFormResult } from './lifecycle-form/lifecycle-form';

/** Master Data Management > Asset > Asset Lifecycle Configuration */
@Component({
  selector: 'app-mdm-asset-lifecycle-config',
  imports: [FormsModule, RouterLink, LucideAngularModule, LifecycleForm],
  templateUrl: './lifecycle-config.html',
  styleUrls: ['../../shared/styles/mdm-page.css', '../level-page.css', './lifecycle-config.css', '../../shared/styles/mdm-purple-theme.css']
})
export class LifecycleConfigPage {
  readonly service = inject(LifecycleConfigService);
  readonly basePath = MASTER_DATA_BASE_PATH;
  readonly icons = { GitBranch, List, CircleCheck, ShieldCheck, Flag, Search, Plus, Pencil, Trash2, RotateCcw };
  /** Distinct asset categories in the asset register. */
  readonly categories = [...new Set(ASSET_RECORDS.map((a) => a.category))].sort((a, b) => a.localeCompare(b));

  @ViewChild('formEl', { read: ElementRef }) formEl?: ElementRef<HTMLElement>;

  search = '';
  status: '' | 'Active' | 'Inactive' = '';

  formOpen = false;
  formStage: LifecycleStage | null = null;

  pendingDelete: LifecycleStage | null = null;
  confirmReset = false;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  get stages(): LifecycleStage[] {
    return this.service.stages();
  }

  get stats() {
    const all = this.stages;
    return {
      total: all.length,
      active: all.filter((s) => s.status === 'Active').length,
      approval: all.filter((s) => s.approvalRequired).length,
      terminal: all.filter((s) => s.terminal).length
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

  onSaved({ stage, originalCode, previous }: LifecycleFormResult): void {
    this.service.save(stage, originalCode ?? undefined);
    // Previous stages are stored as the other stages' next lists; bring them in line
    for (const s of this.stages) {
      if (s.code === stage.code) continue;
      const points = s.next.includes(stage.code);
      const should = previous.includes(s.code) && !s.terminal;
      if (points !== should) {
        this.service.save({ ...s, next: should ? [...s.next, stage.code] : s.next.filter((c) => c !== stage.code) });
      }
    }
    this.notify(`${stage.name} ${originalCode ? 'updated' : 'added'}.`);
    this.closeForm();
  }

  askDelete(stage: LifecycleStage): void {
    this.pendingDelete = stage;
  }

  confirmDelete(): void {
    const stage = this.pendingDelete;
    if (!stage) return;
    this.service.remove(stage.code);
    if (this.formStage?.code === stage.code) this.closeForm();
    this.pendingDelete = null;
    this.notify(`${stage.name} deleted.`);
  }

  resetDefaults(): void {
    this.service.resetToDefaults();
    this.confirmReset = false;
    this.closeForm();
    this.notify('Lifecycle stages reset to the defaults.');
  }

  notify(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
