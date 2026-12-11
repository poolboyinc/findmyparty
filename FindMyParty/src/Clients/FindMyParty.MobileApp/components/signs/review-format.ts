// What the platform admin's review screen says about a report. Pure (tested in services/__tests__/signFormat.test.mjs).

import type { AdminReport, ReportReason } from '../../types/api.ts';

const REASONS: Record<ReportReason, string> = {
  harassment: 'Harassment',
  fakeProfile: 'Fake profile',
  spam: 'Spam',
  offensive: 'Offensive',
  misleading: 'Misleading or fake',
  other: 'Something else',
};

const KINDS = { party: 'Party', venue: 'Venue', sign: 'Sign' } as const;

/** "Party: NYE Glitter Ball" for a report about content; null for a report about a person. */
export function reportedContentLine(report: Pick<AdminReport, 'kind' | 'targetTitle'>): string | null {
  if (!report.kind || report.kind === 'user') return null;
  return `${KINDS[report.kind]}: ${report.targetTitle ?? 'already removed'}`;
}

export function reasonText(reason: ReportReason): string {
  return REASONS[reason] ?? 'Something else';
}

/** "Reported by @mila, harassment". */
export function reportedByLine(report: Pick<AdminReport, 'reporter' | 'reason'>): string {
  return `Reported by @${report.reporter.handle}, ${reasonText(report.reason).toLowerCase()}`;
}

/** "3 open reports on this account"; nothing for the only one. */
export function openReportsLine(openReports: number): string | null {
  if (openReports <= 1) return null;
  return `${openReports} open reports on this account`;
}
