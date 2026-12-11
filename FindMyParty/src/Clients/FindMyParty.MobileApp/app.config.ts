import { ConfigContext, ExpoConfig } from 'expo/config';

/** The app's own links (password reset, invites, guest passes, recaps, shares) open it through this scheme. */
const APP_SCHEME = 'findmypartymobileapp';

export default ({ config }: ConfigContext): ExpoConfig => ({
  ...config,
  name: config.name ?? 'FindMyParty',
  slug: config.slug ?? 'findmyparty',
  // Expo registers every scheme listed here in Info.plist (CFBundleURLTypes). Google sign-in comes back
  // to the app on the reversed iOS client id, so it is listed too. Do not set CFBundleURLTypes in
  // `ios.infoPlist` by hand: Expo then skips registering these, and links stop opening the app.
  scheme: [APP_SCHEME, process.env.EXPO_PUBLIC_GOOGLE_REVERSED_CLIENT_ID].filter(
    (scheme): scheme is string => typeof scheme === 'string' && scheme.length > 0,
  ),
  extra: {
    ...config.extra,
    // Push is only entitled in builds made with FMP_PUSH=on (plugins/push-entitlement.js). Without it the app
    // never asks for notifications and settings hides them (services/push.ts).
    push: process.env.FMP_PUSH === 'on',
  },
});
