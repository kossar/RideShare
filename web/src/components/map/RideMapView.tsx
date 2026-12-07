import { Box, Paper, Typography } from "@mui/material";
import { useTheme } from "@mui/material/styles";
import L from "leaflet";
import "leaflet/dist/leaflet.css";
import { useEffect, useMemo, useRef } from "react";
import { useTranslation } from "react-i18next";
import type { TransportAdListModel } from "../../api/types";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";

export interface CorridorLine {
  originLat: number;
  originLng: number;
  destLat: number;
  destLng: number;
}

export interface RideMapViewProps {
  items: TransportAdListModel[];
  selectedAdId: string | null;
  onSelectAd: (id: string) => void;
  onOpenAd?: (item: TransportAdListModel) => void;
  isAuthenticated?: boolean;
  corridor?: CorridorLine | null;
  visible?: boolean;
}

interface AdLayerRefs {
  line: L.Polyline;
  startMarker: L.CircleMarker;
  destMarker: L.CircleMarker;
}

const ESTONIA_CENTER: [number, number] = [58.65, 25.0];
const DEFAULT_ZOOM = 7;

const RideMapView = ({
  items,
  selectedAdId,
  onSelectAd,
  onOpenAd,
  isAuthenticated = false,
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
  const lastBoundsRef = useRef<L.LatLngBounds | null>(null);

  const onSelectRef = useRef(onSelectAd);
  onSelectRef.current = onSelectAd;
  const onOpenRef = useRef(onOpenAd);
  onOpenRef.current = onOpenAd;
  const selectedAdIdRef = useRef(selectedAdId);
  selectedAdIdRef.current = selectedAdId;

  const plottedItems = useMemo(
    () =>
      items.filter(
        (item) =>
          typeof item.startLatitude === "number" &&
          typeof item.startLongitude === "number" &&
          typeof item.destinationLatitude === "number" &&
          typeof item.destinationLongitude === "number"
      ),
    [items]
  );

  // Initialize Leaflet map once
  useEffect(() => {
    const container = containerRef.current;
    if (!container || mapRef.current) return;

    const map = L.map(container, {
      center: ESTONIA_CENTER,
      zoom: DEFAULT_ZOOM,
      scrollWheelZoom: true,
    });

    L.tileLayer("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", {
      attribution: "&copy; OpenStreetMap contributors",
      maxZoom: 18,
    }).addTo(map);

    const group = L.layerGroup().addTo(map);
    const adLayers = adLayersRef.current;
    mapRef.current = map;
    layerGroupRef.current = group;

    return () => {
      map.stop();
      map.remove();
      mapRef.current = null;
      layerGroupRef.current = null;
      adLayers.clear();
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
      if (lastBoundsRef.current) {
        map.fitBounds(lastBoundsRef.current, { padding: [36, 36], maxZoom: 12, animate: false });
      }
    });
    return () => window.cancelAnimationFrame(rafId);
  }, [visible]);

  // Render ride routes, markers, popups, and optional searched corridor
  // (decoupled from selectedAdId so clicking a marker keeps its popup open & preserves zoom/pan)
  useEffect(() => {
    const map = mapRef.current;
    const group = layerGroupRef.current;
    if (!map || !group) return;

    group.clearLayers();
    adLayersRef.current.clear();
    const boundsPoints: L.LatLngExpression[] = [];
    const canRenderVectors =
      typeof document !== "undefined" &&
      typeof document.createElementNS === "function" &&
      typeof (document.createElementNS("http://www.w3.org/2000/svg", "svg") as SVGSVGElement)
        .createSVGRect === "function";

    if (corridor) {
      const corridorPoints: [number, number][] = [
        [corridor.originLat, corridor.originLng],
        [corridor.destLat, corridor.destLng],
      ];
      if (canRenderVectors) {
        L.polyline(corridorPoints, {
          color: theme.palette.warning.main,
          weight: 4,
          dashArray: "8 8",
          opacity: 0.85,
        }).addTo(group);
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
      const isSelected = item.id === selectedAdIdRef.current;
      const color = item.isTransportNeed ? needColor : offerColor;
      const contrastText = item.isTransportNeed ? needContrast : offerContrast;

      if (canRenderVectors) {
        const buildPopupContent = (): HTMLElement => {
          const root = document.createElement("div");
          root.style.minWidth = "160px";

          const titleEl = document.createElement("div");
          titleEl.style.fontWeight = "700";
          titleEl.style.marginBottom = "4px";
          titleEl.textContent = `${item.startLocationCity ?? ""} → ${item.destinationLocationCity ?? ""}`;
          root.appendChild(titleEl);

          const timeEl = document.createElement("div");
          timeEl.style.fontSize = "12px";
          timeEl.style.marginBottom = "2px";
          timeEl.textContent = ToTextHelper.dateToText(item.startAt, lang);
          root.appendChild(timeEl);

          const priceEl = document.createElement("div");
          priceEl.style.fontWeight = "600";
          priceEl.style.marginBottom = "6px";
          priceEl.textContent = `${item.price ?? 0} €`;
          root.appendChild(priceEl);

          if (isAuthenticated && onOpenRef.current) {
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

        const line = L.polyline([start, dest], {
          color,
          weight: isSelected ? 5 : 3,
          opacity: isSelected ? 1 : 0.65,
        }).addTo(group);

        line.on("click", () => item.id && onSelectRef.current(item.id));
        line.bindPopup(buildPopupContent);

        const startMarker = L.circleMarker(start, {
          radius: isSelected ? 9 : 7,
          color,
          fillColor: color,
          fillOpacity: 0.9,
          weight: 2,
        }).addTo(group);
        startMarker.on("click", () => item.id && onSelectRef.current(item.id));
        startMarker.bindPopup(buildPopupContent);

        const destMarker = L.circleMarker(dest, {
          radius: isSelected ? 8 : 6,
          color,
          fillColor: paperColor,
          fillOpacity: 1,
          weight: 3,
        }).addTo(group);
        destMarker.on("click", () => item.id && onSelectRef.current(item.id));
        destMarker.bindPopup(buildPopupContent);

        if (item.id) {
          adLayersRef.current.set(item.id, { line, startMarker, destMarker });
        }
      }

      boundsPoints.push(start, dest);
    }

    if (boundsPoints.length > 0) {
      const bounds = L.latLngBounds(boundsPoints);
      lastBoundsRef.current = bounds;
      map.fitBounds(bounds, { padding: [36, 36], maxZoom: 12, animate: false });
    } else {
      lastBoundsRef.current = null;
      map.setView(ESTONIA_CENTER, DEFAULT_ZOOM, { animate: false });
    }
  }, [
    corridor,
    isAuthenticated,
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

  // Update selection styling in place without clearing layers or closing popups
  useEffect(() => {
    for (const [id, layers] of adLayersRef.current.entries()) {
      const isSelected = id === selectedAdId;
      layers.line.setStyle({
        weight: isSelected ? 5 : 3,
        opacity: isSelected ? 1 : 0.65,
      });
      layers.startMarker.setRadius(isSelected ? 9 : 7);
      layers.destMarker.setRadius(isSelected ? 8 : 6);
    }
  }, [selectedAdId]);

  return (
    <Paper
      variant="outlined"
      sx={{
        position: "relative",
        overflow: "hidden",
        borderRadius: 3,
        height: { xs: 420, md: "calc(100vh - 150px)" },
        minHeight: 380,
        "& .leaflet-tile-pane": isDark
          ? {
              filter: "invert(1) hue-rotate(180deg) brightness(0.92) contrast(0.92)",
            }
          : undefined,
        "& .leaflet-popup-content-wrapper": {
          bgcolor: "background.paper",
          color: "text.primary",
          border: 1,
          borderColor: "divider",
          borderRadius: 2,
        },
        "& .leaflet-popup-tip": {
          bgcolor: "background.paper",
        },
        "& .leaflet-popup-close-button": {
          color: "text.secondary",
        },
      }}
    >
      <Box
        ref={containerRef}
        role="region"
        aria-label={t("ads.map.ariaLabel")}
        sx={{ width: "100%", height: "100%" }}
      />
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
