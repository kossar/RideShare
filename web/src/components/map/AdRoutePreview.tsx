import ExpandLessRoundedIcon from "@mui/icons-material/ExpandLessRounded";
import ExpandMoreRoundedIcon from "@mui/icons-material/ExpandMoreRounded";
import RouteRoundedIcon from "@mui/icons-material/RouteRounded";
import { Box, Button, Chip, Collapse, Paper, Stack, Typography } from "@mui/material";
import { useTheme } from "@mui/material/styles";
import L from "leaflet";
import "leaflet/dist/leaflet.css";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import type { CreateUpdateLocationModel, StopLocationModel } from "../../api/types";
import {
  estimateRouteMetrics,
  formatRouteSummary,
  hasValidRouteCoordinates,
} from "../../helpers/routeMetrics";
import {
  canRenderLeafletVectors,
  createBaseLeafletMap,
  fitMapToBounds,
  getMapThemeSx,
} from "./leafletHelpers";

export interface AdRoutePreviewProps {
  startLocation: CreateUpdateLocationModel;
  destinationLocation: CreateUpdateLocationModel;
  stopLocations?: StopLocationModel[] | null;
  isNeed: boolean;
}

const AdRoutePreview = ({
  startLocation,
  destinationLocation,
  stopLocations,
  isNeed,
}: AdRoutePreviewProps) => {
  const { t } = useTranslation();
  const theme = useTheme();
  const isDark = theme.palette.mode === "dark";
  const [expanded, setExpanded] = useState(true);

  const containerRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<L.Map | null>(null);
  const layerGroupRef = useRef<L.LayerGroup | null>(null);
  const boundsRef = useRef<L.LatLngBounds | null>(null);

  const coordsValid = hasValidRouteCoordinates(
    startLocation.latitude,
    startLocation.longitude,
    destinationLocation.latitude,
    destinationLocation.longitude
  );

  const validStops = useMemo(
    () =>
      [...(stopLocations ?? [])]
        .sort((a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0))
        .filter(
          (s): s is StopLocationModel & { latitude: number; longitude: number } =>
            typeof s.latitude === "number" &&
            typeof s.longitude === "number" &&
            Number.isFinite(s.latitude) &&
            Number.isFinite(s.longitude)
        ),
    [stopLocations]
  );

  const metrics = useMemo(() => {
    if (!coordsValid) return null;
    return estimateRouteMetrics(
      startLocation.latitude!,
      startLocation.longitude!,
      destinationLocation.latitude!,
      destinationLocation.longitude!,
      validStops
    );
  }, [
    coordsValid,
    destinationLocation.latitude,
    destinationLocation.longitude,
    startLocation.latitude,
    startLocation.longitude,
    validStops,
  ]);

  useEffect(() => {
    if (!coordsValid) return;
    const container = containerRef.current;
    if (!container || mapRef.current) return;

    const { map, layerGroup } = createBaseLeafletMap(container);
    mapRef.current = map;
    layerGroupRef.current = layerGroup;

    return () => {
      map.stop();
      map.remove();
      mapRef.current = null;
      layerGroupRef.current = null;
      boundsRef.current = null;
    };
  }, [coordsValid]);

  useEffect(() => {
    if (!coordsValid) return;
    const map = mapRef.current;
    const group = layerGroupRef.current;
    if (!map || !group) return;

    group.clearLayers();
    const start: [number, number] = [startLocation.latitude!, startLocation.longitude!];
    const dest: [number, number] = [destinationLocation.latitude!, destinationLocation.longitude!];
    const stopCoords: Array<[number, number]> = validStops.map((s) => [s.latitude, s.longitude]);
    const routePath: Array<[number, number]> = [start, ...stopCoords, dest];
    const color = isNeed ? theme.palette.primary.main : theme.palette.info.main;
    const paperColor = theme.palette.background.paper;

    if (canRenderLeafletVectors()) {
      L.polyline(routePath, {
        color,
        weight: 4,
        opacity: 0.9,
      }).addTo(group);

      const startMarker = L.circleMarker(start, {
        radius: 8,
        color,
        fillColor: color,
        fillOpacity: 0.95,
        weight: 2,
      }).addTo(group);
      if (startLocation.city) {
        startMarker.bindTooltip(startLocation.city);
      }

      for (const stop of validStops) {
        const stopMarker = L.circleMarker([stop.latitude, stop.longitude], {
          radius: 5,
          color,
          fillColor: paperColor,
          fillOpacity: 1,
          weight: 2,
        }).addTo(group);
        if (stop.city) {
          stopMarker.bindTooltip(stop.city);
        }
      }

      const destMarker = L.circleMarker(dest, {
        radius: 7,
        color,
        fillColor: paperColor,
        fillOpacity: 1,
        weight: 3,
      }).addTo(group);
      if (destinationLocation.city) {
        destMarker.bindTooltip(destinationLocation.city);
      }
    }

    const bounds = L.latLngBounds(routePath);
    boundsRef.current = bounds;
    fitMapToBounds(map, bounds, { padding: [32, 32], maxZoom: 12, animate: false });
  }, [
    coordsValid,
    destinationLocation.city,
    destinationLocation.latitude,
    destinationLocation.longitude,
    isNeed,
    startLocation.city,
    startLocation.latitude,
    startLocation.longitude,
    theme.palette.background.paper,
    theme.palette.info.main,
    theme.palette.primary.main,
    validStops,
  ]);

  const handleMapEntered = useCallback(() => {
    const map = mapRef.current;
    if (!map) return;
    map.invalidateSize({ animate: false });
    if (boundsRef.current) {
      fitMapToBounds(map, boundsRef.current, { padding: [32, 32], maxZoom: 12, animate: false });
    }
  }, []);

  if (!coordsValid || !metrics) {
    return null;
  }

  const summary = formatRouteSummary(metrics, t);

  return (
    <Paper variant="outlined" sx={{ borderRadius: 2, overflow: "hidden" }}>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        alignItems={{ xs: "flex-start", sm: "center" }}
        justifyContent="space-between"
        spacing={1}
        sx={{ px: 2, py: 1.25, bgcolor: "background.default" }}
      >
        <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
          <RouteRoundedIcon fontSize="small" color={isNeed ? "primary" : "info"} />
          <Typography variant="subtitle2">{t("ads.map.routePreviewTitle")}</Typography>
          <Chip
            size="small"
            variant="outlined"
            color={isNeed ? "primary" : "info"}
            label={summary}
            title={t("ads.map.estimateDisclaimer")}
          />
        </Stack>

        <Button
          size="small"
          variant="text"
          onClick={() => setExpanded((prev) => !prev)}
          aria-expanded={expanded}
          aria-controls="ad-route-preview-map"
          endIcon={expanded ? <ExpandLessRoundedIcon /> : <ExpandMoreRoundedIcon />}
        >
          {expanded ? t("ads.map.hideMap") : t("ads.map.showMap")}
        </Button>
      </Stack>

      <Collapse in={expanded} onEntered={handleMapEntered}>
        <Box
          id="ad-route-preview-map"
          sx={{
            borderTop: 1,
            borderColor: "divider",
            ...getMapThemeSx(isDark),
          }}
        >
          <Box
            ref={containerRef}
            role="region"
            aria-label={t("ads.map.routePreviewAriaLabel")}
            sx={{ width: "100%", height: { xs: 200, sm: 240 } }}
          />
        </Box>
      </Collapse>
    </Paper>
  );
};

export default AdRoutePreview;
