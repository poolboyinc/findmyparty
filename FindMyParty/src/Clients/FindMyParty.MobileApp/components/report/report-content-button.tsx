import { useCallback, useRef, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import * as Haptics from 'expo-haptics';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import {
  BottomSheetBackdrop,
  BottomSheetModal,
  BottomSheetTextInput,
  BottomSheetView,
  type BottomSheetBackdropProps,
} from '@gorhom/bottom-sheet';
import { PressableScale } from '@/components/afterglow/motion';
import { Display } from '@/components/afterglow/text';
import { Icon } from '@/components/ui/icon';
import { PrimaryButton } from '@/components/ui/primary-button';
import { CONTENT_REPORT_REASONS, useReportContent, type ContentReportReason, type ReportKind } from '@/hooks/reports';
import { errorText } from '@/services/errorText';
import { withAccount } from '@/services/signInPrompt';
import { colors, layout, radii, spacing, typography } from '@/theme';

/** The most a report note may say (the server keeps 500 characters, as for reports on people). */
const NOTE_MAX = 500;

const NAMES: Record<ReportKind, string> = { party: 'party', venue: 'venue', sign: 'sign' };
const WHO: Record<ReportKind, string> = { party: 'The host', venue: 'The venue', sign: 'The advertiser' };

type Props = {
  kind: ReportKind;
  /** The party's, venue's or sign's id. */
  id: string;
};

/**
 * "Report this party" (or venue, or sign): a quiet line at the bottom of a page or card. It opens a sheet
 * with four reasons and an optional note, sends it to the platform admin, and says thanks.
 * Self-contained: drop it in, nothing else to wire. Signed out it asks to sign in first.
 *
 * Usage: `<ReportContentButton kind="party" id={party.id} />`
 */
export function ReportContentButton({ kind, id }: Props) {
  const sheet = useRef<BottomSheetModal>(null);
  const insets = useSafeAreaInsets();
  const [reason, setReason] = useState<ContentReportReason | null>(null);
  const [note, setNote] = useState('');
  const [sent, setSent] = useState(false);
  const report = useReportContent();
  const { reset } = report;
  const name = NAMES[kind];

  const open = () => {
    void withAccount(() => {
      setReason(null);
      setNote('');
      setSent(false);
      reset();
      sheet.current?.present();
    }, `You need an account to report a ${name}.`);
  };

  const send = () => {
    if (!reason) return;
    const trimmed = note.trim();
    report.mutate(
      { kind, targetId: id, reason, note: trimmed ? trimmed : undefined },
      {
        onSuccess: () => {
          Haptics.notificationAsync(Haptics.NotificationFeedbackType.Success);
          setSent(true);
        },
        onError: () => Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error),
      },
    );
  };

  const renderBackdrop = useCallback(
    (props: BottomSheetBackdropProps) => (
      <BottomSheetBackdrop {...props} appearsOnIndex={0} disappearsOnIndex={-1} opacity={0.5} pressBehavior="close" />
    ),
    [],
  );

  return (
    <>
      <Pressable
        onPress={open}
        hitSlop={layout.hitSlop}
        style={styles.link}
        accessibilityRole="button"
        accessibilityLabel={`Report this ${name}`}
        accessibilityHint="Tells us something is wrong with it"
      >
        {({ pressed }) => (
          <>
            <Icon sfSymbol="flag" ionicon="flag-outline" size={13} color={pressed ? colors.labelSecondary : colors.labelTertiary} />
            <Text style={[styles.linkText, pressed && styles.linkPressed]}>Report this {name}</Text>
          </>
        )}
      </Pressable>

      <BottomSheetModal
        ref={sheet}
        enableDynamicSizing
        enablePanDownToClose
        // Over the card it was opened from (the venue sheet, a sign's card), not instead of it.
        stackBehavior="push"
        keyboardBehavior="interactive"
        keyboardBlurBehavior="restore"
        android_keyboardInputMode="adjustResize"
        backdropComponent={renderBackdrop}
        handleIndicatorStyle={styles.handle}
        backgroundStyle={styles.background}
      >
        <BottomSheetView style={[styles.content, { paddingBottom: insets.bottom + spacing.lg }]}>
          <View style={styles.heading}>
            <Display size="sm" accessibilityRole="header">
              {sent ? 'Thanks for telling us' : `Report this ${name}`}
            </Display>
            <Text style={styles.sub}>
              {sent
                ? 'We look at every report and take down what breaks our rules.'
                : `What is wrong with it? ${WHO[kind]} is not told who reported it.`}
            </Text>
          </View>

          {sent ? (
            <PrimaryButton variant="secondary" label="Done" onPress={() => sheet.current?.dismiss()} />
          ) : (
            <>
              <View style={styles.card} accessibilityRole="radiogroup">
                {CONTENT_REPORT_REASONS.map((r, i) => (
                  <View key={r.reason}>
                    {i > 0 ? <View style={styles.line} /> : null}
                    <PressableScale
                      onPress={() => setReason(r.reason)}
                      scaleTo={0.98}
                      style={styles.row}
                      accessibilityRole="radio"
                      accessibilityLabel={r.label}
                      accessibilityState={{ checked: reason === r.reason }}
                    >
                      <Text style={styles.rowLabel}>{r.label}</Text>
                      {reason === r.reason ? <Icon sfSymbol="checkmark" ionicon="checkmark" size={17} color={colors.tint} /> : null}
                    </PressableScale>
                  </View>
                ))}
              </View>
              <BottomSheetTextInput
                value={note}
                onChangeText={(text) => setNote(text.slice(0, NOTE_MAX))}
                placeholder="Anything we should know (optional)"
                placeholderTextColor={colors.labelTertiary}
                style={styles.note}
                multiline
                maxLength={NOTE_MAX}
                accessibilityLabel="Note for the report, optional"
              />
              <PrimaryButton label="Send report" onPress={send} loading={report.isPending} disabled={!reason} />
              {report.error ? (
                <Text style={styles.error} accessibilityLiveRegion="polite">
                  {errorText(report.error)}
                </Text>
              ) : null}
            </>
          )}
        </BottomSheetView>
      </BottomSheetModal>
    </>
  );
}

const styles = StyleSheet.create({
  link: {
    flexDirection: 'row',
    alignItems: 'center',
    alignSelf: 'flex-start',
    gap: spacing.xs + 2,
    minHeight: layout.minTouchTarget,
  },
  linkText: {
    ...typography.footnote,
    color: colors.labelTertiary,
  },
  linkPressed: {
    color: colors.labelSecondary,
  },
  background: {
    backgroundColor: colors.surfaceElevated,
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
    gap: spacing.md,
  },
  heading: {
    gap: spacing.xs,
  },
  sub: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
  card: {
    backgroundColor: colors.surface,
    borderRadius: radii.card,
    paddingHorizontal: spacing.base,
  },
  line: {
    height: StyleSheet.hairlineWidth,
    backgroundColor: colors.separator,
  },
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.md,
    minHeight: layout.listItemHeightTall - 4,
  },
  rowLabel: {
    ...typography.body,
    color: colors.label,
    flex: 1,
  },
  note: {
    ...typography.body,
    color: colors.label,
    backgroundColor: colors.surface,
    borderRadius: radii.field,
    paddingHorizontal: spacing.base,
    paddingTop: spacing.md,
    paddingBottom: spacing.md,
    minHeight: 88,
    textAlignVertical: 'top',
  },
  error: {
    ...typography.subheadline,
    color: colors.danger,
  },
});
