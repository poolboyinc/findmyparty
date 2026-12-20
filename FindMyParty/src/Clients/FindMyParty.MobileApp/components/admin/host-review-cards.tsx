import { useState } from 'react';
import { Alert, Linking, StyleSheet, Text, TextInput, View } from 'react-native';
import * as Haptics from 'expo-haptics';
import { router, type Href } from 'expo-router';
import { PressableScale } from '@/components/afterglow/motion';
import { price } from '@/components/host/format';
import {
  applicantFacts,
  distanceText,
  instagramHandle,
  instagramUrl,
  lineupSummary,
  roleLabel,
  telUrl,
} from '@/components/host/host-application';
import { PlacePreview } from '@/components/host/place-map';
import { Action } from '@/components/signs/review-cards';
import { Icon } from '@/components/ui/icon';
import {
  useApproveHostApplication,
  useApprovePartyReview,
  useRejectHostApplication,
  useRejectPartyReview,
} from '@/hooks/hostApplications';
import { cityClock, cityDate } from '@/services/cityTime';
import { errorText } from '@/services/errorText';
import { colors, radii, spacing, typography, weights } from '@/theme';
import type { AdminHostApplication, ReviewParty } from '@/types/api';

/** "New venue", or the id of the demo venue the new host takes over. */
const NEW_VENUE = 'new';

const success = () => Haptics.notificationAsync(Haptics.NotificationFeedbackType.Success);
const failed = (title: string) => (error: unknown) => {
  Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
  Alert.alert(title, errorText(error));
};

/** Opens a `tel:` or web link; says so when the phone cannot. */
function openLink(url: string | null) {
  if (!url) return;
  Linking.openURL(url).catch(() => Alert.alert('Could not open it', url));
}

/** A tappable line on a card: an icon and the text, in the tint colour. */
function LinkLine({ icon, label, onPress, hint }: { icon: 'phone' | 'instagram'; label: string; onPress: () => void; hint: string }) {
  return (
    <PressableScale onPress={onPress} scaleTo={0.98} style={styles.linkLine} accessibilityRole="link" accessibilityLabel={label} accessibilityHint={hint}>
      {icon === 'phone' ? (
        <Icon sfSymbol="phone.fill" ionicon="call" size={14} color={colors.tint} />
      ) : (
        <Icon sfSymbol="camera.fill" ionicon="logo-instagram" size={14} color={colors.tint} />
      )}
      <Text style={styles.link}>{label}</Text>
    </PressableScale>
  );
}

/** The box a reason is typed in, with Back and the button that sends it. */
function ReasonBox({
  value,
  onChange,
  placeholder,
  sendLabel,
  onBack,
  onSend,
  busy,
}: {
  value: string;
  onChange: (value: string) => void;
  placeholder: string;
  sendLabel: string;
  onBack: () => void;
  onSend: () => void;
  busy: boolean;
}) {
  return (
    <View style={styles.rejectBox}>
      <TextInput
        value={value}
        onChangeText={onChange}
        placeholder={placeholder}
        placeholderTextColor={colors.labelTertiary}
        maxLength={300}
        multiline
        autoFocus
        style={styles.reasonInput}
        accessibilityLabel={placeholder}
      />
      <View style={styles.actions}>
        <Action label="Back" onPress={onBack} disabled={busy} />
        <Action label={sendLabel} tone="danger" onPress={onSend} disabled={busy || value.trim() === ''} busy={busy} />
      </View>
    </View>
  );
}

/**
 * One venue application: the venue and its place, who sent it and how to reach them, what they told us.
 * When demo venues stand close by, the admin picks first whether the new host takes one over (keeping
 * its building) or gets a new venue. Approve asks once more; Reject needs a reason the applicant reads.
 */
export function ApplicationCard({ application }: { application: AdminHostApplication }) {
  const approve = useApproveHostApplication();
  const reject = useRejectHostApplication();
  const [showMap, setShowMap] = useState(false);
  const [rejecting, setRejecting] = useState(false);
  const [reason, setReason] = useState('');
  const demos = application.nearbyDemoVenues ?? [];
  const [claim, setClaim] = useState<string | null>(demos.length > 0 ? null : NEW_VENUE);
  const busy = approve.isPending || reject.isPending;

  const { applicant } = application;
  const facts = applicantFacts(application);
  const phoneLink = telUrl(application.phone);
  const instagram = instagramHandle(application.instagram);
  const sent = cityDate(application.createdAt);
  const place = [application.address, application.citySlug].filter(Boolean).join(', ');
  const taken = demos.find((demo) => demo.id === claim);

  const confirmApprove = () => {
    if (!claim) return;
    const body = taken
      ? `${application.venueName} takes over ${taken.venueName} and its building. ${applicant.displayName} becomes its host.`
      : `${application.venueName} goes on the map as a new venue. ${applicant.displayName} becomes its host.`;
    Alert.alert(`Approve ${application.venueName}?`, body, [
      { text: 'Cancel', style: 'cancel' },
      {
        text: 'Approve',
        onPress: () =>
          approve.mutate(
            { id: application.id, claimVenueId: taken ? taken.id : null },
            { onSuccess: success, onError: failed('Not approved') },
          ),
      },
    ]);
  };

  const sendReject = () =>
    reject.mutate({ id: application.id, reason: reason.trim() }, { onSuccess: success, onError: failed('Not rejected') });

  return (
    <View style={styles.card}>
      <View style={styles.text}>
        <Text style={styles.title}>{application.venueName}</Text>
        {place ? <Text style={styles.line}>{place}</Text> : null}
        <Text style={styles.line}>
          {applicant.displayName} <Text style={styles.faintInline}>@{applicant.handle}</Text>, {roleLabel(application.role).toLowerCase()}
        </Text>
        <Text style={styles.line} selectable>
          {applicant.email}
        </Text>
      </View>

      <View style={styles.links}>
        {phoneLink ? <LinkLine icon="phone" label={application.phone} hint="Calls this number" onPress={() => openLink(phoneLink)} /> : null}
        {instagram ? (
          <LinkLine icon="instagram" label={`@${instagram}`} hint="Opens Instagram" onPress={() => openLink(instagramUrl(instagram))} />
        ) : null}
      </View>

      {facts || application.note ? (
        <View style={styles.text}>
          {facts ? <Text style={styles.line}>{facts}</Text> : null}
          {application.note ? <Text style={styles.quote}>{application.note}</Text> : null}
        </View>
      ) : null}
      {sent ? <Text style={styles.faint}>Sent {sent}</Text> : null}

      {showMap ? (
        <PlacePreview latitude={application.latitude} longitude={application.longitude} />
      ) : (
        <PressableScale onPress={() => setShowMap(true)} scaleTo={0.98} style={styles.mapButton} accessibilityRole="button" accessibilityLabel="Show on map">
          <Icon sfSymbol="map" ionicon="map-outline" size={16} color={colors.label} />
          <Text style={styles.mapLabel}>Show on map</Text>
        </PressableScale>
      )}

      {demos.length > 0 ? (
        <View style={styles.choices} accessibilityRole="radiogroup" accessibilityLabel="Which venue">
          <Text style={styles.choiceHeading}>Demo venues close by</Text>
          {[...demos.map((demo) => ({ id: demo.id, label: `Take over ${demo.venueName}`, detail: distanceText(demo.distanceM) })), { id: NEW_VENUE, label: 'New venue', detail: '' }].map(
            (option) => {
              const chosen = claim === option.id;
              return (
                <PressableScale
                  key={option.id}
                  onPress={() => setClaim(option.id)}
                  scaleTo={0.98}
                  style={[styles.choice, chosen && styles.choiceOn]}
                  accessibilityRole="radio"
                  accessibilityLabel={option.detail ? `${option.label}, ${option.detail} away` : option.label}
                  accessibilityState={{ selected: chosen, checked: chosen }}
                >
                  <Text style={[styles.choiceLabel, chosen && styles.choiceLabelOn]}>{option.label}</Text>
                  {option.detail ? <Text style={[styles.choiceDetail, chosen && styles.choiceLabelOn]}>{option.detail}</Text> : null}
                </PressableScale>
              );
            },
          )}
          {claim ? null : <Text style={styles.faint}>Pick one, then approve.</Text>}
        </View>
      ) : null}

      {rejecting ? (
        <ReasonBox
          value={reason}
          onChange={setReason}
          placeholder="Tell them why"
          sendLabel="Reject"
          onBack={() => setRejecting(false)}
          onSend={sendReject}
          busy={reject.isPending}
        />
      ) : (
        <View style={styles.actions}>
          <Action label="Reject" onPress={() => setRejecting(true)} disabled={busy} />
          <Action label="Approve" tone="primary" onPress={confirmApprove} disabled={busy || !claim} busy={approve.isPending} />
        </View>
      )}
    </View>
  );
}

/** "Fri 13 Nov, 23:00 to 04:00" on the city's clock. */
function whenText(startsAt: string, endsAt: string): string {
  const day = cityDate(startsAt);
  const from = cityClock(startsAt);
  const to = cityClock(endsAt);
  return [day, from && to ? `${from} to ${to}` : from].filter(Boolean).join(', ');
}

/**
 * A party a new host published, waiting before guests see it: what, who, when and where, the line-up,
 * and the full party page. Approve asks once more; Reject needs a reason the host reads.
 */
export function PartyReviewCard({ party }: { party: ReviewParty }) {
  const approve = useApprovePartyReview();
  const reject = useRejectPartyReview();
  const [rejecting, setRejecting] = useState(false);
  const [reason, setReason] = useState('');
  const busy = approve.isPending || reject.isPending;

  const venue = party.venueName ?? party.host.venueName;
  const lineup = lineupSummary(party);
  const terms = [
    typeof party.price === 'number' ? price(party.price) : null,
    typeof party.capacity === 'number' ? `${party.capacity} spots` : null,
    party.genre,
  ]
    .filter(Boolean)
    .join(', ');

  const confirmApprove = () =>
    Alert.alert(`Approve ${party.title}?`, 'It goes live and guests can take passes.', [
      { text: 'Cancel', style: 'cancel' },
      { text: 'Approve', onPress: () => approve.mutate(party.id, { onSuccess: success, onError: failed('Not approved') }) },
    ]);

  const sendReject = () =>
    reject.mutate({ id: party.id, reason: reason.trim() }, { onSuccess: success, onError: failed('Not rejected') });

  return (
    <View style={styles.card}>
      <View style={styles.text}>
        <Text style={styles.title}>{party.title}</Text>
        <Text style={styles.line}>
          {venue ?? 'No venue'} <Text style={styles.faintInline}>@{party.host.handle}</Text>
        </Text>
        <Text style={styles.line}>{whenText(party.startsAt, party.endsAt)}</Text>
        {lineup ? <Text style={styles.line}>{lineup}</Text> : null}
        {terms ? <Text style={styles.line}>{terms}</Text> : null}
        {party.description ? (
          <Text style={styles.quote} numberOfLines={4}>
            {party.description}
          </Text>
        ) : null}
      </View>

      <PressableScale
        onPress={() => router.push(`/party/${encodeURIComponent(party.id)}` as Href)}
        scaleTo={0.98}
        style={styles.mapButton}
        accessibilityRole="button"
        accessibilityLabel="Open the party page"
      >
        <Text style={styles.mapLabel}>Open the party page</Text>
        <Icon sfSymbol="chevron.right" ionicon="chevron-forward" size={14} color={colors.labelTertiary} />
      </PressableScale>

      {rejecting ? (
        <ReasonBox
          value={reason}
          onChange={setReason}
          placeholder="Tell the host what to change"
          sendLabel="Reject"
          onBack={() => setRejecting(false)}
          onSend={sendReject}
          busy={reject.isPending}
        />
      ) : (
        <View style={styles.actions}>
          <Action label="Reject" onPress={() => setRejecting(true)} disabled={busy} />
          <Action label="Approve" tone="primary" onPress={confirmApprove} disabled={busy} busy={approve.isPending} />
        </View>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  card: {
    backgroundColor: colors.surface,
    borderRadius: radii.card,
    padding: 14,
    gap: spacing.md,
  },
  text: {
    gap: 2,
  },
  title: {
    ...typography.headline,
    color: colors.label,
  },
  line: {
    ...typography.footnote,
    color: colors.labelSecondary,
  },
  faintInline: {
    color: colors.labelTertiary,
  },
  faint: {
    ...typography.footnote,
    color: colors.labelTertiary,
  },
  quote: {
    ...typography.subheadline,
    color: colors.label,
    marginTop: spacing.xs,
  },
  links: {
    gap: spacing.xs,
  },
  linkLine: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.sm,
    minHeight: 32,
    alignSelf: 'flex-start',
  },
  link: {
    ...typography.subheadline,
    fontWeight: weights.semibold,
    color: colors.tint,
  },
  mapButton: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.sm,
    minHeight: 44,
    borderRadius: radii.button,
    backgroundColor: colors.surfaceElevated,
    paddingHorizontal: spacing.md,
  },
  mapLabel: {
    ...typography.subheadline,
    fontWeight: weights.semibold,
    color: colors.label,
    flex: 1,
  },
  choices: {
    gap: spacing.xs,
  },
  choiceHeading: {
    ...typography.footnote,
    fontWeight: weights.semibold,
    color: colors.labelSecondary,
    marginBottom: spacing.xxs,
  },
  choice: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.sm,
    minHeight: 44,
    borderRadius: radii.chip,
    backgroundColor: colors.surfaceElevated,
    paddingHorizontal: spacing.md,
  },
  choiceOn: {
    backgroundColor: colors.label,
  },
  choiceLabel: {
    ...typography.subheadline,
    fontWeight: weights.semibold,
    color: colors.label,
    flex: 1,
  },
  choiceDetail: {
    ...typography.footnote,
    color: colors.labelSecondary,
    fontVariant: ['tabular-nums'],
  },
  choiceLabelOn: {
    color: colors.ink,
  },
  rejectBox: {
    gap: spacing.md,
  },
  reasonInput: {
    ...typography.subheadline,
    color: colors.label,
    backgroundColor: colors.surfaceElevated,
    borderRadius: radii.field,
    padding: spacing.md,
    minHeight: 64,
    textAlignVertical: 'top',
  },
  actions: {
    flexDirection: 'row',
    gap: spacing.sm,
  },
});
