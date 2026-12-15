import NearMeRoundedIcon from "@mui/icons-material/NearMeRounded";
import { Box, Chip, Paper, Stack, Typography } from "@mui/material";
import { useTheme } from "@mui/material/styles";
import L from "leaflet";
import "leaflet/dist/leaflet.css";
import { useEffect, useMemo, useRef } from "react";
import { useTranslation } from "react-i18next";
import type { LiveLocationModel } from "../../api/types";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import {
  canRenderLeafletVectors,
  createBaseLeafletMap,
  fitMapToBounds,
  getMapThemeSx,
} from "./leafletHelpers";

export interface LiveMapEndpoint {
  city?: string | null;
  latitude?: number | null;
  longitude?: number | null;
}

export interface LiveDriverMapProps {
  liveLocation: LiveLocationModel;
  driverLabel?: string | null;
  pickupPoint?: LiveMapEndpoint | null;
  dropoffPoint?: LiveMapEndpoint | null;
  compact?: boolean;
}

function isValidLatLng(lat?: number | null, lng?: number | null): boolean {
  return (
    typeof lat === "number" &&
    typeof lng === "number" &&
    Number.isFinite(lat) &&
    Number.isFinite(lng) &&
    lat >= -90 &&
    lat <= 90 &&
    lng >= -180 &&
    lng <= 180
  );
}

const LiveDriverMap = ({
  liveLocation,
  driverLabel,
  pickupPoint,
  dropoffPoint,
  compact = false,
}: LiveDriverMapProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const theme = useTheme();
  const isDark = theme.palette.mode === "dark";

  const containerRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<L.Map | null>(null);
  const layerGroupRef = useRef<L.LayerGroup | null>(null);
  const boundsRef = useRef<L.LatLngBounds | null>(null);

  const hasValidDriverCoords = isValidLatLng(liveLocation.latitude, liveLocation.longitude);

  const driverMarkerLabel = useMemo(() => {
    const trimmed = driverLabel?.trim();
    return trimmed
      ? t("matching.liveLocation.driverMarkerLabel", { name: trimmed })
      : t("matching.liveLocation.driverMarkerDefault");
  }, [driverLabel, t]);

  useEffect(() => {
    if (!hasValidDriverCoords) return;
    const container = containerRef.current;
    if (!container || mapRef.current) return;

    const { map, layerGroup } = createBaseLeafletMap(container);
    mapRef.current = map;
    layerGroupRef.current = layerGroup;

    let observer: ResizeObserver | null = null;
    if (typeof ResizeObserver !== "undefined") {
      observer = new ResizeObserver(() => {
        map.invalidateSize({ animate: false });
        if (boundsRef.current) {
          fitMapToBounds(map, boundsRef.current, {
            padding: [32, 32],
            maxZoom: 14,
            animate: false,
          });
        }
      });
      observer.observe(container);
    }

    return () => {
      observer?.disconnect();
      map.stop();
      map.remove();
      mapRef.current = null;
      layerGroupRef.current = null;
      boundsRef.current = null;
    };
  }, [hasValidDriverCoords]);

  useEffect(() => {
    if (!hasValidDriverCoords) return;
    const map = mapRef.current;
    const group = layerGroupRef.current;
    if (!map || !group) return;

    group.clearLayers();

    const driverLatLng: [number, number] = [liveLocation.latitude, liveLocation.longitude];
    const boundsPoints: Array<[number, number]> = [driverLatLng];

    if (
      canRenderLeafletVectors() &&
      pickupPoint &&
      isValidLatLng(pickupPoint.latitude, pickupPoint.longitude)
    ) {
      const pickupCoords: [number, number] = [pickupPoint.latitude!, pickupPoint.longitude!];
      boundsPoints.push(pickupCoords);
      const marker = L.circleMarker(pickupCoords, {
        radius: 6,
        color: theme.palette.success.main,
        fillColor: theme.palette.background.paper,
        fillOpacity: 1,
        weight: 2.5,
      }).addTo(group);
      if (pickupPoint.city?.trim()) {
        marker.bindTooltip(
          t("matching.liveLocation.pickupMarkerLabel", { city: pickupPoint.city.trim() })
        );
      }
    }

    if (
      canRenderLeafletVectors() &&
      dropoffPoint &&
      isValidLatLng(dropoffPoint.latitude, dropoffPoint.longitude)
    ) {
      const dropoffCoords: [number, number] = [dropoffPoint.latitude!, dropoffPoint.longitude!];
      boundsPoints.push(dropoffCoords);
      const marker = L.circleMarker(dropoffCoords, {
        radius: 6,
        color: theme.palette.primary.main,
        fillColor: theme.palette.background.paper,
        fillOpacity: 1,
        weight: 2.5,
      }).addTo(group);
      if (dropoffPoint.city?.trim()) {
        marker.bindTooltip(
          t("matching.liveLocation.dropoffMarkerLabel", { city: dropoffPoint.city.trim() })
        );
      }
    }

    const heading =
      typeof liveLocation.heading === "number" && Number.isFinite(liveLocation.heading)
        ? liveLocation.heading
        : null;
    const rotationStyle = heading !== null ? `transform: rotate(${heading}deg);` : "";
    const driverIcon = L.divIcon({
      className: "rideshare-live-driver-icon",
      html: `<span class="rideshare-live-driver-pin" style="${rotationStyle}"><span class="rideshare-live-driver-dot"></span></span>`,
      iconSize: [28, 28],
      iconAnchor: [14, 14],
    });

    const driverMarker = L.marker(driverLatLng, {
      icon: driverIcon,
      title: driverMarkerLabel,
      alt: driverMarkerLabel,
    }).addTo(group);
    driverMarker.bindTooltip(driverMarkerLabel);

    const bounds = L.latLngBounds(boundsPoints);
    boundsRef.current = bounds;
    fitMapToBounds(map, bounds, { padding: [32, 32], maxZoom: 14, animate: false });
  }, [
    driverMarkerLabel,
    dropoffPoint,
    hasValidDriverCoords,
    liveLocation.heading,
    liveLocation.latitude,
    liveLocation.longitude,
    pickupPoint,
    t,
    theme.palette.background.paper,
    theme.palette.primary.main,
    theme.palette.success.main,
  ]);

  if (!hasValidDriverCoords) {
    return null;
  }

  return (
    <Paper
      variant="outlined"
      data-testid="live-driver-map"
      sx={{ borderRadius: 2, overflow: "hidden" }}
    >
      <Stack
        direction={{ xs: "column", sm: "row" }}
        alignItems={{ xs: "flex-start", sm: "center" }}
        justifyContent="space-between"
        spacing={1}
        sx={{ px: 1.5, py: 1, bgcolor: "background.default" }}
      >
        <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
          <Chip
            size="small"
            color="info"
            icon={<NearMeRoundedIcon fontSize="small" />}
            label={t("matching.liveLocation.driverLiveTitle")}
          />
          <Typography variant="caption" color="text.secondary">
            {driverMarkerLabel}
          </Typography>
        </Stack>
        <Typography variant="caption" color="text.secondary">
          {t("matching.liveLocation.updatedAt", {
            time: ToTextHelper.dateToText(liveLocation.updatedAtUtc, lang),
          })}
        </Typography>
      </Stack>

      <Box
        sx={{
          borderTop: 1,
          borderColor: "divider",
          ...getMapThemeSx(isDark),
          "& .rideshare-live-driver-icon": {
            background: "transparent",
            border: "none",
          },
          "& .rideshare-live-driver-pin": {
            display: "flex",
            alignItems: "center",
            justifyContent: "center",
            width: 28,
            height: 28,
            borderRadius: "50%",
            bgcolor: "info.main",
            border: 3,
            borderColor: "background.paper",
            boxShadow: 3,
          },
          "& .rideshare-live-driver-dot": {
            width: 8,
            height: 8,
            borderRadius: "50%",
            bgcolor: "info.contrastText",
          },
        }}
      >
        <Box
          ref={containerRef}
          role="region"
          aria-label={t("matching.liveLocation.mapAriaLabel")}
          sx={{
            width: "100%",
            height: compact ? { xs: 180, sm: 200 } : { xs: 220, sm: 260 },
          }}
        />
      </Box>
    </Paper>
  );
};

export default LiveDriverMap;
