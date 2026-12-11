// Clock and calendar in the city's own time zone, whatever zone the phone is set to. A party at 23:00 in
// Podgorica is "23:00" on a phone still on London time, and "Tonight" runs to six in the morning in the city.
// Pure (no React Native imports), tested in services/__tests__/cityTime.test.mjs.
//
// Hermes (React Native 0.81) has `Intl.DateTimeFormat` with the `timeZone` option and `formatToParts` on iOS
// and Android. Should an engine refuse the zone anyway, the city's own rule (EU summer time) is used instead.

/** Every city in the app is in Montenegro. */
export const CITY_TIME_ZONE = 'Europe/Podgorica';

export const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'] as const;
export const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'] as const;

const MINUTE_MS = 60_000;
const HOUR_MS = 60 * MINUTE_MS;
const DAY_MS = 24 * HOUR_MS;
/** A night runs until six in the morning, so a party that starts at 00:30 is still "tonight". */
export const NIGHT_ENDS_AT_HOUR = 6;

/** A moment as the city's wall clock shows it. `month` is 1–12, `weekday` 0 (Sunday) to 6. */
export interface CityParts {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
  weekday: number;
}

type Instant = string | number | Date;

function toMs(at: Instant): number {
  if (at instanceof Date) return at.getTime();
  if (typeof at === 'number') return at;
  return Date.parse(at);
}

/** Last Sunday of a month, as a UTC day of the month. */
function lastSunday(year: number, monthIndex: number): number {
  const last = new Date(Date.UTC(year, monthIndex + 1, 0));
  return last.getUTCDate() - last.getUTCDay();
}

/**
 * The city's offset from UTC by the EU rule: +1, and +2 from 01:00 UTC on the last Sunday of March to 01:00 UTC
 * on the last Sunday of October. Used only when the engine cannot do the zone itself.
 */
export function ruleOffsetMs(ms: number): number {
  const year = new Date(ms).getUTCFullYear();
  const summerFrom = Date.UTC(year, 2, lastSunday(year, 2), 1);
  const summerTo = Date.UTC(year, 9, lastSunday(year, 9), 1);
  return ms >= summerFrom && ms < summerTo ? 2 * HOUR_MS : HOUR_MS;
}

const formatters = new Map<string, Intl.DateTimeFormat | null>();

function formatterFor(timeZone: string): Intl.DateTimeFormat | null {
  if (formatters.has(timeZone)) return formatters.get(timeZone) ?? null;
  let formatter: Intl.DateTimeFormat | null = null;
  try {
    formatter = new Intl.DateTimeFormat('en-US', {
      timeZone,
      year: 'numeric',
      month: 'numeric',
      day: 'numeric',
      hour: 'numeric',
      minute: 'numeric',
      hourCycle: 'h23',
    });
    if (typeof formatter.formatToParts !== 'function') formatter = null;
  } catch {
    formatter = null;
  }
  formatters.set(timeZone, formatter);
  return formatter;
}

/** The zone's offset from UTC at `ms`, to the minute. */
function offsetMs(ms: number, timeZone: string): number {
  const formatter = formatterFor(timeZone);
  if (!formatter) return ruleOffsetMs(ms);
  const fields: Record<string, number> = {};
  let dayPeriod: string | null = null;
  for (const part of formatter.formatToParts(new Date(ms))) {
    if (part.type === 'dayPeriod') dayPeriod = part.value.toUpperCase();
    else if (part.type !== 'literal') fields[part.type] = Number(part.value);
  }
  // Some engines write midnight as "24" even in a 23-hour clock; an engine that ignores `hourCycle` writes a
  // 12-hour clock with AM/PM, which is turned back into 0–23 here.
  let hour = fields.hour % 24;
  if (dayPeriod?.startsWith('P') && hour < 12) hour += 12;
  if (dayPeriod?.startsWith('A') && hour === 12) hour = 0;
  const wall = Date.UTC(fields.year, fields.month - 1, fields.day, hour, fields.minute);
  if (!Number.isFinite(wall)) return ruleOffsetMs(ms);
  return wall - Math.floor(ms / MINUTE_MS) * MINUTE_MS;
}

/** The city's wall clock at a moment, or null when the moment cannot be read. */
export function cityParts(at: Instant, timeZone: string = CITY_TIME_ZONE): CityParts | null {
  const ms = toMs(at);
  if (!Number.isFinite(ms)) return null;
  const wall = new Date(ms + offsetMs(ms, timeZone));
  return {
    year: wall.getUTCFullYear(),
    month: wall.getUTCMonth() + 1,
    day: wall.getUTCDate(),
    hour: wall.getUTCHours(),
    minute: wall.getUTCMinutes(),
    weekday: wall.getUTCDay(),
  };
}

/**
 * The moment the city's clock shows `hour:minute` on `year-month-day`. Out-of-range days and months roll over
 * (day 32 is the first of the next month). Safe across the clock changes: a time skipped in spring is read as
 * an hour later (02:30 becomes 03:30), and a time that happens twice in autumn is the first of the two.
 */
export function cityInstant(
  year: number,
  month: number,
  day: number,
  hour = 0,
  minute = 0,
  timeZone: string = CITY_TIME_ZONE,
): number {
  const wall = Date.UTC(year, month - 1, day, hour, minute);
  const before = wall - offsetMs(wall - DAY_MS, timeZone);
  const after = wall - offsetMs(wall + DAY_MS, timeZone);
  const shows = (ms: number) => ms + offsetMs(ms, timeZone) === wall;
  const fits = [before, after].filter(shows);
  if (fits.length > 0) return Math.min(...fits);
  return before; // in the spring gap: the zone's earlier offset moves it forward
}

const two = (n: number) => String(n).padStart(2, '0');

/** "23:00" on the city's clock. Empty when the moment cannot be read. */
export function cityClock(at: Instant): string {
  const p = cityParts(at);
  return p ? `${two(p.hour)}:${two(p.minute)}` : '';
}

/** "Fri". */
export function cityWeekday(at: Instant): string {
  const p = cityParts(at);
  return p ? WEEKDAYS[p.weekday] : '';
}

/** "Fri 13". */
export function cityShortDate(at: Instant): string {
  const p = cityParts(at);
  return p ? `${WEEKDAYS[p.weekday]} ${p.day}` : '';
}

/** "Fri 13 Nov". */
export function cityDate(at: Instant): string {
  const p = cityParts(at);
  return p ? `${WEEKDAYS[p.weekday]} ${p.day} ${MONTHS[p.month - 1]}` : '';
}

/** "2026-11-13": the city's calendar date. Empty when the moment cannot be read. */
export function cityDateKey(at: Instant): string {
  const p = cityParts(at);
  return p ? `${p.year}-${two(p.month)}-${two(p.day)}` : '';
}

/** The city's calendar date as a day count, so two moments can be compared by day: tomorrow is one more. */
export function cityDayNumber(at: Instant): number {
  const p = cityParts(at);
  return p ? Math.round(Date.UTC(p.year, p.month - 1, p.day) / DAY_MS) : NaN;
}

/** The night a moment belongs to: before six in the morning counts as the night before. */
export function cityNightParts(at: Instant): CityParts | null {
  const ms = toMs(at);
  if (!Number.isFinite(ms)) return null;
  const p = cityParts(ms);
  if (!p) return null;
  if (p.hour >= NIGHT_ENDS_AT_HOUR) return p;
  const prev = new Date(Date.UTC(p.year, p.month - 1, p.day - 1));
  return { ...p, year: prev.getUTCFullYear(), month: prev.getUTCMonth() + 1, day: prev.getUTCDate(), weekday: prev.getUTCDay() };
}

/** When the night that `now` belongs to ends: the next six in the morning on the city's clock. */
export function cityNightEnd(now: number): number {
  const p = cityParts(now);
  if (!p) return NaN;
  return cityInstant(p.year, p.month, p.day + (p.hour >= NIGHT_ENDS_AT_HOUR ? 1 : 0), NIGHT_ENDS_AT_HOUR);
}
