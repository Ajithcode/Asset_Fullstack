import { Routes } from '@angular/router';
import { OverviewPage } from './overview/overview';
import { NewInspectionPage } from './new-inspection/new-inspection';
import { PlansSchedulesPage } from './plans-schedules/plans-schedules';
import { InspectionTypesPage } from './inspection-types/inspection-types';
import { InspectionTasksPage } from './inspection-tasks/inspection-tasks';
import { ChecklistsPage } from './checklists/checklists';
import { ExecutionPage } from './execution/execution';
import { FindingsPage } from './findings/findings';
import { CalibrationPage } from './calibration/calibration';
import { SignaturesStampsPage } from './signatures-stamps/signatures-stamps';
import { NotificationTemplatesPage } from './notification-templates/notification-templates';
import { ReportTemplatesPage } from './report-templates/report-templates';
import { NumberingSequencesPage } from './numbering-sequences/numbering-sequences';
import { WorkingCalendarPage } from './working-calendar/working-calendar';

// Mounted by the shell at /inspection; paths match the Inspection menu in the shell's sidebar
export const routes: Routes = [
  { path: '', redirectTo: 'overview', pathMatch: 'full' },
  { path: 'overview', component: OverviewPage },
  // New inspection wizard; ?id=<mongo id> reopens a draft
  { path: 'new', component: NewInspectionPage },
  { path: 'plans-schedules', component: PlansSchedulesPage },
  { path: 'inspection-types', component: InspectionTypesPage },
  { path: 'tasks', component: InspectionTasksPage },
  { path: 'checklists', component: ChecklistsPage },
  // Executes one inspection; ?code=INS-2026-0148 picks which
  { path: 'execution', component: ExecutionPage },
  { path: 'findings', component: FindingsPage },
  { path: 'signatures-stamps', component: SignaturesStampsPage },
  { path: 'notification-templates', component: NotificationTemplatesPage },
  { path: 'report-templates', component: ReportTemplatesPage },
  { path: 'numbering-sequences', component: NumberingSequencesPage },
  { path: 'working-calendar', component: WorkingCalendarPage },
  { path: 'calibration', component: CalibrationPage },
  // Findings sub pages, Task Board and Finding sign-off (from the design repo; sample data until connected to the API)
  { path: 'findings/defects', loadComponent: () => import('./findings-defects/findings-defects').then((m) => m.FindingDefectsPage) },
  { path: 'findings/severity', loadComponent: () => import('./findings-severity/findings-severity').then((m) => m.FindingSeverityPage) },
  { path: 'findings/evidence', loadComponent: () => import('./findings-evidence/findings-evidence').then((m) => m.FindingEvidencePage) },
  { path: 'findings/corrective-action', loadComponent: () => import('./findings-corrective-action/findings-corrective-action').then((m) => m.FindingCorrectiveActionPage) },
  { path: 'findings/verification', loadComponent: () => import('./findings-verification/findings-verification').then((m) => m.FindingVerificationPage) },
  { path: 'task-board', loadComponent: () => import('./task-board/task-board').then((m) => m.TaskBoardPage) },
  { path: 'finding-signoff', loadComponent: () => import('./finding-signoff/finding-signoff').then((m) => m.FindingSignoffPage) },
];
