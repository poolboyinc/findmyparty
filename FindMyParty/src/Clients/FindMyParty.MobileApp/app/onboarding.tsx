import { Ionicons } from '@expo/vector-icons';
import * as AppleAuthentication from 'expo-apple-authentication';
import * as Crypto from 'expo-crypto';
import * as Haptics from 'expo-haptics';
import { router } from 'expo-router';
import * as WebBrowser from 'expo-web-browser';
import { useEffect, useState } from 'react';
import { ActionSheetIOS, Alert, Image, Platform, Pressable, ScrollView, StyleSheet, Text, useWindowDimensions, View } from 'react-native';
import Animated, {
  useAnimatedStyle,
  useSharedValue,
  withRepeat,
  withSequence,
  withSpring,
  withTiming,
} from 'react-native-reanimated';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { outTonightLine } from '@/components/account/out-tonight';
import { FlatButton } from '@/components/account/provider-button';
import { useGoogleIdToken } from '@/components/account/use-google-sign-in';
import { springs, useReducedMotion } from '@/components/afterglow/motion';
import { Display } from '@/components/afterglow/text';
import { CityBackdrop } from '@/components/city/backdrop';
import { Scrim, type ScrimStop } from '@/components/first-run/scrim';
import { PrivacyUrl, TermsUrl } from '@/constants/legal';
import { routes } from '@/constants/routes';
import { enterApp } from '@/hooks/useAuth';
import { useHomeCity } from '@/hooks/useHomeCity';
import { externalSignInDetailed, type AppleExtras } from '@/services/authActions';
import { externalErrorText } from '@/services/authErrorText';
import { authService } from '@/services/authService';
import { rememberLink } from '@/services/pendingLink';
import { colors, display, layout, radii, spacing, typography } from '@/theme';

type Provider = 'apple' | 'google';

/** S-01: dark behind the logo, clear in the middle where the beams stand, dark again behind the buttons. */
const SCRIM: readonly ScrimStop[] = [
  [0, 0.86],
  [0.34, 0.8],
  [0.5, 0.1],
  [0.62, 0.2],
  [0.78, 0.96],
  [1, 0.96],
];

// The logo image has empty space around the mark. These are the mark's edges in the 873 px square,
// so the mark can be sized and placed by itself.
const MARK_TOP = 95 / 873;
const MARK_BOTTOM = 718 / 873;
/** The mock's 128 pt mark on a 286 pt wide screen, scaled to a phone. */
const MARK_HEIGHT = 173;

/** Apple's sign-in sheet rejects with this code when the user closes it. */
function isCancelled(error: unknown): boolean {
  return typeof error === 'object' && error !== null && (error as { code?: unknown }).code === 'ERR_REQUEST_CANCELED';
}

/** The rose dot before the live line; it breathes like the mock's, and holds still with Reduce Motion on. */
function LiveDot() {
  const reduceMotion = useReducedMotion();
  const glow = useSharedValue(1);
  useEffect(() => {
    glow.value = reduceMotion
      ? 1
      : withRepeat(withSequence(withTiming(0.35, { duration: 800 }), withTiming(1, { duration: 800 })), -1);
  }, [glow, reduceMotion]);
  const style = useAnimatedStyle(() => ({ opacity: glow.value }));
  return <Animated.View style={[styles.liveDot, style]} />;
}

export default function WelcomeScreen() {
  const insets = useSafeAreaInsets();
  const { height } = useWindowDimensions();
  const reduceMotion = useReducedMotion();
  // The city stored on this phone (Podgorica until one is picked), with the server's pulse for tonight.
  const { city } = useHomeCity();
  const getGoogleIdToken = useGoogleIdToken();

  const [busy, setBusy] = useState<Provider | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  // Assume it is there on an iPhone so the button does not pop in; take it away if the phone says no.
  const [appleAvailable, setAppleAvailable] = useState(Platform.OS === 'ios');

  useEffect(() => {
    let cancelled = false;
    AppleAuthentication.isAvailableAsync()
      .catch(() => false)
      .then((available) => {
        if (!cancelled) setAppleAvailable(available);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  // The one entrance on this screen: the logo and name settle in once.
  const arrival = useSharedValue(0);
  useEffect(() => {
    arrival.value = reduceMotion ? withTiming(1, { duration: 200 }) : withSpring(1, springs.arrive);
  }, [arrival, reduceMotion]);
  const brandStyle = useAnimatedStyle(() => ({
    opacity: Math.min(1, arrival.value),
    transform: reduceMotion ? [] : [{ translateY: (1 - arrival.value) * 28 }, { scale: 0.9 + 0.1 * arrival.value }],
  }));

  const liveLine = outTonightLine(city);

  /** Runs one provider's sign-in. `getIdentity` resolves with null when the user backed out. */
  const signIn = async (
    provider: Provider,
    providerName: 'Apple' | 'Google',
    getIdentity: () => Promise<({ idToken: string; name?: string } & AppleExtras) | null>,
  ) => {
    if (busy) return;
    setBusy(provider);
    setError(null);
    try {
      const identity = await getIdentity();
      if (!identity) return;
      await externalSignInDetailed(provider, identity.idToken, identity.name, {
        authorizationCode: identity.authorizationCode,
        nonce: identity.nonce,
      });
      Haptics.notificationAsync(Haptics.NotificationFeedbackType.Success);
      // The server does not say whether this made a new account; first run shows when this phone has not had it.
      await enterApp();
    } catch (e) {
      if (isCancelled(e)) return;
      setError(externalErrorText(providerName, e));
      Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
    } finally {
      setBusy(null);
    }
  };

  const handleApple = () =>
    signIn('apple', 'Apple', async () => {
      // Apple puts the SHA-256 of this nonce in the identity token; the server checks it against the raw one.
      const nonce = Crypto.randomUUID();
      const hashedNonce = await Crypto.digestStringAsync(Crypto.CryptoDigestAlgorithm.SHA256, nonce);
      const credential = await AppleAuthentication.signInAsync({
        requestedScopes: [
          AppleAuthentication.AppleAuthenticationScope.FULL_NAME,
          AppleAuthentication.AppleAuthenticationScope.EMAIL,
        ],
        nonce: hashedNonce,
      });
      if (!credential.identityToken) throw new Error('Apple returned no identity token.');
      const name = [credential.fullName?.givenName, credential.fullName?.familyName].filter(Boolean).join(' ') || undefined;
      return { idToken: credential.identityToken, name, authorizationCode: credential.authorizationCode ?? undefined, nonce };
    });

  const handleGoogle = () =>
    signIn('google', 'Google', async () => {
      const idToken = await getGoogleIdToken();
      return idToken ? { idToken } : null;
    });

  /**
   * Applying to host needs an account. Signed in, it opens at once. Signed out (as here, almost always),
   * the application is remembered and opens as soon as the user is in (app/_layout.tsx takes the pending
   * link), and the line above the buttons says so. The sign-in sheet of `withAccount` is not used here:
   * it would open this same welcome again.
   */
  const applyToHost = async () => {
    if (await authService.isAuthenticated().catch(() => false)) {
      router.push(routes.hostApply);
      return;
    }
    rememberLink('/host-apply');
    setError(null);
    setNotice('Sign in or sign up first. Your application opens right after.');
    Haptics.selectionAsync();
    // The line above the buttons alone was easy to miss: say it where it can't be.
    Alert.alert(
      'Sign in to apply',
      'Hosting runs on your normal FindMyParty account. Sign in or sign up below, and the application opens right after.',
    );
  };

  /** The native iOS menu for the two venue paths, so the welcome keeps one quiet line for them. */
  const forVenues = () => {
    Haptics.selectionAsync();
    const apply = () => void applyToHost();
    const door = () => router.push('/admin/login');
    if (Platform.OS === 'ios') {
      ActionSheetIOS.showActionSheetWithOptions(
        {
          title: 'For venues',
          message: 'Put your venue on the map, or sign in to work the door.',
          options: ['Apply to host', 'Door staff sign in', 'Cancel'],
          cancelButtonIndex: 2,
          userInterfaceStyle: 'dark',
        },
        (index) => {
          if (index === 0) apply();
          else if (index === 1) door();
        },
      );
    } else {
      Alert.alert('For venues', 'Put your venue on the map, or sign in to work the door.', [
        { text: 'Apply to host', onPress: apply },
        { text: 'Door staff sign in', onPress: door },
        { text: 'Cancel', style: 'cancel' },
      ]);
    }
  };

  /** Into the app without an account: back to where "Sign in" was tapped, or the map on a first launch. */
  const lookAround = () => {
    if (router.canGoBack()) router.back();
    else router.replace('/(tabs)');
  };

  // Smaller phones get a smaller mark so the city still shows between the name and the buttons.
  const markHeight = Math.min(MARK_HEIGHT, height * 0.2);
  const logoSize = markHeight / (MARK_BOTTOM - MARK_TOP);

  return (
    <View style={styles.root}>
      <CityBackdrop style={StyleSheet.absoluteFill} />
      <Scrim stops={SCRIM} />

      <ScrollView
        style={styles.fill}
        contentContainerStyle={[
          styles.content,
          { paddingTop: insets.top + spacing.xl, paddingBottom: insets.bottom + spacing.xs },
        ]}
        alwaysBounceVertical={false}
        showsVerticalScrollIndicator={false}
      >
        <Animated.View style={[styles.brand, brandStyle]}>
          <Image
            source={require('@/assets/images/fmp_logo.png')}
            style={{
              width: logoSize,
              height: logoSize,
              marginTop: -logoSize * MARK_TOP,
              marginBottom: -logoSize * (1 - MARK_BOTTOM),
            }}
            resizeMode="contain"
            accessibilityIgnoresInvertColors
            accessible={false}
          />
          <Display accessibilityRole="header" style={styles.name}>
            FindMyParty
          </Display>
          <Text style={styles.tagline}>Find where the night is</Text>
        </Animated.View>

        <View style={styles.bottom}>
          {/* The live line keeps its room, so the buttons do not move when it arrives. */}
          <View style={styles.liveSlot}>
            {liveLine ? (
              <View style={styles.live} accessible accessibilityRole="text" accessibilityLabel={liveLine}>
                <LiveDot />
                <Text style={styles.liveText}>{liveLine}</Text>
              </View>
            ) : null}
          </View>

          {error ? (
            <Text style={styles.error} accessibilityRole="alert" accessibilityLiveRegion="polite">
              {error}
            </Text>
          ) : notice ? (
            <Text style={styles.notice} accessibilityLiveRegion="polite">
              {notice}
            </Text>
          ) : null}

          {appleAvailable ? (
            <FlatButton
              label="Continue with Apple"
              tone="light"
              icon={<Ionicons name="logo-apple" size={20} color={colors.ink} />}
              onPress={handleApple}
              loading={busy === 'apple'}
              disabled={busy !== null}
            />
          ) : null}
          <FlatButton
            label="Continue with Google"
            tone="surface"
            icon={<Image source={require('@/assets/images/google_logo.png')} style={styles.googleLogo} resizeMode="contain" />}
            onPress={handleGoogle}
            loading={busy === 'google'}
            disabled={busy !== null}
          />
          <FlatButton label="Sign up with email" tone="action" onPress={() => router.push('/register')} disabled={busy !== null} />

          <View style={styles.links}>
            <Pressable
              onPress={() => router.push('/login')}
              hitSlop={layout.hitSlop}
              accessibilityRole="link"
              accessibilityLabel="Have an account? Log in"
            >
              <Text style={styles.linkText}>
                Have an account? <Text style={styles.logIn}>Log in</Text>
              </Text>
            </Pressable>
            {/* Venues: applying to host (Me has it too) and the logins hosts make for their door, behind one quiet link. */}
            <Pressable
              onPress={forVenues}
              disabled={busy !== null}
              hitSlop={layout.hitSlop}
              accessibilityRole="button"
              accessibilityLabel="For venues"
              accessibilityHint="Apply to host, or sign in as door staff"
            >
              {({ pressed }) => <Text style={[styles.hostText, pressed && styles.lookAroundPressed]}>For venues</Text>}
            </Pressable>
          </View>

          <Text style={styles.legal}>
            {'By continuing you agree to the '}
            <Text style={styles.legalLink} accessibilityRole="link" onPress={() => void WebBrowser.openBrowserAsync(TermsUrl)}>
              Terms
            </Text>
            {' and '}
            <Text style={styles.legalLink} accessibilityRole="link" onPress={() => void WebBrowser.openBrowserAsync(PrivacyUrl)}>
              Privacy Policy
            </Text>
            , and confirm you are 18 or older.
          </Text>
        </View>
      </ScrollView>

      {/* Browsing without an account, where apps put it: a quiet Skip top right. */}
      <Pressable
        onPress={lookAround}
        disabled={busy !== null}
        hitSlop={layout.hitSlop}
        style={[styles.skip, { top: insets.top + spacing.sm }]}
        accessibilityRole="button"
        accessibilityLabel="Skip"
        accessibilityHint="Look around the map without an account"
      >
        {({ pressed }) => <Text style={[styles.skipText, pressed && styles.lookAroundPressed]}>Skip</Text>}
      </Pressable>
    </View>
  );
}

const LIVE_DOT = 8;
/** The mock's 31 pt name on a 286 pt wide screen, scaled to a phone (between `display.lg` and `display.xl`). */
const NAME_SIZE = 42;

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.bg,
  },
  fill: {
    flex: 1,
  },
  content: {
    flexGrow: 1,
    justifyContent: 'space-between',
  },
  brand: {
    alignItems: 'center',
    paddingHorizontal: layout.screenMargin,
  },
  name: {
    fontFamily: display.lg.fontFamily,
    fontSize: NAME_SIZE,
    lineHeight: NAME_SIZE + 2,
    marginTop: spacing.sm,
    textAlign: 'center',
  },
  tagline: {
    ...typography.footnote,
    fontWeight: '600',
    color: colors.labelTertiary,
    marginTop: spacing.sm,
    textAlign: 'center',
  },
  bottom: {
    paddingHorizontal: spacing.xl,
    paddingTop: spacing.xl,
    gap: spacing.md,
  },
  liveSlot: {
    minHeight: typography.footnote.lineHeight + spacing.base,
    alignItems: 'center',
    justifyContent: 'center',
    marginBottom: spacing.xs,
  },
  live: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.sm,
    backgroundColor: colors.surface,
    borderRadius: radii.sheet,
    paddingVertical: spacing.sm,
    paddingHorizontal: spacing.base,
  },
  liveDot: {
    width: LIVE_DOT,
    height: LIVE_DOT,
    borderRadius: LIVE_DOT / 2,
    backgroundColor: colors.crowd,
  },
  liveText: {
    ...typography.footnote,
    fontWeight: '700',
    color: colors.crowd,
    flexShrink: 1,
  },
  error: {
    ...typography.subheadline,
    color: colors.danger,
    textAlign: 'center',
  },
  notice: {
    ...typography.subheadline,
    color: colors.label,
    textAlign: 'center',
  },
  googleLogo: {
    width: 20,
    height: 20,
  },
  links: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    justifyContent: 'center',
    alignItems: 'center',
    columnGap: spacing.xl,
    rowGap: spacing.sm,
    paddingTop: spacing.xs,
  },
  linkText: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
  logIn: {
    fontWeight: '700',
    color: colors.crowd,
  },
  hostText: {
    ...typography.subheadline,
    color: colors.labelTertiary,
  },
  skip: {
    position: 'absolute',
    right: layout.screenMargin,
    minHeight: layout.minTouchTarget,
    justifyContent: 'center',
    paddingHorizontal: spacing.sm,
  },
  skipText: {
    ...typography.subheadline,
    fontWeight: '600',
    color: colors.labelSecondary,
  },
  lookAroundPressed: {
    color: colors.labelSecondary,
  },
  legal: {
    ...typography.caption2,
    color: colors.labelTertiary,
    textAlign: 'center',
    paddingHorizontal: spacing.sm,
  },
  legalLink: {
    fontWeight: '600',
    color: colors.labelSecondary,
  },
});
