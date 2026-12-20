import { DarkTheme, ThemeProvider } from '@react-navigation/native';
import { Stack, usePathname, useRouter, useSegments, type ErrorBoundaryProps, type Href } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect, useState } from 'react';
import { AppState, StyleSheet, Text, View } from 'react-native';
import { QueryClientProvider, focusManager } from '@tanstack/react-query';
import { useFonts } from 'expo-font';
import * as SplashScreen from 'expo-splash-screen';
import 'react-native-reanimated';
import { GestureHandlerRootView } from 'react-native-gesture-handler';
import { BottomSheetModalProvider } from '@gorhom/bottom-sheet';

import { SignInPromptHost } from '@/components/account/sign-in-prompt-host';
import { FlatButton } from '@/components/account/provider-button';
import { Display } from '@/components/afterglow/text';
import { LocalDataUpload } from '@/components/app/local-data-upload';
import { PushRegistrar } from '@/components/app/push-registrar';
import { ScanMomentHost } from '@/components/pass/scan-moment-host';
import { primeHomeCity } from '@/hooks/useHomeCity';
import { authService } from '@/services/authService';
import { rememberLink, takePendingLink } from '@/services/pendingLink';
import { queryClient } from '@/services/queryClient';
import { colors, layout, spacing, typography } from '@/theme';

SplashScreen.preventAutoHideAsync();

export const unstable_settings = {
  anchor: '(tabs)',
};

/** Open to anyone, signed in or not. `admin` guards itself (components/host/use-host-gate.ts). */
const PUBLIC_ROUTES = ['onboarding', 'login', 'register', 'forgot-password', 'reset-password', 'recap', 'admin'];

/**
 * Open to look around without an account (App Review 5.1.1(v)): the map and Tonight, parties and venues.
 * Pass, Glow, Me (in `(tabs)`) and Friends show their own "Sign in" (components/account/sign-in-wall.tsx);
 * anything that needs an account asks first (services/signInPrompt.ts).
 */
const BROWSE_ROUTES = ['(tabs)', 'party', 'venue', 'friends'];

/** Whether the last check found a session, so a session that ends while browsing clears the cache once. */
let lastSignedIn: boolean | null = null;

/**
 * Links that are opened from outside and need an account (`invite/[handle]`, `guest-pass/[token]`, and
 * `host-apply` from a push about an application).
 * A signed-out user goes to the welcome first and is brought back here after signing in.
 */
const RETURN_ROUTES = ['invite', 'guest-pass', 'host-apply'];

/**
 * Redirects unauthenticated users away from protected routes.
 * Runs whenever the active route changes.
 */
function useProtectedRoute() {
  const segments = useSegments();
  const pathname = usePathname();
  const router = useRouter();
  const [checked, setChecked] = useState(false);
  const root: string | undefined = segments[0];

  useEffect(() => {
    // Don't guard while splash is still showing
    if (root === 'splash' || root === undefined) return;

    // Auth and onboarding screens are always accessible
    if (PUBLIC_ROUTES.includes(root)) {
      setChecked(true);
      return;
    }

    // For all other routes, verify authentication. A session that cannot be read counts as signed out.
    let cancelled = false;
    authService
      .isAuthenticated()
      .catch(() => false)
      .then((authenticated) => {
        if (cancelled) return;
        const wasSignedIn = lastSignedIn;
        lastSignedIn = authenticated;
        if (!authenticated && BROWSE_ROUTES.includes(root)) {
          // Looking around signed out is fine. If a session just ended, forget that user's cached data.
          if (wasSignedIn) queryClient.clear();
        } else if (!authenticated) {
          // Opened from a link that needs an account: remember it, so signing in leads back to it.
          if (RETURN_ROUTES.includes(root)) rememberLink(pathname);
          // The session is over: forget the last user's cached data before anyone else signs in.
          queryClient.clear();
          router.replace('/onboarding');
        } else if (root === '(tabs)') {
          // Signed in and through first run: open the link that was waiting, if there is one.
          const link = takePendingLink();
          if (link) router.push(link as Href);
        }
        setChecked(true);
      });
    return () => {
      cancelled = true;
    };
  }, [root, pathname, router]);

  return checked;
}

/**
 * Shown instead of a screen that crashed while drawing (expo-router renders it for any route below).
 * "Try again" draws the screen once more.
 */
export function ErrorBoundary({ retry }: ErrorBoundaryProps) {
  return (
    <View style={styles.error}>
      <Display size="lg" accessibilityRole="header">
        Something went wrong
      </Display>
      <Text style={styles.errorText}>This screen did not load. Try again, and if it keeps happening, restart the app.</Text>
      <View style={styles.errorButton}>
        <FlatButton label="Try again" tone="action" onPress={() => void retry()} />
      </View>
    </View>
  );
}

export default function RootLayout() {
  useProtectedRoute();

  // Server data refreshes when the app comes back to the front.
  useEffect(() => {
    const sub = AppState.addEventListener('change', (state) => focusManager.setFocused(state === 'active'));
    return () => sub.remove();
  }, []);

  // The phone's stored city is read before the first screen asks for a city's parties and venues.
  useEffect(() => primeHomeCity(queryClient), []);

  const [fontsLoaded, fontError] = useFonts({
    Coolvetica: require('@/assets/fonts/coolvetica.ttf'),
  });
  // A font that fails to load must not keep the app on the splash: draw with the system font instead.
  const ready = fontsLoaded || !!fontError;

  useEffect(() => {
    if (ready) SplashScreen.hideAsync().catch(() => {});
  }, [ready]);

  if (!ready) return null;

  return (
    <QueryClientProvider client={queryClient}>
    <GestureHandlerRootView style={{ flex: 1 }}>
      <BottomSheetModalProvider>
        {/* The app is dark only (app.json `userInterfaceStyle`), whatever the phone is set to. */}
        <ThemeProvider value={DarkTheme}>
          <Stack initialRouteName="splash">
            <Stack.Screen name="splash" options={{ headerShown: false, animation: 'none' }} />
            <Stack.Screen name="onboarding" options={{ headerShown: false, animation: 'fade' }} />
            <Stack.Screen name="login" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="register" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="forgot-password" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="reset-password" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="first-run" options={{ headerShown: false, gestureEnabled: false }} />
            <Stack.Screen name="(tabs)" options={{ headerShown: false, gestureEnabled: false, animation: 'none' }} />
            <Stack.Screen name="party/[id]" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="venue/[id]" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="my-bookings" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="saved" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="settings" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="edit-profile" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="friends" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="friend-search" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="invite/[handle]" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="guest-pass/[token]" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="night/[date]" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="recap/[token]" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="host-apply" options={{ headerShown: false, animation: 'slide_from_right' }} />
            <Stack.Screen name="perk/[id]" options={{ headerShown: false, presentation: 'modal' }} />
            <Stack.Screen name="admin" options={{ headerShown: false }} />
          </Stack>
          {/* Draw nothing themselves; they need the providers above. The scan moment covers every screen. */}
          <PushRegistrar />
          <LocalDataUpload />
          <ScanMomentHost />
          <SignInPromptHost />
          <StatusBar style="light" />
        </ThemeProvider>
      </BottomSheetModalProvider>
    </GestureHandlerRootView>
    </QueryClientProvider>
  );
}

const styles = StyleSheet.create({
  error: {
    flex: 1,
    justifyContent: 'center',
    backgroundColor: colors.bg,
    paddingHorizontal: layout.screenMargin,
    gap: spacing.md,
  },
  errorText: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
  errorButton: {
    marginTop: spacing.base,
  },
});
