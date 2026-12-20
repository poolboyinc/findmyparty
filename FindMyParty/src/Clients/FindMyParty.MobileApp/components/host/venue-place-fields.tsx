import { StyleSheet, Text, View } from 'react-native';
import { FormField } from '@/components/admin/form-field';
import type { LngLat } from '@/components/city/constants';
import { colors, spacing, typography, weights } from '@/theme';
import { LIMITS, type PickedPlace } from './host-application';
import { PlacePicker } from './place-map';

type Props = {
  venueName: string;
  onVenueName: (value: string) => void;
  place: PickedPlace | null;
  onPlace: (place: PickedPlace) => void;
  address: string;
  onAddress: (value: string) => void;
  /** Where the map opens when nothing is picked: the city's middle. */
  center: LngLat | null;
  errors: { venueName?: string; place?: string; address?: string };
  /** "Address (optional)" when the address may be left out. */
  addressOptional?: boolean;
};

/** A label in the same place and type as `FormField`'s, for the fields that are not text. */
export function FieldLabel({ children }: { children: string }) {
  return <Text style={styles.label}>{children}</Text>;
}

/** The venue's name, its building on the map and its street address. Used to apply and to onboard a host. */
export function VenuePlaceFields({ venueName, onVenueName, place, onPlace, address, onAddress, center, errors, addressOptional = false }: Props) {
  return (
    <>
      <FormField
        label="Venue name"
        value={venueName}
        onChangeText={onVenueName}
        error={errors.venueName}
        maxLength={LIMITS.venueName}
        autoCapitalize="words"
        autoCorrect={false}
        returnKeyType="done"
        placeholder="e.g. Kula"
      />
      <View style={styles.group}>
        <FieldLabel>Where is it?</FieldLabel>
        <PlacePicker value={place} onChange={onPlace} center={center} error={errors.place} />
      </View>
      <FormField
        label={addressOptional ? 'Address (optional)' : 'Address'}
        value={address}
        onChangeText={onAddress}
        error={errors.address}
        maxLength={LIMITS.address}
        autoCapitalize="words"
        textContentType="fullStreetAddress"
        returnKeyType="done"
        placeholder="e.g. Slobode 12, Podgorica"
      />
    </>
  );
}

const styles = StyleSheet.create({
  group: {
    gap: spacing.xs,
  },
  label: {
    ...typography.subheadline,
    fontWeight: weights.semibold,
    color: colors.labelSecondary,
    paddingHorizontal: spacing.xs,
  },
});
