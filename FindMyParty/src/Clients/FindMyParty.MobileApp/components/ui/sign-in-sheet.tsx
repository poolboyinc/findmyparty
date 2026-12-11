import { forwardRef, useCallback, useImperativeHandle, useRef } from 'react';
import { StyleSheet, Text } from 'react-native';
import { router } from 'expo-router';
import {
  BottomSheetBackdrop,
  BottomSheetModal,
  BottomSheetView,
  type BottomSheetBackdropProps,
} from '@gorhom/bottom-sheet';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { Display } from '@/components/afterglow/text';
import { PrimaryButton } from '@/components/ui/primary-button';
import { colors, layout, radii, spacing, typography } from '@/theme';

export type SignInSheetRef = {
  present: () => void;
  dismiss: () => void;
};

type Props = {
  /** One short sentence about what needs the account. */
  reason: string;
};

/**
 * Asks a signed-out guest to sign in before something that needs an account. Opened through its ref;
 * the app's one copy lives in `SignInPromptHost` (any screen calls `askToSignIn()`).
 * "Sign in" opens the welcome, with Apple, Google and email.
 */
export const SignInSheet = forwardRef<SignInSheetRef, Props>(function SignInSheet({ reason }, ref) {
  const insets = useSafeAreaInsets();
  const sheetRef = useRef<BottomSheetModal>(null);

  useImperativeHandle(
    ref,
    () => ({
      present: () => sheetRef.current?.present(),
      dismiss: () => sheetRef.current?.dismiss(),
    }),
    [],
  );

  const renderBackdrop = useCallback(
    (props: BottomSheetBackdropProps) => (
      <BottomSheetBackdrop {...props} appearsOnIndex={0} disappearsOnIndex={-1} opacity={0.6} pressBehavior="close" />
    ),
    [],
  );

  const signIn = () => {
    sheetRef.current?.dismiss();
    router.push('/onboarding');
  };

  return (
    <BottomSheetModal
      ref={sheetRef}
      enableDynamicSizing
      enablePanDownToClose
      // Over whatever sheet asked (the venue sheet, a sign's card), not instead of it.
      stackBehavior="push"
      backdropComponent={renderBackdrop}
      handleIndicatorStyle={styles.handle}
      backgroundStyle={styles.background}
    >
      <BottomSheetView style={[styles.content, { paddingBottom: insets.bottom + spacing.base }]}>
        <Display size="sm" accessibilityRole="header">
          Sign in first
        </Display>
        <Text style={styles.body}>{reason}</Text>
        <PrimaryButton label="Sign in" onPress={signIn} accessibilityHint="Opens sign in" />
      </BottomSheetView>
    </BottomSheetModal>
  );
});

const styles = StyleSheet.create({
  background: {
    backgroundColor: colors.surface,
    borderTopLeftRadius: radii.sheet,
    borderTopRightRadius: radii.sheet,
  },
  handle: {
    backgroundColor: colors.labelTertiary,
    width: layout.sheetHandleWidth,
  },
  content: {
    paddingHorizontal: layout.screenMargin,
    paddingTop: spacing.sm,
    gap: spacing.base,
  },
  body: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
});
