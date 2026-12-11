import { memo, useCallback, useMemo, useReducer, useRef, useState } from 'react';
import { Keyboard, RefreshControl, ScrollView, StatusBar, StyleSheet, Text, TextInput, View, type ListRenderItem } from 'react-native';
import Animated, { FadeIn, FadeOut, LinearTransition } from 'react-native-reanimated';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useFocusEffect } from '@react-navigation/native';
import { router } from 'expo-router';
import { PressableScale } from '@/components/afterglow/motion';
import { Empty, Failed, Loading } from '@/components/afterglow/state';
import { Display } from '@/components/afterglow/text';
import {
  DEFAULT_FILTER,
  FILTERS,
  cityName,
  matchesFilter,
  matchesSearch,
  matchesTaste,
  splitFeed,
  type Filter,
} from '@/components/finding/feed';
import { dateText } from '@/components/finding/format';
import { PartyCard, PartyRow } from '@/components/finding/party-card';
import { useNow } from '@/components/finding/use-now';
import { FilterChip } from '@/components/ui/filter-chip';
import { Icon } from '@/components/ui/icon';
import { SectionHeader } from '@/components/ui/section-header';
import { useCities, useParties, useProfile } from '@/hooks/queries';
import { EmptyCityCard } from '@/components/city/empty-city-card';
import { useHomeCity } from '@/hooks/useHomeCity';
import { useSavedItems } from '@/hooks/useSaved';
import { colors, layout, radii, spacing, typography } from '@/theme';
import type { Party } from '@/types/api';

// Rows glide to their new place when a filter, a search or a refresh changes the list. The list's own
// item animation, so the minute tick (which only changes a row's words) does not set every row springing.
const glide = LinearTransition.springify();

function openParty(id: string) {
  router.push(`/party/${id}`);
}

/** The feed as one flat list: a section title, its parties, the next title. */
type FeedItem =
  | { kind: 'section'; key: string; title: string; live: boolean }
  | { kind: 'card'; key: string; party: Party; first: boolean }
  | { kind: 'row'; key: string; party: Party; first: boolean };

type CardItemProps = {
  party: Party;
  first: boolean;
  match: boolean;
  saved: boolean;
  onOpen: (id: string) => void;
  onToggleSaved: (id: string) => void;
};

/** A glowing card. Memoised: the minute tick does not touch it, only its own data or heart does. */
const FeedCard = memo(function FeedCard({ party, first, match, saved, onOpen, onToggleSaved }: CardItemProps) {
  return (
    <View style={[styles.inset, !first && styles.cardGap]}>
      <PartyCard
        party={party}
        match={match}
        onPress={() => onOpen(party.id)}
        saved={saved}
        onToggleSaved={() => onToggleSaved(party.id)}
      />
    </View>
  );
});

type RowItemProps = {
  party: Party;
  first: boolean;
  match: boolean;
  now: number;
  onOpen: (id: string) => void;
};

/** A later or coming-up row, with the hairline above every row but the first in its section. */
const FeedRow = memo(function FeedRow({ party, first, match, now, onOpen }: RowItemProps) {
  return (
    <View style={styles.inset}>
      {first ? null : <View style={styles.rowLine} />}
      <PartyRow party={party} now={now} match={match} onPress={() => onOpen(party.id)} />
    </View>
  );
});

const keyOf = (item: FeedItem) => item.key;

export default function TonightScreen() {
  const insets = useSafeAreaInsets();
  const now = useNow();
  const { slug, city, setCity } = useHomeCity();
  const { data, error, isPending, refetch } = useParties(slug);
  const { data: cities } = useCities();
  // The chosen city has nothing at all yet: offer the one with the most venues instead of an empty list.
  const elsewhere =
    data && data.length === 0 && city
      ? [...(cities ?? [])].filter((c) => c.slug !== city.slug && c.venueCount > 0).sort((a, b) => b.venueCount - a.venueCount)[0]
      : undefined;
  // ✦ and "For you" follow the sound saved on the account.
  const taste = useProfile().data?.taste ?? NO_TASTE;
  const { isSaved, toggle: toggleSaved } = useSavedItems();
  const [chosen, setChosen] = useState<Filter>(DEFAULT_FILTER);
  const [query, setQuery] = useState('');
  const [searching, setSearching] = useState(false);
  const [refreshing, setRefreshing] = useState(false);

  // "For you" needs a picked sound; without one the chip is not there, and neither is its filter.
  const hasTaste = taste.length > 0;
  const chips = FILTERS.filter((label) => label !== 'For you' || hasTaste);
  const filter: Filter = chosen === 'For you' && !hasTaste ? 'All' : chosen;
  const isMatch = (party: Party) => hasTaste && matchesTaste(party.genre, taste);

  const toggleSearch = () => {
    if (searching) {
      setQuery('');
      Keyboard.dismiss();
    }
    setSearching(!searching);
  };

  // react-native-screens can hand a tab back with its view recycled and nothing to repaint it.
  // A fresh render on every focus avoids the black screen; the same focus also brings in new parties.
  const [, rerender] = useReducer((n: number) => n + 1, 0);
  const firstFocus = useRef(true);
  useFocusEffect(
    useCallback(() => {
      rerender();
      if (firstFocus.current) {
        firstFocus.current = false;
        return;
      }
      refetch();
    }, [refetch]),
  );

  const onRefresh = useCallback(async () => {
    setRefreshing(true);
    try {
      await refetch();
    } finally {
      setRefreshing(false);
    }
  }, [refetch]);

  const feed = useMemo(
    () => splitFeed((data ?? []).filter((p) => matchesSearch(p, query) && matchesFilter(p, filter, now, taste)), now),
    [data, query, filter, now, taste],
  );
  const shown = feed.glowing.length + feed.later.length + feed.comingUp.length;
  const narrowed = filter !== 'All' || query.trim().length > 0;

  const items = useMemo(() => {
    // While the city has nothing at all, the list stays empty so the "try another city" card shows.
    if (elsewhere) return [];
    const list: FeedItem[] = [];
    if (feed.glowing.length > 0) list.push({ kind: 'section', key: 'section-glowing', title: 'Glowing now', live: true });
    feed.glowing.forEach((party, i) => list.push({ kind: 'card', key: party.id, party, first: i === 0 }));
    if (feed.later.length > 0) list.push({ kind: 'section', key: 'section-later', title: 'Later tonight', live: false });
    feed.later.forEach((party, i) => list.push({ kind: 'row', key: party.id, party, first: i === 0 }));
    if (feed.comingUp.length > 0) list.push({ kind: 'section', key: 'section-coming-up', title: 'Coming up', live: false });
    feed.comingUp.forEach((party, i) => list.push({ kind: 'row', key: party.id, party, first: i === 0 }));
    return list;
  }, [feed, elsewhere]);

  const cellInputs = useMemo(() => ({ now, isSaved, taste }), [now, isSaved, taste]);
  const toggleSavedParty = useCallback((id: string) => toggleSaved('party', id), [toggleSaved]);

  const renderItem: ListRenderItem<FeedItem> = ({ item }) => {
    if (item.kind === 'section') {
      return (
        <View style={[styles.inset, styles.sectionHeader]}>
          <SectionHeader title={item.title} live={item.live} />
        </View>
      );
    }
    if (item.kind === 'card') {
      return (
        <FeedCard
          party={item.party}
          first={item.first}
          match={isMatch(item.party)}
          saved={isSaved('party', item.party.id)}
          onOpen={openParty}
          onToggleSaved={toggleSavedParty}
        />
      );
    }
    return <FeedRow party={item.party} first={item.first} match={isMatch(item.party)} now={now} onOpen={openParty} />;
  };

  const emptyState = isPending ? (
    <Loading />
  ) : !data ? (
    <Failed error={error} onRetry={() => refetch()} />
  ) : elsewhere && city ? (
    <View style={styles.elsewhere}>
      <EmptyCityCard cityName={city.name} suggestedName={elsewhere.name} onSwitch={() => setCity(elsewhere.slug).catch(() => undefined)} />
    </View>
  ) : shown === 0 ? (
    filter === 'Tonight' && !query.trim() ? (
      <Empty title="Nothing on tonight" body="Tap Tonight again to see the nights coming up." />
    ) : narrowed ? (
      <Empty title="No matches" body="Try another search or filter." />
    ) : (
      <Empty title="Nothing on yet" body="Parties show up here as soon as venues announce them." />
    )
  ) : null;

  const header = (
    <>
      <View style={[styles.inset, styles.header]}>
        <View style={styles.headerText}>
          <Display size="lg" accessibilityRole="header">
            Tonight
          </Display>
          <Text style={styles.sub}>
            {dateText(now)}, {cityName(slug, city)}
          </Text>
        </View>
        <PressableScale
          onPress={toggleSearch}
          scaleTo={0.92}
          hitSlop={layout.hitSlop}
          style={styles.searchButton}
          accessibilityRole="button"
          accessibilityLabel={searching ? 'Close search' : 'Search parties'}
        >
          <Icon
            sfSymbol={searching ? 'xmark' : 'magnifyingglass'}
            ionicon={searching ? 'close' : 'search'}
            size={18}
            color={colors.label}
          />
        </PressableScale>
      </View>

      {searching ? (
        <Animated.View entering={FadeIn.duration(160)} exiting={FadeOut.duration(120)} style={[styles.inset, styles.searchRow]}>
          <View style={styles.search}>
            <Icon sfSymbol="magnifyingglass" ionicon="search" size={17} color={colors.labelTertiary} />
            <TextInput
              value={query}
              onChangeText={setQuery}
              placeholder="Party, venue or genre"
              placeholderTextColor={colors.labelTertiary}
              style={styles.searchInput}
              returnKeyType="search"
              autoCapitalize="none"
              autoCorrect={false}
              autoFocus
              accessibilityLabel="Search parties"
            />
            {query.length > 0 ? (
              <PressableScale
                onPress={() => setQuery('')}
                hitSlop={layout.hitSlop}
                accessibilityRole="button"
                accessibilityLabel="Clear search"
              >
                <Icon sfSymbol="xmark.circle.fill" ionicon="close-circle" size={18} color={colors.labelTertiary} />
              </PressableScale>
            ) : null}
          </View>
        </Animated.View>
      ) : null}

      <Animated.View layout={glide}>
        <ScrollView
          horizontal
          showsHorizontalScrollIndicator={false}
          keyboardShouldPersistTaps="handled"
          style={styles.chips}
          contentContainerStyle={styles.chipsContent}
        >
          {chips.map((label) => (
            <FilterChip
              key={label}
              label={label === 'For you' ? '✦ For you' : label}
              accessibilityLabel={label}
              selected={filter === label}
              // The chip that is on turns off again, back to everything.
              onPress={() => setChosen(filter === label ? 'All' : label)}
            />
          ))}
        </ScrollView>
      </Animated.View>
    </>
  );

  return (
    <View style={styles.root}>
      <StatusBar barStyle="light-content" translucent backgroundColor="transparent" />
      <Animated.FlatList
        data={items}
        renderItem={renderItem}
        keyExtractor={keyOf}
        // Cells redraw when the clock, the hearts or the sound change; the memoised rows decide what really moves.
        extraData={cellInputs}
        itemLayoutAnimation={glide}
        ListHeaderComponent={header}
        ListEmptyComponent={emptyState}
        contentContainerStyle={[
          styles.content,
          {
            paddingTop: insets.top + spacing.md,
            paddingBottom: insets.bottom + layout.floatingTabBarHeight + layout.floatingTabBarBottomOffset + spacing.base,
          },
        ]}
        keyboardDismissMode="on-drag"
        keyboardShouldPersistTaps="handled"
        showsVerticalScrollIndicator={false}
        initialNumToRender={10}
        windowSize={11}
        refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} tintColor={colors.labelSecondary} />}
      />
    </View>
  );
}

const NO_TASTE: string[] = [];
const SEARCH_BUTTON = 40;

const styles = StyleSheet.create({
  elsewhere: {
    paddingHorizontal: spacing.base,
    paddingTop: spacing.lg,
  },
  root: {
    flex: 1,
    backgroundColor: colors.bg,
  },
  content: {
    // Lets the loading, failed and empty states centre in the room under the header.
    flexGrow: 1,
  },
  inset: {
    paddingHorizontal: layout.screenMargin,
  },
  header: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.md,
  },
  headerText: {
    flex: 1,
  },
  sub: {
    ...typography.footnote,
    color: colors.labelSecondary,
    marginTop: spacing.xs,
  },
  searchButton: {
    width: SEARCH_BUTTON,
    height: SEARCH_BUTTON,
    borderRadius: radii.card,
    backgroundColor: colors.surfaceElevated,
    alignItems: 'center',
    justifyContent: 'center',
  },
  searchRow: {
    marginTop: spacing.md,
  },
  search: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.sm,
    minHeight: layout.minTouchTarget,
    paddingHorizontal: spacing.md,
    borderRadius: radii.field,
    backgroundColor: colors.surface,
  },
  searchInput: {
    ...typography.body,
    // A line height on a single-line input pushes the text off centre on iOS.
    lineHeight: undefined,
    flex: 1,
    color: colors.label,
    paddingVertical: spacing.sm,
  },
  chips: {
    flexGrow: 0,
    marginTop: spacing.md + 2,
  },
  chipsContent: {
    gap: spacing.sm,
    paddingHorizontal: layout.screenMargin,
  },
  sectionHeader: {
    marginTop: spacing.base + 2,
    marginBottom: spacing.sm,
  },
  cardGap: {
    marginTop: spacing.md,
  },
  rowLine: {
    height: StyleSheet.hairlineWidth,
    backgroundColor: colors.hairline,
  },
});
