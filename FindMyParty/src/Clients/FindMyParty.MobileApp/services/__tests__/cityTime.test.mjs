// Run with: npm test. Also holds with any TZ, e.g. `TZ=America/New_York npm test`: the city's clock never moves.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  CITY_TIME_ZONE,
  cityClock,
  cityDate,
  cityDateKey,
  cityDayNumber,
  cityInstant,
  cityNightEnd,
  cityNightParts,
  cityParts,
  cityShortDate,
  cityWeekday,
  ruleOffsetMs,
} from '../cityTime.ts';
import { matchesFilter } from '../../components/finding/feed.ts';
import { dayText, timeText } from '../../components/finding/format.ts';
import { partyHours } from '../../components/admin/party-input.ts';

const iso = (ms) => new Date(ms).toISOString();

test('the city is Podgorica', () => {
  assert.equal(CITY_TIME_ZONE, 'Europe/Podgorica');
});

test('the wall clock is the city one: UTC+1 in winter, UTC+2 in summer', () => {
  assert.equal(cityClock('2026-11-13T22:00:00Z'), '23:00');
  assert.equal(cityClock('2026-07-10T22:00:00Z'), '00:00');
  assert.deepEqual(cityParts('2026-07-10T22:15:00Z'), { year: 2026, month: 7, day: 11, hour: 0, minute: 15, weekday: 6 });
  assert.equal(cityDate('2026-07-10T22:15:00Z'), 'Sat 11 Jul');
  assert.equal(cityShortDate('2026-11-13T22:00:00Z'), 'Fri 13');
  assert.equal(cityWeekday('2026-11-13T23:30:00Z'), 'Sat');
  assert.equal(cityDateKey('2026-12-31T23:30:00Z'), '2027-01-01');
});

test('what cannot be read is empty, not a crash', () => {
  assert.equal(cityParts('nonsense'), null);
  assert.equal(cityClock('nonsense'), '');
  assert.equal(cityDate(NaN), '');
  assert.ok(Number.isNaN(cityDayNumber('nonsense')));
});

test('spring forward (last Sunday of March): 02:00 to 03:00', () => {
  assert.equal(cityClock('2026-03-29T00:59:00Z'), '01:59');
  assert.equal(cityClock('2026-03-29T01:00:00Z'), '03:00');
  assert.equal(iso(cityInstant(2026, 3, 29, 1, 30)), '2026-03-29T00:30:00.000Z');
  assert.equal(iso(cityInstant(2026, 3, 29, 4, 0)), '2026-03-29T02:00:00.000Z');
  // 02:30 never happens that night: it is read as an hour later.
  assert.equal(iso(cityInstant(2026, 3, 29, 2, 30)), '2026-03-29T01:30:00.000Z');
});

test('fall back (last Sunday of October): 03:00 back to 02:00', () => {
  assert.equal(cityClock('2026-10-25T00:30:00Z'), '02:30');
  assert.equal(cityClock('2026-10-25T01:30:00Z'), '02:30');
  // 02:30 happens twice: the first one.
  assert.equal(iso(cityInstant(2026, 10, 25, 2, 30)), '2026-10-25T00:30:00.000Z');
  assert.equal(iso(cityInstant(2026, 10, 25, 3, 0)), '2026-10-25T02:00:00.000Z');
  assert.equal(iso(cityInstant(2026, 10, 24, 23, 0)), '2026-10-24T21:00:00.000Z');
});

test('building a moment rolls over days and months, and reads back the same', () => {
  assert.equal(iso(cityInstant(2026, 11, 31, 22, 0)), '2026-12-01T21:00:00.000Z');
  for (const [y, m, d, h, min] of [[2026, 1, 1, 0, 0], [2026, 6, 15, 23, 59], [2027, 3, 28, 5, 0], [2027, 10, 31, 6, 0]]) {
    assert.deepEqual(
      (({ year, month, day, hour, minute }) => [year, month, day, hour, minute])(cityParts(cityInstant(y, m, d, h, min))),
      [y, m, d, h, min],
    );
  }
});

test('the night ends at six in the city, also on the nights the clocks change', () => {
  // Sat 28 Mar 2026, 23:00: the night ends Sunday 06:00 summer time.
  assert.equal(iso(cityNightEnd(Date.parse('2026-03-28T22:00:00Z'))), '2026-03-29T04:00:00.000Z');
  // Sat 24 Oct 2026, 23:00 summer time: the night ends Sunday 06:00 winter time.
  assert.equal(iso(cityNightEnd(Date.parse('2026-10-24T21:00:00Z'))), '2026-10-25T05:00:00.000Z');
  // 01:30 on Saturday still belongs to Friday night.
  const night = cityNightParts('2026-11-14T00:30:00Z');
  assert.deepEqual([night.year, night.month, night.day, night.weekday], [2026, 11, 13, 5]);
  assert.equal(iso(cityNightEnd(Date.parse('2026-11-14T00:30:00Z'))), '2026-11-14T05:00:00.000Z');
});

test('days are counted on the city calendar', () => {
  assert.equal(cityDayNumber('2026-11-13T23:30:00Z') - cityDayNumber('2026-11-13T12:00:00Z'), 1);
  assert.equal(cityDayNumber('2026-10-25T22:00:00Z') - cityDayNumber('2026-10-24T21:00:00Z'), 1); // 23:00 to 23:00 over the change
  assert.equal(cityDayNumber('2026-10-24T22:00:00Z') - cityDayNumber('2026-10-24T21:00:00Z'), 1); // 23:00 summer, then midnight
});

test('the rule used when an engine cannot do the zone agrees with Intl, hour by hour, for two years', () => {
  const formatter = new Intl.DateTimeFormat('en-US', { timeZone: CITY_TIME_ZONE, hour: 'numeric', minute: 'numeric', hourCycle: 'h23' });
  for (let ms = Date.UTC(2026, 0, 1); ms < Date.UTC(2028, 0, 1); ms += 60 * 60_000) {
    const intl = formatter.format(new Date(ms));
    const wall = new Date(ms + ruleOffsetMs(ms));
    const rule = `${String(wall.getUTCHours()).padStart(2, '0')}:${String(wall.getUTCMinutes()).padStart(2, '0')}`;
    assert.equal(rule, intl, new Date(ms).toISOString());
  }
});

test('the weekend runs to six on Monday morning even when the clocks go back on Sunday', () => {
  const friday = Date.parse('2026-10-23T18:00:00Z'); // Fri 20:00 in the city
  const party = (startsAt, endsAt) => ({ startsAt, endsAt });
  // Mon 26 Oct 05:30 winter time is 04:30 UTC: still the weekend.
  assert.equal(matchesFilter(party('2026-10-26T04:30:00Z', '2026-10-26T07:00:00Z'), 'Weekend', friday), true);
  assert.equal(matchesFilter(party('2026-10-26T05:30:00Z', '2026-10-26T08:00:00Z'), 'Weekend', friday), false);
});

test('feed words are the city clock: a party at 23:00 in Podgorica', () => {
  const now = Date.parse('2026-11-13T19:00:00Z'); // Fri 20:00 in the city
  const p = { startsAt: '2026-11-13T22:00:00Z', endsAt: '2026-11-14T03:00:00Z' };
  assert.equal(timeText(p.startsAt), '23:00');
  assert.equal(dayText(p, now), 'Tonight');
  assert.equal(dayText({ startsAt: '2026-11-14T00:30:00Z', endsAt: '2026-11-14T04:00:00Z' }, now), 'Tonight');
  assert.equal(dayText({ startsAt: '2026-11-14T22:00:00Z', endsAt: '2026-11-15T03:00:00Z' }, now), 'Tomorrow');
});

test('a host party across the autumn clock change ends at 04:00 winter time', () => {
  const { startsAt, endsAt } = partyHours({
    day: new Date(2026, 9, 24),
    start: { hours: 22, minutes: 0 },
    end: { hours: 4, minutes: 0 },
  });
  assert.equal(startsAt.toISOString(), '2026-10-24T20:00:00.000Z');
  assert.equal(endsAt.toISOString(), '2026-10-25T03:00:00.000Z');
});
