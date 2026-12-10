import { useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import * as Haptics from 'expo-haptics';
import { Display } from '@/components/afterglow/text';
import { PrimaryButton } from '@/components/ui/primary-button';
import { colors, radii, spacing, typography } from '@/theme';

type Props = {
  /** The chosen city, which has no venues yet. */
  cityName: string;
  /** The city with the most venues, to switch to. */
  suggestedName: string;
  onSwitch: () => Promise<unknown>;
};

/**
 * On the map when the chosen city has nothing on it yet: says so plainly and offers the city that has the
 * most venues, instead of leaving an empty map that looks broken.
 */
export function EmptyCityCard({ cityName, suggestedName, onSwitch }: Props) {
  const [busy, setBusy] = useState(false);
  const go = async () => {
    setBusy(true);
    Haptics.selectionAsync();
    try {
      await onSwitch();
    } finally {
      setBusy(false);
    }
  };

  return (
    <View style={styles.card}>
      <Display size="xs" accessibilityRole="header">
        Nothing in {cityName} yet
      </Display>
      <Text style={styles.body}>
        FindMyParty starts in {suggestedName}. Venues in {cityName} light up here as soon as they join.
      </Text>
      <View style={styles.buttons}>
        <PrimaryButton label={`Show ${suggestedName}`} onPress={go} loading={busy} disabled={busy} />
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  card: {
    backgroundColor: colors.surface,
    borderRadius: radii.card,
    padding: spacing.base,
    gap: spacing.sm,
  },
  body: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
  buttons: {
    marginTop: spacing.xs,
  },
});
