import { Alert, StyleSheet, View } from 'react-native';
import { router } from 'expo-router';
import * as Haptics from 'expo-haptics';
import { emailSupport } from '@/components/account/support';
import { routes } from '@/constants/routes';
import { authService, doorScansWaiting } from '@/services/authService';
import { forgetPendingLink } from '@/services/pendingLink';
import { queryClient } from '@/services/queryClient';
import { spacing } from '@/theme';
import { PlainRow } from './plain-row';

/**
 * Signs out and forgets everything this account loaded, then goes to the door sign-in (a door login) or the
 * welcome (a host, who signs in with their own account). Door scans made with no signal and not sent yet
 * are deleted with the rest, so the question says how many first.
 */
export async function confirmSignOut(then: '/admin/login' | '/onboarding' = '/admin/login') {
  Haptics.notificationAsync(Haptics.NotificationFeedbackType.Warning);
  const waiting = await doorScansWaiting();
  const message =
    waiting > 0
      ? `${waiting === 1 ? '1 offline scan' : `${waiting} offline scans`} not sent yet. Signing out deletes ${waiting === 1 ? 'it' : 'them'}. Wait for signal to send ${waiting === 1 ? 'it' : 'them'} first.`
      : 'You will need to sign in again.';
  Alert.alert('Sign out?', message, [
    { text: 'Cancel', style: 'cancel' },
    {
      text: 'Sign out',
      style: 'destructive',
      onPress: async () => {
        try {
          await authService.logout();
        } finally {
          // Nothing this account loaded may be shown to whoever signs in next.
          queryClient.clear();
          if (then === '/onboarding') {
            forgetPendingLink();
            if (router.canDismiss()) router.dismissAll();
          }
          router.replace(then);
        }
      },
    },
  ]);
}

type Props = {
  /** The platform admin also gets "Platform review". */
  admin?: boolean;
};

/**
 * Back to the guest side, still signed in: the host area is a screen on top of the guest tabs, so this
 * closes it onto Me (where "Switch to host" was). Opened some other way (a push), the tabs replace it.
 */
export function switchToGuest() {
  Haptics.selectionAsync();
  router.dismissTo(routes.meTab);
}

/**
 * The bottom of the Venue tab: support, the guest side, signing out, and for an admin the review screen.
 * Only hosts and admins see the Venue tab; a door login has "Sign out" on the scanner and nothing else.
 */
export function AccountRows({ admin = false }: Props) {
  return (
    <View style={styles.rows}>
      {admin ? <PlainRow label="Platform review" onPress={() => router.push(routes.review)} /> : null}
      <PlainRow label="Help and support" onPress={() => emailSupport()} />
      <PlainRow label="Switch to guest" onPress={switchToGuest} />
      <PlainRow label="Sign out" onPress={() => void confirmSignOut('/onboarding')} destructive />
    </View>
  );
}

const styles = StyleSheet.create({
  rows: {
    marginTop: spacing.xl,
  },
});
