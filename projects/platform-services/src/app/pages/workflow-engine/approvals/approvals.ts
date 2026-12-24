import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import {
  CircleCheck, CircleX, Clock, Download, EllipsisVertical, FileText, Hourglass, History, LayoutGrid, List, ListChecks, LucideAngularModule,
  Paperclip, Plus, Search, Target, Undo2, Upload, UserCog, Users, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, inr, dateTimeLabel, downloadCsv, initials, nextId, pct, toneOf } from '../../../kit';
import { batchText } from '../../../shared/platform-api';
import { Choice, FileRef } from '../workflow-api';
import { WF_ROUTES, WfTab, WfTabs, agingLabel, wfCrumbs } from '../workflow-common';
import { WorkflowStore } from '../workflow-store';
import {
  APPROVAL_KPI_BASE, ApprovalRequest, ApprovalStatus, CURRENT_USER, DELEGATES, Delegation, HistoryEntry, MODULES, PRIORITIES, Priority,
  SEED_DELEGATIONS, SEED_HISTORY, STAGE_APPROVERS, STATUSES, seedApprovals
} from './approvals.data';

type TabKey = 'my' | 'team' | 'all' | 'history' | 'delegation';
type DetailTab = 'request' | 'trail' | 'sla' | 'files';
type Decision = 'Rejected' | 'Sent Back' | 'Resubmit';

interface RequestForm {
  title: string;
  module: string;
  workflow: string;
  priority: Priority;
  requiredBy: string;
  cost: number | null;
  description: string;
}

interface DelegationForm {
  to: string;
  scope: string;
  from: string;
  until: string;
  reason: string;
}

const EMPTY_REQUEST: RequestForm = { title: '', module: '', workflow: 'Maintenance Approval', priority: 'Medium', requiredBy: '', cost: null, description: '' };
const EMPTY_DELEGATION: DelegationForm = { to: '', scope: 'All Workflows', from: '', until: '', reason: '' };

@Component({
  selector: 'sps-workflow-approvals',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, WfTabs],
  templateUrl: './approvals.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../workflow-common.css', './approvals.css']
})
export class ApprovalsPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(WorkflowStore);
  protected readonly api = this.store.api;
  /** Date range chosen in the header (requests, by submitted date) */
  private readonly dateScope = inject(DateScopeService);
  private readonly siteScope = inject(SiteScopeService);

  protected readonly crumbs = wfCrumbs('Approvals');
  protected readonly icons = {
    FileText, Search, List, LayoutGrid, Plus, EllipsisVertical, CircleCheck, CircleX, Undo2, X, Paperclip, Upload, Download, Clock
  };
  protected readonly tabs: WfTab[] = [
    { label: 'My Approvals', icon: Hourglass, key: 'my' },
    { label: 'Team Approvals', icon: Users, key: 'team' },
    { label: 'All Approvals', icon: ListChecks, key: 'all' },
    { label: 'Approval History', icon: History, key: 'history' },
    { label: 'Delegation', icon: UserCog, key: 'delegation' },
    { label: 'SLA & Escalation', icon: Clock, route: WF_ROUTES.sla }
  ];
  protected readonly modules = computed(() => (this.api ? this.store.modules() : MODULES));
  protected readonly priorities: Priority[] = this.api ? ['Critical', ...PRIORITIES] : PRIORITIES;
  protected readonly statuses: ApprovalStatus[] = this.api ? [...STATUSES, 'Cancelled'] : STATUSES;
  protected readonly delegates = computed<Choice[]>(() => {
    if (!this.api) return DELEGATES.map((d) => ({ key: d, name: d }));
    const me = (this.store.options()?.me ?? []).map((k) => k.toLowerCase());
    return this.store.people().filter((p) => !me.includes(p.key.toLowerCase()));
  });
  protected readonly initials = initials;
  protected readonly aging = agingLabel;
  protected readonly inr = inr;
  protected readonly toneOf = toneOf;

  // ----- State -----
  private readonly mockRows = signal<ApprovalRequest[]>(this.api ? [] : seedApprovals());
  protected readonly rows = computed(() => (this.api ? this.store.approvals() : this.mockRows()));
  /** Requests submitted in the header date range */
  protected readonly scoped = computed(() => this.dateScope.filter(this.siteScope.filter(this.rows(), (r) => r.location), (r) => r.submitted));
  /** My Approvals: requests I made or have (had) a task in; in mock mode all */
  private readonly myRows = computed(() => (this.api ? this.scoped().filter((r) => r.mine) : this.scoped()));
  private readonly mockHistory = signal<HistoryEntry[]>(SEED_HISTORY);
  protected readonly history = computed(() => (this.api ? this.store.history() : this.mockHistory()));
  private readonly mockDelegations = signal<Delegation[]>(SEED_DELEGATIONS);
  protected readonly delegations = computed(() => (this.api ? this.store.delegations() : this.mockDelegations()));
  protected readonly tab = signal<TabKey>('my');

  protected readonly module = signal('All');
  protected readonly workflow = signal('All');
  protected readonly status = signal<string>('Pending');
  protected readonly priority = signal('All');
  protected readonly query = signal('');
  protected readonly view = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly pageSize = signal(10);

  protected readonly selectedId = signal<string | null>(this.api ? null : 'WF-000874');
  protected readonly checked = signal<ReadonlySet<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly detailTab = signal<DetailTab>('request');
  protected readonly decision = signal<Decision | null>(null);
  protected reason = '';
  protected reasonError = false;

  protected readonly drawerOpen = signal(false);
  protected form: RequestForm = { ...EMPTY_REQUEST };
  protected formTried = false;

  protected delegation: DelegationForm = { ...EMPTY_DELEGATION };
  protected delegationTried = false;

  protected readonly allQuery = signal('');

  constructor() {
    this.store.open('approvals');
    // New header date range: back to page 1, and untick requests out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        const inScope = new Set(this.scoped().map((r) => r.id));
        this.checked.update((set) => new Set([...set].filter((id) => inScope.has(id))));
      });
    });
  }

  // ----- Derived -----
  protected readonly workflows = computed(() => [...new Set(this.rows().map((r) => r.workflow))].sort());
  /** Workflows a new request can start, or a delegation can cover */
  protected readonly workflowChoices = computed<Choice[]>(() =>
    this.api ? (this.store.options()?.workflows ?? []).filter((w) => w.workflowType === 'Approval Workflow').map((w) => ({ key: w.code, name: w.name })) : this.workflows().map((w) => ({ key: w, name: w })));
  protected readonly requestChoices = computed<Choice[]>(() => {
    if (!this.api) return this.workflowChoices();
    const live = new Set((this.store.options()?.workflows ?? []).filter((w) => w.status === 'Published').map((w) => w.code));
    return [{ key: '', name: 'Chosen by module' }, ...this.workflowChoices().filter((w) => live.has(w.key))];
  });

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.myRows().filter(
      (r) =>
        (this.module() === 'All' || r.module === this.module()) &&
        (this.workflow() === 'All' || r.workflow === this.workflow()) &&
        (this.status() === 'All' || r.status === this.status()) &&
        (this.priority() === 'All' || r.priority === this.priority()) &&
        (!q || `${r.no} ${r.title} ${r.asset} ${r.requester} ${r.refNo}`.toLowerCase().includes(q))
    );
  });

  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  protected readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'Showing 0 of 0';
    const p = Math.min(this.page(), this.pageCount());
    const start = (p - 1) * this.pageSize() + 1;
    return `Showing ${start} – ${Math.min(total, p * this.pageSize())} of ${total}`;
  });

  protected readonly selected = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? (this.api ? this.pageRows()[0] : null) ?? null);
  protected readonly allChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));
  protected readonly checkedPending = computed(() => this.rows().filter((r) => this.checked().has(r.id) && this.can(r).approve));

  /** What the user may do with a request now */
  protected can(r: ApprovalRequest): NonNullable<ApprovalRequest['can']> {
    const pending = r.status === 'Pending';
    return r.can ?? { approve: pending, reject: pending, back: pending, resubmit: false };
  }

  private count(status: ApprovalStatus): number {
    return this.scoped().filter((r) => r.status === status).length;
  }

  protected readonly kpis = computed<Kpi[]>(() => (this.api ? this.apiKpis() : [
    { label: 'Pending Approval', value: String(this.count('Pending')), icon: Hourglass, tone: 'purple' },
    { label: 'Approved (This Month)', value: String((this.dateScope.isAll() ? APPROVAL_KPI_BASE.approvedThisMonth : 0) + this.count('Approved')), icon: CircleCheck, tone: 'green' },
    { label: 'Rejected (This Month)', value: String((this.dateScope.isAll() ? APPROVAL_KPI_BASE.rejectedThisMonth : 0) + this.count('Rejected')), icon: CircleX, tone: 'red' },
    { label: 'Avg. Approval Time', value: `${APPROVAL_KPI_BASE.avgApprovalHrs} hrs`, icon: Clock, tone: 'blue' },
    { label: 'SLA Compliant', value: pct(APPROVAL_KPI_BASE.slaCompliant), icon: Target, tone: 'green' }
  ]));

  private apiKpis(): Kpi[] {
    const s = this.store.summary();
    return [
      { label: 'Pending Approval', value: String(this.count('Pending')), icon: Hourglass, tone: 'purple' },
      { label: 'Approved (This Month)', value: s ? String(s.approvedThisMonth) : '—', icon: CircleCheck, tone: 'green' },
      { label: 'Rejected (This Month)', value: s ? String(s.rejectedThisMonth) : '—', icon: CircleX, tone: 'red' },
      { label: 'Avg. Approval Time', value: s?.averageApprovalHours == null ? '—' : `${s.averageApprovalHours} hrs`, icon: Clock, tone: 'blue' },
      { label: 'SLA Compliant', value: s?.slaCompliantPercent == null ? '—' : pct(s.slaCompliantPercent), icon: Target, tone: 'green' }
    ];
  }

  /** SLA figures of the selected request */
  protected readonly sla = computed(() => {
    const r = this.selected();
    if (!r) return null;
    const elapsed = Math.round(r.stepHrs ?? r.agingHrs);
    if (r.slaHrs === null) return { elapsed, target: null, remaining: 0, used: 0, state: r.status !== 'Pending' ? 'Completed' : 'No SLA' };
    const target = r.slaHrs;
    const remaining = Math.round(target - (r.stepHrs ?? r.agingHrs));
    const state = r.status !== 'Pending' ? 'Completed' : remaining < 0 ? 'Breached' : remaining <= target * 0.25 ? 'At Risk' : 'On Track';
    return { elapsed, target, remaining, used: Math.min(100, Math.round((elapsed / target) * 100)), state };
  });

  /** Pending work per approver (Team Approvals tab) */
  protected readonly team = computed(() => {
    const groups = new Map<string, ApprovalRequest[]>();
    for (const r of this.scoped().filter((x) => x.status === 'Pending')) {
      const key = `${r.stage}|${r.approver ?? ''}`;
      groups.set(key, [...(groups.get(key) ?? []), r]);
    }
    return [...groups.entries()]
      .map(([key, list]) => ({
        key,
        stage: list[0].stage,
        approver: list[0].approver ?? STAGE_APPROVERS[list[0].stage] ?? '—',
        pending: list.length,
        high: list.filter((r) => r.priority === 'High' || r.priority === 'Critical').length,
        oldest: Math.max(...list.map((r) => r.agingHrs))
      }))
      .sort((a, b) => b.pending - a.pending);
  });
  protected readonly teamMax = computed(() => Math.max(1, ...this.team().map((t) => t.pending)));

  protected readonly allRows = computed(() => {
    const q = this.allQuery().trim().toLowerCase();
    return this.scoped().filter((r) => !q || `${r.no} ${r.title} ${r.requester} ${r.status}`.toLowerCase().includes(q));
  });

  // ----- Filters / paging -----
  protected setFilter(which: 'module' | 'workflow' | 'status' | 'priority' | 'query', value: string): void {
    this[which].set(value);
    this.page.set(1);
  }

  protected goTo(p: number): void {
    this.page.set(Math.max(1, Math.min(this.pageCount(), p)));
  }

  protected select(r: ApprovalRequest): void {
    this.selectedId.set(r.id);
    this.decision.set(null);
    this.menuId.set(null);
  }

  protected toggleCheck(id: string): void {
    const next = new Set(this.checked());
    if (next.has(id)) next.delete(id);
    else next.add(id);
    this.checked.set(next);
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected setTab(key: string): void {
    this.tab.set(key as TabKey);
  }

  protected toggleAll(): void {
    const ids = this.pageRows().map((r) => r.id);
    this.checked.set(this.allChecked() ? new Set() : new Set(ids));
  }

  // ----- Decisions -----
  protected approve(r: ApprovalRequest): void {
    this.apply([r.id], 'Approved', '');
  }

  protected startDecision(kind: Decision): void {
    // The comment belongs to this request, also when the list is read again
    this.selectedId.set(this.selected()?.id ?? null);
    this.decision.set(kind);
    this.reason = '';
    this.reasonError = false;
  }

  protected confirmDecision(): void {
    const r = this.selected();
    const kind = this.decision();
    if (!r || !kind) return;
    if (!this.reason.trim()) {
      this.reasonError = true;
      return;
    }
    if (kind === 'Resubmit') {
      this.store.resubmit(r, this.reason.trim(), () => {
        this.closeDecision(r.id);
        this.toast.show(`${r.no} sent for approval again`);
      });
      return;
    }
    this.apply([r.id], kind, this.reason.trim());
  }

  protected rowAction(r: ApprovalRequest, kind: ApprovalStatus): void {
    this.select(r);
    if (kind === 'Approved') this.approve(r);
    else this.startDecision(kind as Decision);
  }

  protected bulk(kind: 'Approved' | 'Rejected'): void {
    const ids = this.checkedPending().map((r) => r.id);
    if (!ids.length) return;
    this.apply(ids, kind, kind === 'Rejected' ? 'Bulk rejection' : '');
    if (!this.api) this.checked.set(new Set());
  }

  private closeDecision(id: string): void {
    if (this.selected()?.id === id) this.decision.set(null);
    this.menuId.set(null);
  }

  private decideOnServer(ids: string[], status: 'Approved' | 'Rejected' | 'Sent Back', comment: string): void {
    const rows = this.rows().filter((r) => ids.includes(r.id));
    const list = this.filtered();
    const idx = list.findIndex((r) => ids.includes(r.id));
    const next = list.slice(idx + 1).concat(list.slice(0, Math.max(0, idx))).find((r) => !ids.includes(r.id) && r.status === 'Pending');
    const shown = this.selected()?.id;
    const done = (refused: string[]) => {
      const did = status === 'Sent Back' ? 'sent back to requester' : status.toLowerCase();
      this.toast.show(rows.length > 1 || refused.length ? batchText(rows.length, refused, `request(s) ${did}`) : `${rows[0].no} ${did}`);
      this.checked.update((set) => new Set([...set].filter((id) => !ids.includes(id))));
      if (rows.length === 1 && refused.length) return;
      ids.forEach((id) => this.closeDecision(id));
      if (this.status() !== 'All' && next && this.selected()?.id === shown && ids.includes(shown ?? '')) this.selectedId.set(next.id);
    };
    if (status === 'Sent Back') this.store.sendBack(rows[0], comment, () => done([]));
    else this.store.decide(rows, status, comment, done);
  }

  private apply(ids: string[], status: Exclude<ApprovalStatus, 'Pending' | 'Cancelled'>, comment: string): void {
    if (this.api) {
      this.decideOnServer(ids, status, comment);
      return;
    }
    const at = dateTimeLabel();
    const label = status === 'Approved' ? 'Approved' : status === 'Rejected' ? 'Rejected' : 'Sent back to requester';
    const affected = this.rows().filter((r) => ids.includes(r.id) && r.status === 'Pending');
    if (!affected.length) {
      this.toast.show('This request has already been actioned');
      return;
    }
    // Next pending request in the current list, so the panel moves on after a decision
    const list = this.filtered();
    const idx = list.findIndex((r) => r.id === this.selectedId());
    const next = list.slice(idx + 1).concat(list.slice(0, Math.max(0, idx))).find((r) => !ids.includes(r.id) && r.status === 'Pending');

    this.mockRows.update((rows) =>
      rows.map((r) => {
        if (!affected.includes(r)) return r;
        const trail = r.trail.map((t) =>
          t.state === 'current'
            ? { ...t, label: `${t.label} – ${label}`, by: CURRENT_USER, time: at, state: 'done' as const }
            : t.label === 'Closed' && status !== 'Sent Back'
              ? { ...t, by: 'Workflow Engine', time: at, state: 'done' as const }
              : t
        );
        return { ...r, status, trail, stage: status === 'Sent Back' ? 'Requester Rework' : r.stage };
      })
    );
    this.mockHistory.update((h) => [...affected.map((r) => ({ id: r.id, title: r.title, action: status, by: CURRENT_USER, at, comment })), ...h]);
    this.decision.set(null);
    this.menuId.set(null);
    if (this.status() !== 'All' && next) this.selectedId.set(next.id);
    this.toast.show(affected.length === 1 ? `${affected[0].id} ${label.toLowerCase()}` : `${affected.length} requests ${label.toLowerCase()}`);
  }

  // ----- Attachments -----
  protected onAttach(input: HTMLInputElement): void {
    const r = this.selected();
    const picked = Array.from(input.files ?? []);
    const files = picked.map((f) => ({ id: f.name, name: f.name }));
    input.value = '';
    if (!r || !files.length) return;
    if (this.api) {
      this.store.attach(r, picked, (refused) => this.toast.show(batchText(picked.length, refused, `file(s) attached to ${r.no}`)));
      return;
    }
    this.mockRows.update((rows) => rows.map((x) => (x.id === r.id ? { ...x, attachments: [...x.attachments, ...files] } : x)));
    this.toast.show(`${files.length} file(s) attached to ${r.id}`);
  }

  protected removeAttachment(file: FileRef): void {
    const r = this.selected();
    if (!r) return;
    if (this.api) {
      this.store.removeFile(r, file, () => this.toast.show(`${file.name} removed`));
      return;
    }
    this.mockRows.update((rows) => rows.map((x) => (x.id === r.id ? { ...x, attachments: x.attachments.filter((a) => a !== file) } : x)));
  }

  protected download(file: FileRef): void {
    const r = this.selected();
    if (this.api && r) this.store.download(r, file);
    else this.toast.show(`Downloading ${file.name}`);
  }

  // ----- New request drawer -----
  protected openDrawer(): void {
    this.form = { ...EMPTY_REQUEST, workflow: this.api ? '' : EMPTY_REQUEST.workflow };
    this.formTried = false;
    this.drawerOpen.set(true);
  }

  protected submitRequest(): void {
    this.formTried = true;
    const f = this.form;
    if (!f.title.trim() || !f.module || !f.requiredBy || !f.description.trim()) return;
    if (this.api) {
      const site = this.siteScope.isAll() ? null : this.siteScope.label();
      const body = {
        title: f.title.trim(), module: f.module, workflow: f.workflow || null, priority: f.priority, requiredBy: f.requiredBy, estimatedCost: f.cost, description: f.description.trim(), location: site
      };
      this.store.submitRequest(body, (r) => {
        this.selectedId.set(r.id);
        this.page.set(1);
        this.drawerOpen.set(false);
        this.toast.show(`Request ${r.number} submitted for approval`);
      });
      return;
    }
    const id = nextId(this.rows().map((r) => r.id), 'WF-', 6);
    const submitted = dateTimeLabel().replace(',', '');
    const required = new Date(f.requiredBy).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
    const stage = 'Manager Approval';
    const req: ApprovalRequest = {
      id, no: id, title: f.title.trim(), module: f.module, workflow: f.workflow, requester: CURRENT_USER, submitted, priority: f.priority, stage, agingHrs: 0,
      status: 'Pending', refLabel: 'Request No.', refNo: `REQ-${id.slice(3)}`, asset: '—', requestType: f.workflow, location: 'Tech Park Office',
      requiredBy: required, cost: f.cost ?? 0, description: f.description.trim(), slaHrs: f.priority === 'High' ? 24 : f.priority === 'Medium' ? 48 : 72,
      attachments: [],
      trail: [
        { label: 'Request Submitted', by: CURRENT_USER, time: submitted, state: 'done' },
        { label: stage, by: STAGE_APPROVERS[stage], time: '', state: 'current' },
        { label: 'Closed', by: '', time: '', state: 'todo' }
      ]
    };
    this.mockRows.update((rows) => [req, ...rows]);
    this.mockHistory.update((h) => [{ id, title: req.title, action: 'Submitted', by: CURRENT_USER, at: submitted, comment: '' }, ...h]);
    this.selectedId.set(id);
    this.page.set(1);
    this.drawerOpen.set(false);
    this.toast.show(`Request ${id} submitted for approval`);
  }

  // ----- Delegation -----
  protected addDelegation(): void {
    this.delegationTried = true;
    const d = this.delegation;
    if (!d.to || !d.from || !d.until || d.until < d.from) return;
    if (this.api) {
      const to = this.delegates().find((c) => c.key === d.to)?.name ?? d.to;
      const body = { to: d.to, workflow: d.scope === 'All Workflows' ? null : d.scope, from: d.from, until: d.until, reason: d.reason.trim() || null };
      this.store.addDelegation(body, () => {
        if (this.delegation === d) this.resetDelegation();
        this.toast.show(`Approvals delegated to ${to}`);
      });
      return;
    }
    const today = new Date().toISOString().slice(0, 10);
    const status: Delegation['status'] = d.from <= today && d.until >= today ? 'Active' : d.until < today ? 'Ended' : 'Scheduled';
    this.mockDelegations.update((list) => [{ ...d, id: `d${list.length + 1}`, reason: d.reason.trim() || '—', status }, ...list]);
    this.delegation = { ...EMPTY_DELEGATION };
    this.delegationTried = false;
    this.toast.show(`Approvals delegated to ${d.to}`);
  }

  protected resetDelegation(): void {
    this.delegation = { ...EMPTY_DELEGATION };
    this.delegationTried = false;
  }

  protected endDelegation(d: Delegation): void {
    if (this.api) {
      this.store.endDelegation(d.id, () => this.toast.show(`Delegation to ${d.to} ended`));
      return;
    }
    this.mockDelegations.update((list) => list.map((x) => (x === d ? { ...x, status: 'Ended' } : x)));
    this.toast.show(`Delegation to ${d.to} ended`);
  }

  // ----- Export -----
  protected exportAll(): void {
    downloadCsv(
      'approvals',
      ['Request ID', 'Workflow / Title', 'Module', 'Requester', 'Submitted On', 'Priority', 'Current Stage', 'Aging', 'Status'],
      this.allRows().map((r) => [r.no, r.title, r.module, r.requester, r.submitted, r.priority, r.stage, agingLabel(r.agingHrs), r.status])
    );
  }

  protected exportHistory(): void {
    downloadCsv('approval-history', ['Request ID', 'Title', 'Action', 'By', 'At', 'Comment'], this.history().map((h) => [h.id, h.title, h.action, h.by, h.at, h.comment]));
  }
}
