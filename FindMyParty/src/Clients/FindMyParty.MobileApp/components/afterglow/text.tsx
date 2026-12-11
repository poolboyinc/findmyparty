import { Text, type TextProps } from 'react-native';
import { colors, display } from '@/theme';

type Props = TextProps & {
  /** xl 52 · lg 36 · md 28 · sm 22 · xs 17. Default md. */
  size?: keyof typeof display;
  color?: string;
};

/** Display sizes are already large; past this Dynamic Type only pushes names off the screen. */
const DISPLAY_MAX_SCALE = 1.2;

/** Coolvetica, for names and big moments only: venue, party, screen title, "You're in." */
export function Display({ size = 'md', color = colors.label, style, maxFontSizeMultiplier = DISPLAY_MAX_SCALE, ...rest }: Props) {
  return <Text {...rest} maxFontSizeMultiplier={maxFontSizeMultiplier} style={[display[size], { color }, style]} />;
}
