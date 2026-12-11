import { ReactElement, ReactNode, Ref } from 'react';
import {
  KeyboardAvoidingView,
  Platform,
  RefreshControlProps,
  ScrollView,
  StyleProp,
  StyleSheet,
  View,
  ViewStyle,
} from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { HostHeader } from '@/components/host/host-header';
import { colors, layout, spacing } from '@/theme';

type Props = {
  /** When provided, a `HostHeader` is rendered with this title. Omit on screens
   *  that supply their own header. */
  title?: string;
  /** Show the back button in the header. Tab-root screens pass `false`; pushed
   *  screens leave the default `true`. Only meaningful when `title` is set. */
  showBack?: boolean;
  /** Override the header's default `router.back()` behavior. */
  onBack?: () => void;
  /** Disables the header back button (e.g. during async submission). */
  headerDisabled?: boolean;
  /** When false, children render in a plain `View` (the screen manages its own
   *  list/scroll). Defaults to true. */
  scroll?: boolean;
  /** Pull-to-refresh control forwarded to the `ScrollView` (scroll mode only). */
  refreshControl?: ReactElement<RefreshControlProps>;
  /** Extra style merged into the scroll content container / non-scroll body. */
  contentContainerStyle?: StyleProp<ViewStyle>;
  /** Wrap content in a `KeyboardAvoidingView`. Defaults to true. */
  keyboardAvoiding?: boolean;
  /** The scroll view (scroll mode only), e.g. to scroll to the top. */
  scrollRef?: Ref<ScrollView>;
  children: ReactNode;
};

/**
 * Standard host screen scaffold. Solid `colors.bg` root, an optional
 * `HostHeader`, keyboard avoidance, and a scroll body whose bottom padding
 * clears the floating tab bar. Neutral, so each screen owns its content.
 *
 * Usage:
 *   // Tab-root screen — header without a back button:
 *   <AdminScreen title="Parties" showBack={false}>…</AdminScreen>
 *
 *   // Pushed screen with pull-to-refresh:
 *   <AdminScreen title="Bookings" refreshControl={<RefreshControl … />}>…</AdminScreen>
 *
 *   // Screen managing its own FlatList:
 *   <AdminScreen title="Bookings" scroll={false}><MyList /></AdminScreen>
 */
export function AdminScreen({
  title,
  showBack = true,
  onBack,
  headerDisabled = false,
  scroll = true,
  refreshControl,
  contentContainerStyle,
  keyboardAvoiding = true,
  scrollRef,
  children,
}: Props) {
  const insets = useSafeAreaInsets();

  // Content must clear the floating tab bar + home indicator.
  const bottomClearance =
    layout.floatingTabBarHeight +
    insets.bottom +
    layout.floatingTabBarBottomOffset +
    spacing.base;

  const header = title ? (
    <HostHeader title={title} showBack={showBack} onBack={onBack} disabled={headerDisabled} />
  ) : null;

  // When a header is rendered, it already pads for `insets.top`. When it isn't
  // (tab-root screens that bring their own title inside the scroll), the body
  // must add the top safe-area itself so content doesn't sit under the
  // Dynamic Island / notch.
  const topPadding = header ? spacing.lg : insets.top + spacing.lg;

  const body = scroll ? (
    <ScrollView
      ref={scrollRef}
      contentContainerStyle={[
        styles.scrollContent,
        { paddingTop: topPadding, paddingBottom: bottomClearance },
        contentContainerStyle,
      ]}
      keyboardShouldPersistTaps="handled"
      // Drag the form down to put the keyboard away, as in Mail and Notes.
      keyboardDismissMode="interactive"
      showsVerticalScrollIndicator={false}
      refreshControl={refreshControl}
    >
      {children}
    </ScrollView>
  ) : (
    <View
      style={[
        styles.plainBody,
        { paddingTop: topPadding },
        contentContainerStyle,
      ]}
    >
      {children}
    </View>
  );

  return (
    <View style={styles.root}>
      {header}
      {keyboardAvoiding ? (
        <KeyboardAvoidingView
          style={styles.fill}
          behavior={Platform.OS === 'ios' ? 'padding' : undefined}
        >
          {body}
        </KeyboardAvoidingView>
      ) : (
        body
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.bg,
  },
  fill: {
    flex: 1,
  },
  scrollContent: {
    flexGrow: 1,
    paddingHorizontal: layout.screenMargin,
    // `paddingTop` is computed in the component to layer in the safe-area
    // inset when no header is rendered.
  },
  plainBody: {
    flex: 1,
  },
});
