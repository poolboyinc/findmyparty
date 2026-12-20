// Applying to host and the admin's review of it (components/host/host-application.ts).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  EMPTY_DRAFT,
  HOST_ROW_COPY,
  applicantFacts,
  checkApplication,
  checkOnboard,
  distanceText,
  draftFromApplication,
  hostRowState,
  instagramHandle,
  instagramUrl,
  isInReview,
  lineupSummary,
  roleLabel,
  telUrl,
  toApplicationInput,
  toOnboardInput,
  tokenMissesHostRole,
} from '../../components/host/host-application.ts';

const place = { latitude: 42.4411, longitude: 19.2634, ring: null };
const filled = { ...EMPTY_DRAFT, venueName: ' Kula ', place, role: 'owner', phone: '+382 67 123 456' };

test('an empty form says what is missing', () => {
  assert.deepEqual(checkApplication(EMPTY_DRAFT), {
    venueName: 'Add the venue name.',
    place: 'Tap your building on the map.',
    role: 'Pick your role.',
    phone: 'Add a phone number.',
  });
});

test('a filled form passes', () => {
  assert.deepEqual(checkApplication(filled), {});
  assert.deepEqual(checkApplication({ ...filled, instagram: '@kula.club', capacity: '300' }), {});
});

test('a phone number needs digits and nothing else', () => {
  assert.equal(checkApplication({ ...filled, phone: 'call me' }).phone, 'That does not look like a phone number.');
  assert.equal(checkApplication({ ...filled, phone: '123' }).phone, 'That does not look like a phone number.');
  assert.equal(checkApplication({ ...filled, phone: '(067) 123-456' }).phone, undefined);
});

test('instagram and capacity are optional but must make sense', () => {
  assert.equal(checkApplication({ ...filled, instagram: 'not a handle!' }).instagram, 'Just the handle, e.g. @kula.club');
  assert.equal(checkApplication({ ...filled, capacity: 'lots' }).capacity, 'A number of guests, e.g. 300.');
  assert.equal(checkApplication({ ...filled, capacity: '0' }).capacity, 'A number of guests, e.g. 300.');
});

test('the request body is trimmed, with empty optional fields as null', () => {
  assert.deepEqual(toApplicationInput({ ...filled, instagram: 'https://instagram.com/kula.club/', capacity: ' 300 ', nights: ' Fri, Sat ' }), {
    venueName: 'Kula',
    latitude: 42.4411,
    longitude: 19.2634,
    address: null,
    role: 'owner',
    phone: '+382 67 123 456',
    instagram: 'kula.club',
    nights: 'Fri, Sat',
    capacity: 300,
    note: null,
  });
  assert.throws(() => toApplicationInput(EMPTY_DRAFT));
});

test('applying again starts from the last answers', () => {
  const draft = draftFromApplication({
    id: 'a', status: 'rejected', venueName: 'Kula', latitude: 42, longitude: 19, address: null, citySlug: 'podgorica',
    role: 'manager', phone: '067', instagram: 'kula', nights: null, capacity: 250, note: null, rejectReason: 'x',
    createdAt: '', reviewedAt: null,
  });
  assert.equal(draft.venueName, 'Kula');
  assert.deepEqual(draft.place, { latitude: 42, longitude: 19, ring: null });
  assert.equal(draft.role, 'manager');
  assert.equal(draft.instagram, '@kula');
  assert.equal(draft.capacity, '250');
  assert.equal(draft.nights, '');
});

test('instagram handles, links and phone links', () => {
  assert.equal(instagramHandle('@kula.club'), 'kula.club');
  assert.equal(instagramHandle('www.instagram.com/kula_club?igsh=1'), 'kula_club');
  assert.equal(instagramHandle('two words'), null);
  assert.equal(instagramUrl('@kula'), 'https://instagram.com/kula');
  assert.equal(instagramUrl(null), null);
  assert.equal(telUrl('+382 67 123-456'), 'tel:+38267123456');
  assert.equal(telUrl('067 123'), 'tel:067123');
  assert.equal(telUrl(''), null);
});

test('the row on Me follows the roles and the application', () => {
  assert.equal(hostRowState(['Host'], undefined), 'host');
  assert.equal(hostRowState(['Admin'], null), 'host');
  assert.equal(hostRowState(['Door'], null), 'host');
  assert.equal(hostRowState([], undefined), null);
  assert.equal(hostRowState([], null), 'apply');
  assert.equal(hostRowState([], { status: 'pending' }), 'pending');
  assert.equal(hostRowState([], { status: 'rejected' }), 'rejected');
  assert.equal(hostRowState([], { status: 'approved' }), 'host');
  assert.equal(HOST_ROW_COPY.apply.label, 'Host on FindMyParty');
  assert.equal(HOST_ROW_COPY.apply.detail, 'Run a venue? Put it on the map.');
  assert.equal(HOST_ROW_COPY.pending.label, 'Application in review');
  assert.equal(HOST_ROW_COPY.host.label, 'Switch to host');
});

test('a token issued before approval is behind the account', () => {
  assert.equal(tokenMissesHostRole([], ['Host']), true);
  assert.equal(tokenMissesHostRole(null, ['Admin']), true);
  assert.equal(tokenMissesHostRole(['Host'], ['Host']), false);
  assert.equal(tokenMissesHostRole([], []), false);
});

test('onboarding a host needs a person, a name, a building and an address', () => {
  assert.deepEqual(checkOnboard({ venueName: '', place: null, address: ' ' }, false), {
    user: 'Pick the person who runs it.',
    venueName: 'Add the venue name.',
    place: 'Tap the building on the map.',
    address: 'Add the street address.',
  });
  const draft = { venueName: ' Kula ', place, address: ' Slobode 1 ' };
  assert.deepEqual(checkOnboard(draft, true), {});
  assert.deepEqual(toOnboardInput(draft), { venueName: 'Kula', address: 'Slobode 1', latitude: 42.4411, longitude: 19.2634 });
});

test('the admin card words', () => {
  assert.equal(roleLabel('promoter'), 'Promoter');
  assert.equal(roleLabel(undefined), 'Not given');
  assert.equal(distanceText(40.4), '40 m');
  assert.equal(distanceText(1234), '1.2 km');
  assert.equal(applicantFacts({ nights: 'Fri, Sat', capacity: 300 }), 'Fri, Sat, about 300 guests');
  assert.equal(applicantFacts({ nights: null, capacity: null }), null);
  assert.equal(lineupSummary({ lineupText: 'Lena K, DJ P' }), 'Lena K, DJ P');
  assert.equal(lineupSummary({ acts: [{ name: 'Lena K' }, { name: ' ' }, { name: 'Mo' }] }), 'Lena K, Mo');
  assert.equal(lineupSummary({}), null);
});

test('in review is read whichever way the server writes it', () => {
  assert.equal(isInReview('InReview'), true);
  assert.equal(isInReview('inReview'), true);
  assert.equal(isInReview('Published'), false);
  assert.equal(isInReview(undefined), false);
});
