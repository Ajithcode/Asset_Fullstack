import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import {
  LucideAngularModule, FileText, ArrowLeft, Pencil, Copy, Download, Ellipsis, Wrench, ShieldCheck, CalendarDays, Calendar, Building2,
  Tag, ChartColumn, Database, Target, CircleCheck, TriangleAlert, Bell, Box, Info, Layers, History, RefreshCw, CalendarClock
} from 'lucide-angular';
import { AMCS, LINKED_ASSETS, inr, statusClass } from '../cw.data';

type Tab = 'overview' | 'scope' | 'assets' | 'sla' | 'schedule' | 'history' | 'costs' | 'documents' | 'renewal';

import { SiteScopeService } from 'shared-ui';
@Component({
  selector: 'app-contract-details',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  templateUrl: './contract-details.html',
  styleUrls: ['../cw.css']
})
export class ContractDetails {
  private router = inject(Router);
  readonly I = { FileText, ArrowLeft, Pencil, Copy, Download, Ellipsis, Wrench, ShieldCheck, CalendarDays, Calendar, Building2, Tag, ChartColumn, Database, Target, CircleCheck, TriangleAlert, Bell, Box, CalendarClock };
  readonly cls = statusClass; readonly inr = inr;
  private readonly siteScope = inject(SiteScopeService);
  /** The first contract of the site chosen in the header (all sites: the first contract). */
  get c() { return AMCS.find((a) => this.siteScope.matches(a.location)) ?? AMCS[0]; }
  readonly assets = LINKED_ASSETS;
  readonly coverage = ['Preventive Maintenance (PM)', 'Corrective Maintenance (CM)', 'Spare Parts (Standard)', 'Labour & Service Visits', '24×7 Helpdesk & Remote Support', 'Onsite Response (≤ 4 Hours)'];
  readonly tabs: { key: Tab; label: string; icon: typeof FileText }[] = [
    { key: 'overview', label: 'Overview', icon: Info }, { key: 'scope', label: 'Scope & Coverage', icon: Layers },
    { key: 'assets', label: 'Assets (12)', icon: Box }, { key: 'sla', label: 'SLA & Terms', icon: ShieldCheck },
    { key: 'schedule', label: 'Service Schedule', icon: CalendarDays }, { key: 'history', label: 'Service History', icon: History },
    { key: 'costs', label: 'Costs & Billing', icon: Database }, { key: 'documents', label: 'Documents (6)', icon: FileText },
    { key: 'renewal', label: 'Renewal & Expiry', icon: RefreshCw }
  ];
  readonly schedule = [['15 Dec 2026', 'Preventive Maintenance (PM)', 'Scheduled'], ['15 Sep 2026', 'Preventive Maintenance (PM)', 'Completed'], ['15 Jun 2026', 'Preventive Maintenance (PM)', 'Completed'], ['15 Mar 2026', 'Preventive Maintenance (PM)', 'Completed']];
  readonly docs = ['Signed Contract.pdf', 'Scope of Work.pdf', 'Rate Card.xlsx', 'SLA Schedule.pdf', 'Insurance Certificate.pdf', 'Vendor Licence.pdf'];
  readonly invoices = [['INV-2026-0101', '01 Jan 2026', 21250, 'Paid'], ['INV-2026-0402', '01 Apr 2026', 21250, 'Paid'], ['INV-2026-0703', '01 Jul 2026', 21250, 'Paid'], ['INV-2026-1004', '01 Oct 2026', 21250, 'Pending']] as const;

  tab = signal<Tab>('overview'); toast = signal('');
  readonly billed = computed(() => this.c.value * 0.75);
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
  back() { this.router.navigateByUrl('/contracts-warranty/amc-service-contract'); }
}
