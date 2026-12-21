import { Routes } from '@angular/router';

// Mounted by the shell at /inspection; paths match the Inspection menu in the shell's sidebar
export const routes: Routes = [
  { path: '', redirectTo: 'overview', pathMatch: 'full' },
  { path: 'overview', loadComponent: () => import('./overview/overview').then((m) => m.OverviewPage) },
  // New inspection wizard; ?id=<mongo id> reopens a draft
  { path: 'new', loadComponent: () => import('./new-inspection/new-inspection').then((m) => m.NewInspectionPage) },
  { path: 'plans-schedules', loadComponent: () => import('./plans-schedules/plans-schedules').then((m) => m.PlansSchedulesPage) },
  { path: 'inspection-types', loadComponent: () => import('./inspection-types/inspection-types').then((m) => m.InspectionTypesPage) },
  // Inspection Task: assigned inspection work items (list / kanban / details)
  { path: 'tasks', loadComponent: () => import('./task-board/task-board').then((m) => m.TaskBoardPage) },
  // Reusable task library used by checklists (opened from Inspection Task > Settings)
  { path: 'task-library', loadComponent: () => import('./inspection-tasks/inspection-tasks').then((m) => m.InspectionTasksPage) },
  { path: 'checklists', loadComponent: () => import('./checklists/checklists').then((m) => m.ChecklistsPage) },
  // Executes one inspection; ?code=INS-2026-0148 picks which
  { path: 'execution', loadComponent: () => import('./execution/execution').then((m) => m.ExecutionPage) },
  { path: 'findings', loadComponent: () => import('./findings/findings').then((m) => m.FindingsPage) },
  // Inspection Findings sub-modules, opened from the sidebar submenu
  { path: 'findings/defects', loadComponent: () => import('./findings-defects/findings-defects').then((m) => m.FindingDefectsPage) },
  { path: 'findings/severity', loadComponent: () => import('./findings-severity/findings-severity').then((m) => m.FindingSeverityPage) },
  { path: 'findings/evidence', loadComponent: () => import('./findings-evidence/findings-evidence').then((m) => m.FindingEvidencePage) },
  { path: 'findings/corrective-action', loadComponent: () => import('./findings-corrective-action/findings-corrective-action').then((m) => m.FindingCorrectiveActionPage) },
  { path: 'findings/verification', loadComponent: () => import('./findings-verification/findings-verification').then((m) => m.FindingVerificationPage) },
  // Findings sign-off: inspector / verifier signatures and official stamp per finding
  { path: 'signatures-stamps', loadComponent: () => import('./finding-signoff/finding-signoff').then((m) => m.FindingSignoffPage) },
  // Authorized signature profiles and organization stamps (opened from Signature & Stamp > Settings)
  { path: 'signature-profiles', loadComponent: () => import('./signatures-stamps/signatures-stamps').then((m) => m.SignaturesStampsPage) },
  { path: 'notification-templates', loadComponent: () => import('./notification-templates/notification-templates').then((m) => m.NotificationTemplatesPage) },
  { path: 'report-templates', loadComponent: () => import('./report-templates/report-templates').then((m) => m.ReportTemplatesPage) },
  { path: 'numbering-sequences', loadComponent: () => import('./numbering-sequences/numbering-sequences').then((m) => m.NumberingSequencesPage) },
  { path: 'working-calendar', loadComponent: () => import('./working-calendar/working-calendar').then((m) => m.WorkingCalendarPage) },
  { path: 'calibration', loadComponent: () => import('./calibration/calibration').then((m) => m.CalibrationPage) }
];
