import { Signal, computed, effect, inject, signal } from '@angular/core';
import { FindingScreenApi, apiErrorMessage } from '../shared/inspection-api';
import { FindingHistoryEntry, InspectionFinding } from '../shared/inspection.models';

/**
 * GET /api/inspection-findings/{id}/history for the selected finding (activity, remarks and verifications, newest
 * first). Re-read whenever the finding changes on the server. Call in an injection context (field initialiser).
 */
export function findingHistory(
  selected: () => InspectionFinding | null,
  onError?: (message: string) => void
): { entries: Signal<FindingHistoryEntry[]>; loading: Signal<boolean> } {
  const screen = inject(FindingScreenApi);
  const entries = signal<FindingHistoryEntry[]>([]);
  const loading = signal(false);
  const key = computed(() => {
    const f = selected();
    return f ? `${f.id}|${f.updatedAt ?? ''}` : '';
  });
  effect((onCleanup) => {
    const k = key();
    if (!k) {
      entries.set([]);
      return;
    }
    loading.set(true);
    const sub = screen.history(k.split('|')[0]!).subscribe({
      next: (rows) => {
        entries.set(rows);
        loading.set(false);
      },
      error: (e) => {
        entries.set([]);
        loading.set(false);
        onError?.(apiErrorMessage(e));
      }
    });
    onCleanup(() => sub.unsubscribe());
  });
  return { entries: entries.asReadonly(), loading: loading.asReadonly() };
}
