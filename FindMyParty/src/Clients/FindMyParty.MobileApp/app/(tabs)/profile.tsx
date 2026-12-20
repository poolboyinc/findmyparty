import { useCallback, useEffect, useReducer, useRef, useState } from 'react';
import { RefreshControl, ScrollView, StyleSheet, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useFocusEffect } from '@react-navigation/native';
import { router } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
import { NightId } from '@/components/account/night-id';
import { SignInWall } from '@/components/account/sign-in-wall';
import { YourSound } from '@/components/account/your-sound';
import { PressableScale } from '@/components/afterglow/motion';
import { Failed, Loading } from '@/components/afterglow/state';
import { Display } from '@/components/afterglow/text';
import { BadgeRow } from '@/components/glow/badges';
import { HOST_ROW_COPY, hostRowState, tokenMissesHostRole } from '@/components/host/host-application';
import { Icon } from '@/components/ui/icon';
import { PrimaryButton } from '@/components/ui/primary-button';
import { SettingRow } from '@/components/ui/setting-row';
import { routes } from '@/constants/routes';
import { useCatchUpHostRole, useMyHostApplication } from '@/hooks/hostApplications';
import { keys, useGlow, useProfile } from '@/hooks/queries';
import { useSignedIn } from '@/hooks/useSignedIn';
import { ApiError } from '@/services/api';
import { authService } from '@/services/authService';
import { colors, layout, radii, spacing, typography } from '@/theme';
import type { Me } from '@/types/api';

/** Signed out, this screen says what it holds and offers sign in; nothing here asks the server for the account. */
export default function ProfileScreen() {
  const signedIn = useSignedIn();
  if (signedIn === null) return <View style={signedOutStyles.holding} />;
  if (!signedIn) return <SignInWall kind="me" />;
  return <ProfileScreenSigned />;
}

/**
 * Me (S-18): a night ID, your sound, badges, and exactly three account rows. Everything else
 * (log out, delete account, help, notifications, city, edit profile) is behind the settings square.
 */
function ProfileScreenSigned() {
  const insets = useSafeAreaInsets();
  const profile = useProfile();
  const glow = useGlow();
  const [refreshing, setRefreshing] = useState(false);

  const { refetch: refetchProfile } = profile;
  const { refetch: refetchGlow } = glow;

  // react-native-screens v4 can hand a tab back unpainted; a render on focus repaints it
  // (same workaround as the other tabs). Coming back may follow a scan or a change on Friends.
  const [, repaint] = useReducer((n: number) => n + 1, 0);
  useFocusEffect(
    useCallback(() => {
      repaint();
      void refetchProfile({ cancelRefetch: false });
      void refetchGlow({ cancelRefetch: false });
    }, [refetchProfile, refetchGlow]),
  );

  const onRefresh = useCallback(async () => {
    setRefreshing(true);
    try {
      await Promise.all([refetchProfile(), refetchGlow()]);
    } finally {
      setRefreshing(false);
    }
  }, [refetchProfile, refetchGlow]);

  const me = profile.data;
  const signedOut = profile.error instanceof ApiError && profile.error.kind === 'signed_out';
  const tabBarRoom = insets.bottom + layout.floatingTabBarHeight + layout.floatingTabBarBottomOffset + spacing.base;

  return (
    <View style={styles.root}>
      <ScrollView
        contentContainerStyle={[styles.content, { paddingTop: insets.top + spacing.base, paddingBottom: tabBarRoom }]}
        showsVerticalScrollIndicator={false}
        refreshControl={me ? <RefreshControl refreshing={refreshing} onRefresh={onRefresh} tintColor={colors.labelSecondary} /> : undefined}
      >
        <View style={styles.header}>
          <Display size="lg" accessibilityRole="header">
            Me
          </Display>
          {me ? (
            <PressableScale
              onPress={() => router.push(routes.settings)}
              scaleTo={0.92}
              hitSlop={layout.hitSlop}
              style={styles.settings}
              accessibilityRole="button"
              accessibilityLabel="Settings"
            >
              <Icon sfSymbol="slider.horizontal.3" ionicon="options-outline" size={20} color={colors.label} />
            </PressableScale>
          ) : null}
        </View>

        {me ? (
          <MeBoard me={me} glow={glow} />
        ) : profile.isPending ? (
          <View style={styles.state}>
            <Loading />
          </View>
        ) : signedOut ? (
          <View style={styles.signedOut}>
            <Text style={styles.signedOutText}>Sign in to see your account</Text>
            <PrimaryButton label="Sign in" onPress={() => router.replace('/onboarding')} />
          </View>
        ) : (
          <View style={styles.state}>
            <Failed error={profile.error} onRetry={() => refetchProfile()} />
          </View>
        )}
      </ScrollView>
    </View>
  );
}

/**
 * The hosting row: apply, see the application, or switch to the host side. A Host, Admin or door login
 * switches; everyone else sees their application (loaded only for them).
 */
function HostRow({ me }: { me: Me }) {
  const client = useQueryClient();
  const hostRoles = hostRowState(me.roles, null) === 'host';
  const application = useMyHostApplication({ enabled: !hostRoles });
  // An application that failed to load still lets the user open the screen, which says why.
  const state = hostRowState(me.roles, application.isError ? null : application.data);
  const [switching, setSwitching] = useState(false);

  // Approved on another phone: the account read here may be older than the answer. Read it once more.
  const reread = useRef(false);
  const { refetch } = useProfile();
  useEffect(() => {
    if (application.data?.status === 'approved' && !hostRoles && !reread.current) {
      reread.current = true;
      void refetch();
    }
  }, [application.data?.status, hostRoles, refetch]);

  // The account is a host now but this phone's session predates it: renew it so the host side opens.
  useCatchUpHostRole(me.roles);

  if (!state) return null;
  const copy = HOST_ROW_COPY[state];

  const open = async () => {
    if (state !== 'host') {
      router.push(routes.hostApply);
      return;
    }
    if (switching) return;
    setSwitching(true);
    try {
      const token = await authService.getUserInfo().catch(() => null);
      if (tokenMissesHostRole(token?.roles, me.roles)) {
        await authService.refresh().catch(() => false);
        await client.invalidateQueries({ queryKey: keys.me });
      }
    } finally {
      setSwitching(false);
    }
    router.push(routes.admin);
  };

  return (
    <>
      <View style={styles.divider} />
      <SettingRow label={copy.label} detail={copy.detail} variant={state === 'host' ? 'accent' : 'default'} onPress={() => void open()} />
    </>
  );
}

function MeBoard({ me, glow }: { me: Me; glow: ReturnType<typeof useGlow> }) {
  const sharing = me.privacy.shareWithFriends;

  return (
    <>
      <View style={styles.first}>
        <NightId me={me} glow={glow.data} error={glow.isError ? glow.error : null} onRetry={() => glow.refetch()} />
      </View>

      {me.sound.length > 0 ? (
        <>
          <Text style={styles.section} accessibilityRole="header">
            Your sound
          </Text>
          <YourSound shares={me.sound} />
        </>
      ) : null}

      {glow.data ? (
        <>
          <Text style={styles.section} accessibilityRole="header">
            Badges
          </Text>
          <BadgeRow badges={glow.data.badges} />
        </>
      ) : null}

      <Text style={styles.section} accessibilityRole="header">
        Account
      </Text>
      <View style={styles.group}>
        <SettingRow label="Saved venues and parties" onPress={() => router.push(routes.saved)} />
        <View style={styles.divider} />
        <SettingRow
          label="Show me on friends' maps"
          value={sharing ? 'On' : 'Off'}
          showChevron={false}
          onPress={() => router.push(routes.friends)}
        />
        <HostRow me={me} />
      </View>
    </>
  );
}

const SETTINGS_SIZE = layout.minTouchTarget;

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.bg,
  },
  content: {
    flexGrow: 1,
    paddingHorizontal: layout.screenMargin,
  },
  header: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: spacing.md,
  },
  settings: {
    width: SETTINGS_SIZE,
    height: SETTINGS_SIZE,
    borderRadius: radii.card + 1,
    backgroundColor: colors.surfaceElevated,
    alignItems: 'center',
    justifyContent: 'center',
  },
  first: {
    marginTop: spacing.md,
  },
  section: {
    ...typography.subheadline,
    fontWeight: '600',
    color: colors.labelSecondary,
    marginTop: spacing.lg,
    marginBottom: spacing.sm,
  },
  group: {
    backgroundColor: colors.surface,
    borderRadius: radii.card,
    overflow: 'hidden',
  },
  divider: {
    height: StyleSheet.hairlineWidth,
    backgroundColor: colors.separator,
    marginHorizontal: spacing.lg,
  },
  state: {
    minHeight: 200,
    justifyContent: 'center',
  },
  signedOut: {
    gap: spacing.base,
    paddingTop: spacing.xl,
  },
  signedOutText: {
    ...typography.body,
    color: colors.labelSecondary,
  },
});

const signedOutStyles = StyleSheet.create({
  holding: {
    flex: 1,
    backgroundColor: colors.bg,
  },
});
