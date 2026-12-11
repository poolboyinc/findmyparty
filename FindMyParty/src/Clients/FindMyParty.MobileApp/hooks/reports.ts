import { useMutation } from '@tanstack/react-query';
import { api } from '@/services/apiClient';

// Reporting what others put in the app (App Review 1.2): a party, a venue, or a sign on the map.
// People are reported from their own menu (components/people/person-sheet.tsx, `useReportUser`).

export type ReportKind = 'party' | 'venue' | 'sign';
export type ContentReportReason = 'spam' | 'offensive' | 'misleading' | 'other';

export const CONTENT_REPORT_REASONS: readonly { reason: ContentReportReason; label: string }[] = [
  { reason: 'spam', label: 'Spam' },
  { reason: 'offensive', label: 'Offensive' },
  { reason: 'misleading', label: 'Misleading or fake' },
  { reason: 'other', label: 'Something else' },
];

export interface ContentReport {
  kind: ReportKind;
  targetId: string;
  reason: ContentReportReason;
  /** What the user added, up to 500 characters. */
  note?: string;
}

/** Sends a report to the platform admin (`POST /api/reports/content`, 204). Needs an account. */
export function useReportContent() {
  return useMutation({
    mutationFn: (input: ContentReport) => api.request<void>('/api/reports/content', { method: 'POST', body: input }),
  });
}
