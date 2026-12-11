// Dates and times on the Glow screens, on the city's clock. Pure, tested in services/__tests__/perkRows.test.mjs.
import { cityClock, cityDate, cityInstant, cityParts, MONTHS, NIGHT_ENDS_AT_HOUR, WEEKDAYS } from '../../services/cityTime.ts';

/** "Fri 6 Nov" for a night's date as the server writes it (`YYYY-MM-DD`, the night's date in the city). */
export function nightLabel(date: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(date);
  if (!match) return date;
  // A calendar day, not a moment: read in UTC so no time zone can move it across midnight.
  const day = new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])));
  return `${WEEKDAYS[day.getUTCDay()]} ${day.getUTCDate()} ${MONTHS[day.getUTCMonth()]}`;
}

/** "23:00" on the city's clock, from an ISO date. Empty when it cannot be read. */
export function clockTime(iso: string | null | undefined): string {
  if (!iso) return '';
  return cityClock(iso);
}

/**
 * Until when a claim code is good: "Good until 03:00" on the same night, "Good until Sat 7 Nov, 03:00" later.
 * Null when it cannot be read.
 */
export function goodUntil(expiresAt: string | null | undefined, now: Date): string | null {
  if (!expiresAt) return null;
  const until = new Date(expiresAt);
  if (Number.isNaN(until.getTime())) return null;
  const time = clockTime(expiresAt);
  // A code that runs out before 06:00 tomorrow (city time) is still tonight's.
  const today = cityParts(now);
  const endOfTonight = today ? cityInstant(today.year, today.month, today.day + 1, NIGHT_ENDS_AT_HOUR) : NaN;
  if (until.getTime() <= endOfTonight) return `Good until ${time}`;
  return `Good until ${cityDate(until)}, ${time}`;
}
