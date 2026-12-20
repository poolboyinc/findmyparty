import { memo, useCallback, useEffect, useMemo, useRef, useState, type ComponentProps } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import * as Haptics from 'expo-haptics';
import Mapbox, { Camera, CircleLayer, FillLayer, LineLayer, MapView, ShapeSource } from '@rnmapbox/maps';
import { CityStyle } from '@/components/city/city-style';
import { BACKDROP_CAMERA, LAYER, MAP_STYLE_URL, type LngLat } from '@/components/city/constants';
import { pickFootprint } from '@/components/city/footprint';
import { ApiConstants } from '@/constants/api';
import { colors, radii, spacing, typography } from '@/theme';
import type { PickedPlace } from './host-application';

if (ApiConstants.MapboxPublicToken) {
  Mapbox.setAccessToken(ApiConstants.MapboxPublicToken);
}

type MapPress = Parameters<NonNullable<ComponentProps<typeof MapView>['onPress']>>[0];

/** Close enough that every building is drawn and one is easy to hit with a finger. */
const PICK_ZOOM = 16.6;
/** Points around a stored place in which its building is looked for once the map has drawn. */
const SEARCH_PT = 40;

/** The picked building (or the pin) as GeoJSON for the layers below. */
function shapesOf(place: PickedPlace | null) {
  const empty = { type: 'FeatureCollection' as const, features: [] };
  if (!place) return { building: empty, pin: empty };
  const point = {
    type: 'FeatureCollection' as const,
    features: [{ type: 'Feature' as const, properties: {}, geometry: { type: 'Point' as const, coordinates: [place.longitude, place.latitude] } }],
  };
  if (!place.ring) return { building: empty, pin: point };
  return {
    building: {
      type: 'FeatureCollection' as const,
      features: [{ type: 'Feature' as const, properties: {}, geometry: { type: 'Polygon' as const, coordinates: [place.ring] } }],
    },
    pin: empty,
  };
}

/** Looks for the building under a stored place once the map has drawn, so a prefilled place shows its outline. */
async function ringAt(map: MapView | null, place: PickedPlace): Promise<number[][] | null> {
  if (!map) return null;
  try {
    const at: LngLat = [place.longitude, place.latitude];
    const [x, y] = await map.getPointInView(at);
    const result = await map.queryRenderedFeaturesInRect([y - SEARCH_PT, x + SEARCH_PT, y + SEARCH_PT, x - SEARCH_PT], [], [LAYER.buildings]);
    return pickFootprint(at, result?.features ?? [])?.ring ?? null;
  } catch {
    return null;
  }
}

/** The picked building, or the pin where no building was found. */
function PlaceLayers({ place, id }: { place: PickedPlace | null; id: string }) {
  const shapes = useMemo(() => shapesOf(place), [place]);
  return (
    <>
      <ShapeSource id={`${id}-building`} shape={shapes.building}>
        <FillLayer id={`${id}-building-fill`} style={BUILDING_FILL} />
        <LineLayer id={`${id}-building-line`} style={BUILDING_LINE} />
      </ShapeSource>
      <ShapeSource id={`${id}-pin`} shape={shapes.pin}>
        <CircleLayer id={`${id}-pin-glow`} style={PIN_GLOW} />
        <CircleLayer id={`${id}-pin-dot`} style={PIN_DOT} />
      </ShapeSource>
    </>
  );
}

type PickerProps = {
  value: PickedPlace | null;
  onChange: (place: PickedPlace) => void;
  /** Where the map opens when nothing is picked yet: the user's city. */
  center: LngLat | null;
  error?: string | null;
};

/**
 * "Where is it?": a flat map of the city. A tap on a building picks it and draws its outline; a tap
 * where the map has no building drops a pin. The tapped point is what is stored, so it always lies in
 * the building and the venue later stands on that roof.
 */
export const PlacePicker = memo(function PlacePicker({ value, onChange, center, error }: PickerProps) {
  const mapRef = useRef<MapView>(null);
  const cameraRef = useRef<Camera>(null);
  const looked = useRef(false);
  const start = useRef<LngLat>(value ? [value.longitude, value.latitude] : (center ?? BACKDROP_CAMERA.center)).current;

  // The city may load after the map opened on the default one: go there, unless something is picked already.
  const centerKey = center ? center.join(',') : null;
  const hasValue = !!value;
  useEffect(() => {
    if (!centerKey || hasValue) return;
    const [longitude, latitude] = centerKey.split(',').map(Number);
    if (longitude === start[0] && latitude === start[1]) return;
    cameraRef.current?.setCamera({ centerCoordinate: [longitude, latitude], zoomLevel: PICK_ZOOM, animationDuration: 0 });
    // Only the first arrival of the city moves the map; later the user is moving it.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [centerKey]);

  const handlePress = useCallback(
    async (press: MapPress) => {
      const geometry = press.geometry;
      if (geometry?.type !== 'Point') return;
      const [longitude, latitude] = geometry.coordinates as LngLat;
      const x: unknown = press.properties?.screenPointX;
      const y: unknown = press.properties?.screenPointY;
      let ring: number[][] | null = null;
      if (typeof x === 'number' && typeof y === 'number' && mapRef.current) {
        try {
          const under = await mapRef.current.queryRenderedFeaturesAtPoint([x, y], [], [LAYER.buildings]);
          ring = pickFootprint([longitude, latitude], under?.features ?? [])?.ring ?? null;
        } catch {
          // The map could not answer: a pin then.
        }
      }
      Haptics.selectionAsync();
      onChange({ latitude, longitude, ring });
    },
    [onChange],
  );

  // A place filled in from before (applying again) has no outline yet: find it once the map has drawn.
  const handleIdle = useCallback(() => {
    if (looked.current || !value || value.ring) return;
    looked.current = true;
    void ringAt(mapRef.current, value).then((ring) => {
      if (ring) onChange({ ...value, ring });
    });
  }, [value, onChange]);

  const hint = error ?? (value ? (value.ring ? 'Building picked. Tap another to change it.' : 'Pin dropped. Tap your building to pick it.') : 'Tap your building.');

  if (!ApiConstants.MapboxPublicToken) {
    return (
      <View style={[styles.frame, styles.off]}>
        <Text style={styles.offText}>The map is not available in this build.</Text>
      </View>
    );
  }

  return (
    <View style={styles.wrap}>
      <View style={[styles.frame, error ? styles.frameError : null]}>
        <MapView
          ref={mapRef}
          style={StyleSheet.absoluteFill}
          styleURL={MAP_STYLE_URL}
          pitchEnabled={false}
          rotateEnabled={false}
          compassEnabled={false}
          scaleBarEnabled={false}
          logoEnabled
          attributionEnabled
          onPress={handlePress}
          onMapIdle={handleIdle}
          accessibilityLabel="Map. Tap your building."
        >
          <Camera ref={cameraRef} defaultSettings={{ centerCoordinate: start, zoomLevel: PICK_ZOOM, pitch: 0, heading: 0 }} />
          <CityStyle />
          <PlaceLayers place={value} id="place-pick" />
        </MapView>
      </View>
      <Text style={[styles.hint, error ? styles.hintError : null]} accessibilityLiveRegion="polite">
        {hint}
      </Text>
    </View>
  );
});

type PreviewProps = {
  latitude: number;
  longitude: number;
  height?: number;
};

/** A still look at a place: its building outlined (or a pin), no touches. For the admin's review cards. */
export const PlacePreview = memo(function PlacePreview({ latitude, longitude, height = 180 }: PreviewProps) {
  const mapRef = useRef<MapView>(null);
  const [place, setPlace] = useState<PickedPlace>({ latitude, longitude, ring: null });
  const looked = useRef(false);

  const handleIdle = useCallback(() => {
    if (looked.current) return;
    looked.current = true;
    void ringAt(mapRef.current, { latitude, longitude, ring: null }).then((ring) => {
      if (ring) setPlace({ latitude, longitude, ring });
    });
  }, [latitude, longitude]);

  if (!ApiConstants.MapboxPublicToken) return null;

  return (
    <View style={[styles.frame, { height }]} pointerEvents="none" accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
      <MapView
        ref={mapRef}
        style={StyleSheet.absoluteFill}
        styleURL={MAP_STYLE_URL}
        scrollEnabled={false}
        zoomEnabled={false}
        pitchEnabled={false}
        rotateEnabled={false}
        compassEnabled={false}
        scaleBarEnabled={false}
        attributionEnabled={false}
        logoEnabled
        onMapIdle={handleIdle}
      >
        <Camera defaultSettings={{ centerCoordinate: [longitude, latitude], zoomLevel: PICK_ZOOM, pitch: 0, heading: 0 }} />
        <CityStyle />
        <PlaceLayers place={place} id="place-preview" />
      </MapView>
    </View>
  );
});

// The picked place is "you" on the map: cyan, as your dot and your route are.
const BUILDING_FILL: ComponentProps<typeof FillLayer>['style'] = {
  fillColor: colors.you,
  fillOpacity: 0.35,
};

const BUILDING_LINE: ComponentProps<typeof LineLayer>['style'] = {
  lineColor: colors.you,
  lineWidth: 2,
};

const PIN_GLOW: ComponentProps<typeof CircleLayer>['style'] = {
  circleColor: colors.you,
  circleRadius: 16,
  circleOpacity: 0.25,
};

const PIN_DOT: ComponentProps<typeof CircleLayer>['style'] = {
  circleColor: colors.you,
  circleRadius: 6,
  circleStrokeColor: colors.label,
  circleStrokeWidth: 2,
};

const styles = StyleSheet.create({
  wrap: {
    gap: spacing.sm,
  },
  frame: {
    height: 240,
    borderRadius: radii.card,
    overflow: 'hidden',
    backgroundColor: colors.surface,
  },
  frameError: {
    borderWidth: 1,
    borderColor: colors.danger,
  },
  off: {
    alignItems: 'center',
    justifyContent: 'center',
    padding: spacing.base,
  },
  offText: {
    ...typography.footnote,
    color: colors.labelSecondary,
    textAlign: 'center',
  },
  hint: {
    ...typography.footnote,
    color: colors.labelSecondary,
    paddingHorizontal: spacing.xs,
  },
  hintError: {
    color: colors.danger,
  },
});
