import { Component, computed, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import {
  LucideAngularModule,
  CalendarCheck,
  CalendarClock,
  CalendarPlus,
  CircleCheck,
  CircleX,
  Clock,
  Download,
  Ellipsis,
  ExternalLink,
  FileText,
  Gauge,
  Info,
  Pencil,
  Plus,
  Printer,
  ShieldCheck
} from 'lucide-angular';
import { CalibrationInstrument } from '../shared/inspection.models';
import { fmtDate, isoDay } from '../shared/insp-utils';
import { certHref, certLabel, daysUntil, statusLabel, statusPill } from './calibration-utils';
import { printElement } from '../checklists/checklist-utils';

type Tab = 'Details' | 'Calibration History' | 'Schedule & Reminder' | 'Documents';

/** Right-hand panel for the selected instrument. */
@Component({
  selector: 'app-insp-instrument-detail',
  imports: [NgTemplateOutlet, LucideAngularModule],
  templateUrl: './instrument-detail.html',
  styleUrls: ['../shared/insp-page.css', './instrument-detail.css']
})
export class InstrumentDetail {
  readonly instrument = input.required<CalibrationInstrument>();
  /** Status derived by the page from the data. */
  readonly status = input('');
  readonly schedule = output<void>();
  readonly record = output<void>();
  readonly edit = output<void>();
  readonly remove = output<void>();

  readonly icons = {
    CalendarCheck, CalendarClock, CalendarPlus, CircleCheck, CircleX, Clock, Download, Ellipsis, ExternalLink, FileText, Gauge, Info,
    Pencil, Plus, Printer, ShieldCheck
  };
  readonly fmtDate = fmtDate;
  readonly statusLabel = statusLabel;
  readonly statusPill = statusPill;
  readonly certHref = certHref;
  readonly certLabel = certLabel;
  readonly tab = signal<Tab>('Details');
  readonly menu = signal(false);
  readonly tabs: Tab[] = ['Details', 'Calibration History', 'Schedule & Reminder', 'Documents'];

  readonly days = computed(() => daysUntil(this.instrument().nextDue));

  readonly validity = computed(() => {
    const d = this.days();
    if (d === null) return { ok: false, text: 'No due date' };
    return d >= 0 ? { ok: true, text: `Valid (${d} day${d === 1 ? '' : 's'} remaining)` } : { ok: false, text: `Expired (${-d} day${d === -1 ? '' : 's'} overdue)` };
  });

  history(i: CalibrationInstrument) {
    return [...(i.history ?? [])].sort((a, b) => b.date.localeCompare(a.date));
  }

  remark(result: string): string {
    return (result ?? '').toLowerCase() === 'pass' ? 'Within tolerance' : 'Outside tolerance';
  }

  fixed(n: number | null | undefined): string {
    return n === null || n === undefined || isNaN(Number(n)) ? '—' : Number(n).toFixed(2);
  }

  printCertificate(): void {
    this.tab.set('Details');
    setTimeout(() => {
      const el = document.getElementById('cal-sheet');
      if (el) printElement(el, `${this.instrument().instrumentCode} calibration certificate`);
    }, 50);
  }

  today = isoDay(new Date());
}
