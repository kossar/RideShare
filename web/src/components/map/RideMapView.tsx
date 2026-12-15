import RouteRoundedIcon from "@mui/icons-material/RouteRounded";
import { Box, Button, Paper, Stack, Typography } from "@mui/material";
import { useTheme } from "@mui/material/styles";
import L from "leaflet";
import "leaflet/dist/leaflet.css";
import { useCallback, useEffect, useMemo, useRef } from "react";
import { useTranslation } from "react-i18next";
import type { TransportAdListModel } from "../../api/types";
import {
  estimateRouteMetrics,
  formatRouteSummary,
  hasValidRouteCoordinates,
} from "../../helpers/routeMetrics";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import {
  canRenderLeafletVectors,
  createBaseLeafletMap,
  DEFAULT_ZOOM,
  ESTONIA_CENTER,
  fitMapToBounds,
  getMapThemeSx,
} from "./leafletHelpers";

export interface CorridorLine {
  originLat?: number | null;
  originLng?: number | null;
  destLat?: number | null;
  destLng?: number | null;
}

export interface RideMapViewProps {
  items: TransportAdListModel[];
  selectedAdId: string | null;
  hoveredAdId?: string | null;
  focusTick?: number;
  onSelectAd: (id: string) => void;
  onOpenAd?: (item: TransportAdListModel) => void;
  corridor?: CorridorLine | null;
  visible?: boolean;
}

interface AdLayerRefs {
  line: L.Polyline;
  startMarker: L.CircleMarker;
  destMarker: L.CircleMarker;
}

const RideMapView = ({
  items,
  selectedAdId,
  hoveredAdId = null,
  focusTick = 0,
  onSelectAd,
  onOpenAd,
  corridor = null,
  visible = true,
}: RideMapViewProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const theme = useTheme();
  const isDark = theme.palette.mode === "dark";

  const containerRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<L.Map | null>(null);
  const layerGroupRef = useRef<L.LayerGroup | null>(null);
  const adLayersRef = useRef<Map<string, AdLayerRefs>>(new Map());
  const adBoundsRef = useRef<Map<string, L.LatLngBounds>>(new Map());
  const lastBoundsRef = useRef<L.LatLngBounds | null>(null);
  const mapClickIdRef = useRef<string | null>(null);
  const lastFocusTickRef = useRef(focusTick);

  const onSelectRef = useRef(onSelectAd);
  onSelectRef.current = onSelectAd;
  const onOpenRef = useRef(onOpenAd);
  onOpenRef.current = onOpenAd;
  const selectedAdIdRef = useRef(selectedAdId);
  selectedAdIdRef.current = selectedAdId;
  const hoveredAdIdRef = useRef(hoveredAdId);
  hoveredAdIdRef.current = hoveredAdId;

  const plottedItems = useMemo(
    () =>
      items.filter((item) =>
        hasValidRouteCoordinates(
          item.startLatitude,
          item.startLongitude,
          item.destinationLatitude,
          item.destinationLongitude
        )
      ),
    [items]
  );

  const highlightedItem = useMemo(() => {
    if (selectedAdId) {
      const selected = plottedItems.find((item) => item.id === selectedAdId);
      if (selected) return selected;
    }
    if (hoveredAdId) {
      return plottedItems.find((item) => item.id === hoveredAdId) ?? null;
    }
    return null;
  }, [hoveredAdId, plottedItems, selectedAdId]);

  const getValidWaypoints = (item: TransportAdListModel) =>
    [...(item.stopLocations ?? [])]
      .sort((a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0))
      .filter(
        (s) =>
          typeof s.latitude === "number" &&
          typeof s.longitude === "number" &&
          Number.isFinite(s.latitude) &&
          Number.isFinite(s.longitude)
      )
      .map((s) => ({ latitude: s.latitude as number, longitude: s.longitude as number }));

  const highlightedSummary = useMemo(() => {
    if (!highlightedItem) return null;
    const metrics = estimateRouteMetrics(
      highlightedItem.startLatitude!,
      highlightedItem.startLongitude!,
      highlightedItem.destinationLatitude!,
      highlightedItem.destinationLongitude!,
      getValidWaypoints(highlightedItem)
    );
    return formatRouteSummary(metrics, t);
  }, [highlightedItem, t]);

  // Initialize Leaflet map once
  useEffect(() => {
    const container = containerRef.current;
    if (!container || mapRef.current) return;

    const { map, layerGroup } = createBaseLeafletMap(container);
    const adLayers = adLayersRef.current;
    const adBounds = adBoundsRef.current;
    mapRef.current = map;
    layerGroupRef.current = layerGroup;

    return () => {
      map.stop();
      map.remove();
      mapRef.current = null;
      layerGroupRef.current = null;
      adLayers.clear();
      adBounds.clear();
      lastBoundsRef.current = null;
    };
  }, []);

  // Re-measure and re-fit bounds when switching mobile List/Map toggle
  useEffect(() => {
    if (!visible || !mapRef.current) return;
    const map = mapRef.current;
    const rafId = window.requestAnimationFrame(() => {
      if (mapRef.current !== map) return;
      map.invalidateSize({ animate: false });
      const selectedBounds = selectedAdIdRef.current
        ? adBoundsRef.current.get(selectedAdIdRef.current)
        : undefined;
      if (selectedBounds) {
        fitMapToBounds(map, selectedBounds, { padding: [52, 52], maxZoom: 11, animate: false });
      } else if (lastBoundsRef.current) {
        fitMapToBounds(map, lastBoundsRef.current, {
          padding: [36, 36],
          maxZoom: 12,
          animate: false,
        });
      }
    });
    return () => window.cancelAnimationFrame(rafId);
  }, [visible]);

  // Render ride routes, markers, popups, and optional searched corridor
  // (decoupled from selectedAdId/hoveredAdId so clicking a marker keeps its popup open & preserves zoom/pan)
  useEffect(() => {
    const map = mapRef.current;
    const group = layerGroupRef.current;
    if (!map || !group) return;

    group.clearLayers();
    adLayersRef.current.clear();
    adBoundsRef.current.clear();
    const boundsPoints: L.LatLngExpression[] = [];
    const canRenderVectors = canRenderLeafletVectors();

    if (corridor) {
      const hasOriginPt =
        typeof corridor.originLat === "number" && typeof corridor.originLng === "number";
      const hasDestPt =
        typeof corridor.destLat === "number" && typeof corridor.destLng === "number";
      const corridorPoints: [number, number][] = [];
      if (hasOriginPt) corridorPoints.push([corridor.originLat!, corridor.originLng!]);
      if (hasDestPt) corridorPoints.push([corridor.destLat!, corridor.destLng!]);

      if (canRenderVectors) {
        if (hasOriginPt && hasDestPt) {
          L.polyline(corridorPoints, {
            color: theme.palette.warning.main,
            weight: 4,
            dashArray: "8 8",
            opacity: 0.85,
          }).addTo(group);
        } else if (corridorPoints.length === 1) {
          L.circleMarker(corridorPoints[0], {
            radius: 10,
            color: theme.palette.warning.main,
            fillColor: theme.palette.warning.main,
            fillOpacity: 0.35,
            weight: 3,
          }).addTo(group);
        }
      }
      boundsPoints.push(...corridorPoints);
    }

    const needColor = theme.palette.primary.main;
    const needContrast = theme.palette.primary.contrastText;
    const offerColor = theme.palette.info.main;
    const offerContrast = theme.palette.info.contrastText;
    const paperColor = theme.palette.background.paper;

    for (const item of plottedItems) {
      const start: [number, number] = [item.startLatitude!, item.startLongitude!];
      const dest: [number, number] = [item.destinationLatitude!, item.destinationLongitude!];
      const waypoints = getValidWaypoints(item);
      const routePath: Array<[number, number]> = [
        start,
        ...waypoints.map((w): [number, number] => [w.latitude, w.longitude]),
        dest,
      ];
      const isSelected = item.id === selectedAdIdRef.current;
      const isHovered = !isSelected && item.id === hoveredAdIdRef.current;
      const color = item.isTransportNeed ? needColor : offerColor;
      const contrastText = item.isTransportNeed ? needContrast : offerContrast;
      const routeBounds = L.latLngBounds(routePath);
      if (item.id) {
        adBoundsRef.current.set(item.id, routeBounds);
      }

      if (canRenderVectors) {
        const metrics = estimateRouteMetrics(start[0], start[1], dest[0], dest[1], waypoints);
        const routeSummaryText = formatRouteSummary(metrics, t);

        const buildPopupContent = (): HTMLElement => {
          const root = document.createElement("div");
          root.style.minWidth = "175px";

          const titleEl = document.createElement("div");
          titleEl.style.fontWeight = "700";
          titleEl.style.marginBottom = "4px";
          titleEl.textContent = `${item.startLocationCity ?? ""} → ${item.destinationLocationCity ?? ""}`;
          root.appendChild(titleEl);

          const routeEl = document.createElement("div");
          routeEl.style.fontSize = "12px";
          routeEl.style.opacity = "0.85";
          routeEl.style.marginBottom = "2px";
          routeEl.textContent = routeSummaryText;
          root.appendChild(routeEl);

          const timeEl = document.createElement("div");
          timeEl.style.fontSize = "12px";
          timeEl.style.marginBottom = "2px";
          timeEl.textContent = ToTextHelper.dateToText(item.startAt, lang);
          root.appendChild(timeEl);

          const displayPrice =
            !item.isTransportNeed && typeof item.segmentPrice === "number"
              ? item.segmentPrice
              : (item.price ?? 0);
          const priceEl = document.createElement("div");
          priceEl.style.fontWeight = "600";
          priceEl.style.marginBottom = "6px";
          priceEl.textContent = `${displayPrice} €`;
          root.appendChild(priceEl);

          if (onOpenRef.current) {
            const btn = document.createElement("button");
            btn.type = "button";
            btn.textContent = t("common.view");
            btn.style.cursor = "pointer";
            btn.style.padding = "4px 10px";
            btn.style.borderRadius = "6px";
            btn.style.border = "none";
            btn.style.background = color;
            btn.style.color = contrastText;
            btn.style.fontWeight = "600";
            btn.addEventListener("click", () => onOpenRef.current?.(item));
            root.appendChild(btn);
          }

          return root;
        };

        const handleMapLayerClick = () => {
          if (!item.id) return;
          mapClickIdRef.current = item.id;
          onSelectRef.current(item.id);
        };

        const line = L.polyline(routePath, {
          color,
          weight: isSelected ? 6 : isHovered ? 5 : 3,
          opacity: isSelected ? 1 : isHovered ? 0.9 : 0.6,
          dashArray: isSelected || isHovered ? undefined : "6 4",
        }).addTo(group);

        line.on("click", handleMapLayerClick);
        line.bindPopup(buildPopupContent);

        const startMarker = L.circleMarker(start, {
          radius: isSelected ? 10 : isHovered ? 9 : 7,
          color,
          fillColor: color,
          fillOpacity: 0.92,
          weight: 2,
        }).addTo(group);
        startMarker.on("click", handleMapLayerClick);
        startMarker.bindPopup(buildPopupContent);

        const destMarker = L.circleMarker(dest, {
          radius: isSelected ? 9 : isHovered ? 8 : 6,
          color,
          fillColor: paperColor,
          fillOpacity: 1,
          weight: 3,
        }).addTo(group);
        destMarker.on("click", handleMapLayerClick);
        destMarker.bindPopup(buildPopupContent);

        if (isSelected || isHovered) {
          line.bringToFront();
          startMarker.bringToFront();
          destMarker.bringToFront();
        }

        if (item.id) {
          adLayersRef.current.set(item.id, { line, startMarker, destMarker });
        }
      }

      boundsPoints.push(...routePath);
    }

    if (boundsPoints.length > 0) {
      const bounds = L.latLngBounds(boundsPoints);
      lastBoundsRef.current = bounds;
      fitMapToBounds(map, bounds, { padding: [36, 36], maxZoom: 12, animate: false });
    } else {
      lastBoundsRef.current = null;
      map.setView(ESTONIA_CENTER, DEFAULT_ZOOM, { animate: false });
    }
  }, [
    corridor,
    lang,
    plottedItems,
    t,
    theme.palette.background.paper,
    theme.palette.info.contrastText,
    theme.palette.info.main,
    theme.palette.primary.contrastText,
    theme.palette.primary.main,
    theme.palette.warning.main,
  ]);

  // Update selection & hover styling in place without clearing layers or closing popups
  useEffect(() => {
    for (const [id, layers] of adLayersRef.current.entries()) {
      const isSelected = id === selectedAdId;
      const isHovered = !isSelected && id === hoveredAdId;
      layers.line.setStyle({
        weight: isSelected ? 6 : isHovered ? 5 : 3,
        opacity: isSelected ? 1 : isHovered ? 0.9 : 0.6,
        dashArray: isSelected || isHovered ? undefined : "6 4",
      });
      layers.startMarker.setRadius(isSelected ? 10 : isHovered ? 9 : 7);
      layers.destMarker.setRadius(isSelected ? 9 : isHovered ? 8 : 6);
      if (isSelected || isHovered) {
        layers.line.bringToFront();
        layers.startMarker.bringToFront();
        layers.destMarker.bringToFront();
      }
    }
  }, [hoveredAdId, selectedAdId]);

  // Pan/center map to the selected ride route when selected from a listing card
  useEffect(() => {
    const focusChanged = focusTick !== lastFocusTickRef.current;
    lastFocusTickRef.current = focusTick;

    const map = mapRef.current;
    if (!visible || !map || !selectedAdId) return;

    if (!focusChanged && mapClickIdRef.current === selectedAdId) {
      mapClickIdRef.current = null;
      return;
    }
    mapClickIdRef.current = null;

    const routeBounds = adBoundsRef.current.get(selectedAdId);
    if (routeBounds) {
      fitMapToBounds(map, routeBounds, { padding: [52, 52], maxZoom: 11, animate: true });
    }
  }, [focusTick, selectedAdId, visible]);

  const handleFitAllRoutes = useCallback(() => {
    const map = mapRef.current;
    if (!map || !lastBoundsRef.current) return;
    fitMapToBounds(map, lastBoundsRef.current, { padding: [36, 36], maxZoom: 12, animate: true });
  }, []);

  const isHighlightedSelected = Boolean(highlightedItem?.id && highlightedItem.id === selectedAdId);
  const canFitAll = isHighlightedSelected && (plottedItems.length > 1 || corridor !== null);

  return (
    <Paper
      variant="outlined"
      sx={{
        position: "relative",
        overflow: "hidden",
        borderRadius: 3,
        height: { xs: 420, md: "calc(100vh - 150px)" },
        minHeight: 380,
        ...getMapThemeSx(isDark),
      }}
    >
      <Box
        ref={containerRef}
        role="region"
        aria-label={t("ads.map.ariaLabel")}
        sx={{ width: "100%", height: "100%" }}
      />

      {highlightedItem && highlightedSummary ? (
        <Box
          sx={{
            position: "absolute",
            bottom: 24,
            left: 12,
            right: { xs: 12, sm: "auto" },
            maxWidth: { sm: 380 },
            zIndex: 500,
            pointerEvents: "none",
          }}
        >
          <Paper
            elevation={3}
            sx={{
              px: 1.75,
              py: 1.25,
              borderRadius: 2,
              bgcolor: "background.paper",
              border: 1,
              borderColor: highlightedItem.isTransportNeed ? "primary.main" : "info.main",
              pointerEvents: "auto",
            }}
          >
            <Stack spacing={0.75}>
              <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={1}>
                <Typography variant="subtitle2" fontWeight={700} noWrap>
                  {highlightedItem.startLocationCity ?? ""} →{" "}
                  {highlightedItem.destinationLocationCity ?? ""}
                </Typography>
                <Typography
                  variant="subtitle2"
                  fontWeight={700}
                  color={highlightedItem.isTransportNeed ? "primary.main" : "info.main"}
                  sx={{ flexShrink: 0 }}
                >
                  {!highlightedItem.isTransportNeed &&
                  typeof highlightedItem.segmentPrice === "number"
                    ? highlightedItem.segmentPrice
                    : (highlightedItem.price ?? 0)}{" "}
                  €
                </Typography>
              </Stack>

              <Stack direction="row" spacing={0.75} alignItems="center">
                <RouteRoundedIcon
                  fontSize="small"
                  color={highlightedItem.isTransportNeed ? "primary" : "info"}
                />
                <Typography variant="caption" color="text.secondary">
                  {highlightedSummary}
                </Typography>
              </Stack>

              {isHighlightedSelected && (onOpenAd || canFitAll) ? (
                <Stack direction="row" spacing={1} alignItems="center">
                  {onOpenAd ? (
                    <Button
                      size="small"
                      variant="contained"
                      color={highlightedItem.isTransportNeed ? "primary" : "info"}
                      onClick={() => onOpenAd(highlightedItem)}
                    >
                      {t("common.view")}
                    </Button>
                  ) : null}
                  {canFitAll ? (
                    <Button size="small" variant="text" onClick={handleFitAllRoutes}>
                      {t("ads.map.fitAllRoutes")}
                    </Button>
                  ) : null}
                </Stack>
              ) : null}
            </Stack>
          </Paper>
        </Box>
      ) : null}

      {plottedItems.length === 0 && !corridor ? (
        <Box
          sx={{
            position: "absolute",
            bottom: 12,
            left: 12,
            right: 12,
            zIndex: 500,
            pointerEvents: "none",
            display: "flex",
            justifyContent: "center",
          }}
        >
          <Paper
            elevation={2}
            sx={{
              px: 2,
              py: 1,
              borderRadius: 2,
              bgcolor: "background.paper",
              opacity: 0.94,
            }}
          >
            <Typography variant="caption" color="text.secondary">
              {t("ads.map.noCoordinatesHint")}
            </Typography>
          </Paper>
        </Box>
      ) : null}
    </Paper>
  );
};

export default RideMapView;
