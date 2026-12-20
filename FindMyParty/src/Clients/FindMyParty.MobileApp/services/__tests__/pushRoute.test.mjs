import { test } from 'node:test';
import assert from 'node:assert/strict';
import { pushRoute } from '../../components/app/push-route.ts';
import { SIGNS_SELF_SERVE } from '../../constants/signs.ts';

test('pass pushes open the Pass tab', () => {
  assert.equal(pushRoute({ type: 'scanned', bookingId: 'b1' }), '/(tabs)/pass');
  assert.equal(pushRoute({ type: 'hold_ending', bookingId: 'b1' }), '/(tabs)/pass');
  assert.equal(pushRoute({ type: 'guest_pass_claimed', bookingId: 'b1' }), '/(tabs)/pass');
});

test('a new party from a followed venue opens the party', () => {
  assert.equal(pushRoute({ type: 'party_published', partyId: 'p-1', venueId: 'v' }), '/party/p-1');
  assert.equal(pushRoute({ type: 'party_published' }), null);
});

test('friend pushes open Friends', () => {
  for (const type of ['friend_request', 'friend_accepted', 'referral']) {
    assert.equal(pushRoute({ type, userId: 'u' }), '/friends');
  }
});

test('the recap opens that night', () => {
  assert.equal(pushRoute({ type: 'recap_ready', date: '2026-11-13' }), '/night/2026-11-13');
  assert.equal(pushRoute({ type: 'recap_ready', date: 'yesterday' }), null);
});

test('a reviewed sign opens Promote', () => {
  // Promote is off while hosts cannot book their own signs (constants/signs.ts).
  assert.equal(pushRoute({ type: 'sign_reviewed', signId: 's' }), SIGNS_SELF_SERVE ? '/admin/promote' : '/admin');
  assert.equal(pushRoute({ type: 'party_cancelled', partyId: 'p' }), '/(tabs)/pass');
  assert.equal(pushRoute({ type: 'report_filed' }), '/admin/review');
});

test('host applications and party review', () => {
  assert.equal(pushRoute({ type: 'host_application_filed', applicationId: 'a' }), '/admin/review');
  assert.equal(pushRoute({ type: 'party_review_needed', partyId: 'p' }), '/admin/review');
  assert.equal(pushRoute({ type: 'host_application_approved' }), '/admin');
  assert.equal(pushRoute({ type: 'host_application_rejected' }), '/host-apply');
  assert.equal(pushRoute({ type: 'party_review_approved', partyId: 'p' }), '/admin/manage');
  assert.equal(pushRoute({ type: 'party_review_rejected', partyId: 'p', reason: 'x' }), '/admin/manage');
});

test('anything else goes nowhere', () => {
  assert.equal(pushRoute({ type: 'something_new' }), null);
  assert.equal(pushRoute({}), null);
  assert.equal(pushRoute(null), null);
  assert.equal(pushRoute('scanned'), null);
});
