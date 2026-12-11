import assert from 'node:assert/strict';
import { test } from 'node:test';
import { hostAccessOf, hostRouteDecision } from '../../components/host/host-access.ts';

test('roles decide the access to the host area', () => {
  assert.equal(hostAccessOf(null), 'none');
  assert.equal(hostAccessOf(['Host']), 'host');
  assert.equal(hostAccessOf(['Admin']), 'host');
  assert.equal(hostAccessOf(['Door']), 'door');
  assert.equal(hostAccessOf(['Door', 'Host']), 'host');
  assert.equal(hostAccessOf([]), 'guest');
});

test('the host sign-in is always shown', () => {
  for (const access of ['host', 'door', 'guest', 'none']) {
    assert.equal(hostRouteDecision(access, ['admin', 'login']), 'show');
  }
});

test('a guest arriving by a link never sees host screens', () => {
  assert.equal(hostRouteDecision('guest', ['admin', '(tabs)']), 'not-for-guests');
  assert.equal(hostRouteDecision('guest', ['admin', 'party-bookings']), 'not-for-guests');
  assert.equal(hostRouteDecision('none', ['admin', 'create']), 'to-sign-in');
});

test('a door login gets the scanner and nothing else', () => {
  assert.equal(hostRouteDecision('door', ['admin', '(tabs)', 'scan']), 'show');
  assert.equal(hostRouteDecision('door', ['admin', '(tabs)']), 'to-scanner');
  assert.equal(hostRouteDecision('door', ['admin', 'door-staff']), 'to-scanner');
  assert.equal(hostRouteDecision('host', ['admin', 'door-staff']), 'show');
});
