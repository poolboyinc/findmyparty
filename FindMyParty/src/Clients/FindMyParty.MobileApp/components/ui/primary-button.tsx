import { ReactNode } from 'react';
import {
  ActivityIndicator,
  Pressable,
  StyleSheet,
  Text,
  View,
} from 'react-native';
import * as Haptics from 'expo-haptics';
import { colors, layout, radii, spacing, typography } from '@/theme';

type Variant = 'primary' | 'secondary' | 'gradient' | 'destructive';

type Props = {
  label: string;
  onPress: () => void;
  loading?: boolean;
  disabled?: boolean;
  variant?: Variant;
  leadingIcon?: ReactNode;
  accessibilityHint?: string;
};

export function PrimaryButton({
  label,
  onPress,
  loading = false,
  disabled = false,
  variant = 'primary',
  leadingIcon,
  accessibilityHint,
}: Props) {
  const inactive = disabled || loading;

  // Press-start haptic acknowledges the input. The screen-level submit handler
  // fires a `notification` haptic on the result (success/error) — two distinct
  // tactile moments per HIG feedback guidance.
  const handlePressIn = () => {
    if (inactive) return;
    Haptics.selectionAsync();
  };

  return (
    <Pressable
      onPressIn={handlePressIn}
      onPress={onPress}
      disabled={inactive}
      accessibilityRole="button"
      accessibilityState={{ disabled: inactive, busy: loading }}
      accessibilityHint={accessibilityHint}
      style={({ pressed }) => [
        styles.base,
        variant === 'primary' && styles.primary,
        variant === 'secondary' && styles.secondary,
        variant === 'gradient' && styles.gradientBase,
        variant === 'destructive' && styles.destructive,
        inactive && styles.disabled,
        pressed && !inactive && styles.pressed,
      ]}
    >
      {loading ? (
        <ActivityIndicator color={colors.label} />
      ) : (
        <View style={styles.row}>
          {leadingIcon ? <View style={styles.icon}>{leadingIcon}</View> : null}
          <Text
            maxFontSizeMultiplier={LABEL_MAX_SCALE}
            style={[
              styles.label,
              inactive && styles.labelDisabled,
            ]}
          >
            {label}
          </Text>
        </View>
      )}
    </Pressable>
  );
}

/** Large text grows the label this far at most; past it the button grows taller instead of clipping. */
const LABEL_MAX_SCALE = 1.4;

const styles = StyleSheet.create({
  base: {
    minHeight: layout.buttonHeight,
    borderRadius: radii.button,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: spacing.lg,
    paddingVertical: spacing.sm,
  },
  primary: {
    backgroundColor: colors.action,
  },
  secondary: {
    backgroundColor: colors.surfaceElevated,
  },
  gradientBase: {
    // Afterglow has no gradient buttons. The `gradient` variant is kept so old call
    // sites compile; it renders the same flat fill as `primary`.
    backgroundColor: colors.action,
  },
  destructive: {
    // iOS-system red action — used for the consumer "Cancel Booking" CTA inside
    // the confirm sheet. White label preserved via the shared `styles.label`.
    backgroundColor: colors.danger,
  },
  disabled: {
    backgroundColor: colors.fillTertiary,
  },
  pressed: {
    transform: [{ scale: 0.98 }],
    opacity: 0.92,
  },
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.sm,
    flexShrink: 1,
  },
  icon: {
    marginRight: 0,
  },
  label: {
    ...typography.bodyEmphasized,
    color: colors.label,
    textAlign: 'center',
    flexShrink: 1,
  },
  labelDisabled: {
    color: colors.labelTertiary,
  },
});
