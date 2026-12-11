import { Alert, StyleSheet, View } from 'react-native';
import { router } from 'expo-router';
import * as Haptics from 'expo-haptics';
import { emailSupport } from '@/components/account/support';
import { routes } from '@/constants/routes';
import { authService, doorScansWaiting } from '@/services/authService';
import { queryClient } from '@/services/queryClient';
import { spacing } from '@/theme';
import { PlainRow } from './plain-row';

/**
 * Signs out and forgets everything this account loaded, then goes to the host sign-in. Door scans made with
 * no signal and not sent yet are deleted with the rest, so the question says how many first.
 */
export async function confirmSignOut() {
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
          router.replace('/admin/login');
        }
      },
    },
  ]);
}

type Props = {
  /** The platform admin also gets "Platform review". */
  admin?: boolean;
};

/** The bottom of the Venue tab: support, the guest app, signing out, and for an admin the review screen. */
export function AccountRows({ admin = false }: Props) {
  return (
    <View style={styles.rows}>
      {admin ? <PlainRow label="Platform review" onPress={() => router.push(routes.review)} /> : null}
      <PlainRow label="Help and support" onPress={() => emailSupport()} />
      <PlainRow label="Back to the guest app" onPress={() => router.replace('/(tabs)')} />
      <PlainRow label="Sign out" onPress={confirmSignOut} destructive />
    </View>
  );
}

const styles = StyleSheet.create({
  rows: {
    marginTop: spacing.xl,
  },
});
