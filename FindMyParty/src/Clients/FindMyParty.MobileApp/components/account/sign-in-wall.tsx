import { useEffect } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import type { Ionicons } from '@expo/vector-icons';
import type { SymbolViewProps } from 'expo-symbols';
import { router } from 'expo-router';
import Animated, { useAnimatedStyle, useSharedValue, withSpring, withTiming } from 'react-native-reanimated';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { FlatButton } from '@/components/account/provider-button';
import { springs, useReducedMotion } from '@/components/afterglow/motion';
import { Display } from '@/components/afterglow/text';
import { BackControl } from '@/components/finding/hero';
import { Icon } from '@/components/ui/icon';
import { colors, layout, spacing, typography } from '@/theme';

export type WallKind = 'pass' | 'glow' | 'me' | 'friends';

type Wall = {
  /** The screen's own title, so the tab still reads as itself. */
  screen: string;
  title: string;
  body: string;
  sfSymbol: SymbolViewProps['name'];
  ionicon: keyof typeof Ionicons.glyphMap;
  /** Each screen's own colour from the night palette. */
  tone: string;
};

const WALLS: Record<WallKind, Wall> = {
  pass: {
    screen: 'Pass',
    title: 'Your pass lives here',
    body: 'Sign in to take a pass to a party and show it at the door.',
    sfSymbol: 'ticket.fill',
    ionicon: 'ticket',
    tone: colors.crowd,
  },
  glow: {
    screen: 'Glow',
    title: 'Glow comes from going out',
    body: 'Sign in to earn Glow at the door and spend it on perks.',
    sfSymbol: 'bolt.fill',
    ionicon: 'flash',
    tone: colors.earned,
  },
  me: {
    screen: 'Me',
    title: 'Your nights, in one place',
    body: 'Sign in to keep your nights, your saved parties and your friends.',
    sfSymbol: 'person.fill',
    ionicon: 'person',
    tone: colors.quiet,
  },
  friends: {
    screen: 'Friends',
    title: 'See where your friends are',
    body: 'Sign in to add friends and see which venue they are at tonight.',
    sfSymbol: 'person.2.fill',
    ionicon: 'people',
    tone: colors.you,
  },
};

const GLYPH = 34;
const GLYPH_BOX = 72;

type Props = {
  kind: WallKind;
  /** A pushed screen (Friends) gets a back button; a tab does not. */
  back?: boolean;
};

/**
 * What a screen that is only yours shows while nobody is signed in: the screen's name, one line on what
 * it holds, and "Sign in" (the welcome, with Apple, Google and email). The words arrive once on a spring.
 * The screen behind it mounts nothing that asks the server for an account.
 *
 * Usage (a tab): `if (signedIn === false) return <SignInWall kind="pass" />;`
 * Usage (a pushed screen): `<SignInWall kind="friends" back />`
 */
export function SignInWall({ kind, back = false }: Props) {
  const wall = WALLS[kind];
  const insets = useSafeAreaInsets();
  const reduceMotion = useReducedMotion();
  const arrival = useSharedValue(0);

  useEffect(() => {
    arrival.value = reduceMotion ? withTiming(1, { duration: 200 }) : withSpring(1, springs.smooth);
  }, [arrival, reduceMotion]);

  const style = useAnimatedStyle(() => ({
    opacity: Math.min(1, arrival.value),
    transform: reduceMotion ? [] : [{ translateY: (1 - arrival.value) * 24 }],
  }));

  const tabBarRoom = back ? insets.bottom : insets.bottom + layout.floatingTabBarHeight + layout.floatingTabBarBottomOffset;

  return (
    <View style={[styles.root, { paddingTop: insets.top + spacing.base, paddingBottom: tabBarRoom + spacing.xl }]}>
      <View style={styles.header}>
        {back ? <BackControl tone="solid" /> : null}
        <Display size="lg" accessibilityRole="header">
          {wall.screen}
        </Display>
      </View>

      <Animated.View style={[styles.body, style]}>
        <View style={styles.glyph}>
          <Icon sfSymbol={wall.sfSymbol} ionicon={wall.ionicon} size={GLYPH} color={wall.tone} />
        </View>
        <Display size="md" style={styles.title}>
          {wall.title}
        </Display>
        <Text style={styles.text}>{wall.body}</Text>
        <View style={styles.button}>
          <FlatButton
            label="Sign in"
            tone="action"
            onPress={() => router.push('/onboarding')}
            accessibilityHint="Opens sign in with Apple, Google or email"
          />
        </View>
      </Animated.View>
    </View>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.bg,
  },
  header: {
    paddingHorizontal: layout.screenMargin,
    gap: spacing.base,
  },
  body: {
    flex: 1,
    justifyContent: 'center',
    paddingHorizontal: spacing.xl,
  },
  glyph: {
    width: GLYPH_BOX,
    height: GLYPH_BOX,
    borderRadius: GLYPH_BOX / 2,
    backgroundColor: colors.surface,
    alignItems: 'center',
    justifyContent: 'center',
    marginBottom: spacing.lg,
  },
  title: {
    marginBottom: spacing.sm,
  },
  text: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
  button: {
    marginTop: spacing.xl,
  },
});
