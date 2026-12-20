import { useEffect, useState } from 'react';
import { Alert, StyleSheet, View } from 'react-native';
import { Stack, router, useSegments } from 'expo-router';
import { hostSignInRoute } from '@/services/lastSignIn';
import { Loading } from '@/components/afterglow/state';
import { hostAccessOf, hostRouteDecision, type HostAccess } from '@/components/host/host-access';
import { keys } from '@/hooks/queries';
import { authService } from '@/services/authService';
import { queryClient } from '@/services/queryClient';
import { colors } from '@/theme';

/**
 * Host stack. Hosts come in from Me ("Switch to host", their own account); door logins through
 * `/admin/login` ("Door staff sign in" on the welcome). `/admin` resolves to the `(tabs)` group (Live, Parties, Scan, Promote,
 * Venue): the post-login target. `party-bookings`, `door-staff` and `review`
 * push normally; `create` is presented as a modal, opened by the "+" in the
 * Parties header, so it slides up over the tabs rather than navigating away from
 * them. `edit` is likewise a modal, reached only from the Parties tab's per-draft
 * action menu, and `sign-artwork` is the modal behind "Your sign" on Promote.
 *
 * NOTE: there is intentionally no `app/admin/index.tsx` — it would collide with
 * `app/admin/(tabs)/index.tsx` (both map to `/admin`) and was the cause of a
 * post-login redirect landing on a dead "Jump In" splash instead of the host tabs.
 *
 * The role gate is here, for every host screen at once: someone arriving by a link sees nothing of the host
 * area until the session's roles are read (from the token, so it works with no signal). No session goes to
 * the host sign-in, a guest account is told this is for hosts and sent back, and a door login only gets the
 * scanner.
 */
export default function AdminLayout() {
  const segments = useSegments();
  const onSignIn = segments[1] === 'login';
  const [access, setAccess] = useState<HostAccess | null>(null);

  // Read again each time the sign-in screen is left: that is when the account may have changed.
  useEffect(() => {
    if (onSignIn) return;
    let cancelled = false;
    setAccess(null);
    const read = () =>
      authService
        .getUserInfo()
        .catch(() => null)
        .then((info) => hostAccessOf(info ? (info.roles ?? []) : null));
    void read().then(async (first) => {
      let next = first;
      if (first === 'guest') {
        // Approved as a host since this session began: the token predates the role. Renew it once and
        // read again before turning the user away. The host screens below re-read when `keys.me` changes.
        const renewed = await authService.refresh().catch(() => false);
        if (renewed) {
          next = await read();
          void queryClient.invalidateQueries({ queryKey: keys.me });
        }
      }
      if (!cancelled) setAccess(next);
    });
    return () => {
      cancelled = true;
    };
  }, [onSignIn]);

  const decision = access === null ? null : hostRouteDecision(access, segments);
  useEffect(() => {
    if (decision === 'to-sign-in') void hostSignInRoute().then((to) => router.replace(to));
    else if (decision === 'to-scanner') router.replace('/admin/scan');
    else if (decision === 'not-for-guests') {
      Alert.alert('For hosts only', 'This part of FindMyParty is for venues and their door staff.', [
        { text: 'OK', onPress: () => router.dismissTo('/(tabs)') },
      ]);
    }
  }, [decision]);

  const covered = !onSignIn && decision !== 'show';

  return (
    <View style={styles.root}>
      <HostStack />
      {covered ? (
        <View style={[StyleSheet.absoluteFill, styles.cover]}>
          <Loading />
        </View>
      ) : null}
    </View>
  );
}

function HostStack() {
  return (
    <Stack screenOptions={{ headerShown: false }}>
      <Stack.Screen name="login" />
      <Stack.Screen name="(tabs)" />
      <Stack.Screen name="party-bookings" />
      <Stack.Screen name="door-staff" />
      <Stack.Screen name="review" />
      <Stack.Screen name="onboard-host" />
      <Stack.Screen name="create" options={{ presentation: 'modal' }} />
      <Stack.Screen name="edit" options={{ presentation: 'modal' }} />
      <Stack.Screen name="sign-artwork" options={{ presentation: 'modal' }} />
    </Stack>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.bg,
  },
  cover: {
    backgroundColor: colors.bg,
  },
});
