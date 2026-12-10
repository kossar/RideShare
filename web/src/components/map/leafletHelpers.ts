import type { SystemStyleObject } from "@mui/system";
import type { Theme } from "@mui/material/styles";
import L from "leaflet";

export const ESTONIA_CENTER: [number, number] = [58.65, 25.0];
export const DEFAULT_ZOOM = 7;

export function canRenderLeafletVectors(): boolean {
  return (
    typeof document !== "undefined" &&
    typeof document.createElementNS === "function" &&
    typeof (document.createElementNS("http://www.w3.org/2000/svg", "svg") as SVGSVGElement)
      .createSVGRect === "function"
  );
}

export function createBaseLeafletMap(container: HTMLElement): {
  map: L.Map;
  layerGroup: L.LayerGroup;
} {
  const map = L.map(container, {
    center: ESTONIA_CENTER,
    zoom: DEFAULT_ZOOM,
    scrollWheelZoom: true,
  });

  L.tileLayer("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", {
    attribution: "&copy; OpenStreetMap contributors",
    maxZoom: 18,
  }).addTo(map);

  const layerGroup = L.layerGroup().addTo(map);
  return { map, layerGroup };
}

export function fitMapToBounds(
  map: L.Map,
  bounds: L.LatLngBounds,
  options?: {
    padding?: [number, number];
    maxZoom?: number;
    animate?: boolean;
  }
): void {
  if (!bounds.isValid()) return;
  const size = map.getSize();
  const canAnimate = Boolean(options?.animate && size.x > 0 && size.y > 0);
  const ne = bounds.getNorthEast();
  const sw = bounds.getSouthWest();
  if (Math.abs(ne.lat - sw.lat) < 0.0005 && Math.abs(ne.lng - sw.lng) < 0.0005) {
    map.setView(bounds.getCenter(), options?.maxZoom ?? 12, { animate: canAnimate });
    return;
  }
  map.fitBounds(bounds, {
    padding: options?.padding ?? [36, 36],
    maxZoom: options?.maxZoom ?? 12,
    animate: canAnimate,
  });
}

export function getMapThemeSx(isDark: boolean): SystemStyleObject<Theme> {
  return {
    ...(isDark
      ? {
          "& .leaflet-tile-pane": {
            filter: "invert(1) hue-rotate(180deg) brightness(0.92) contrast(0.92)",
          },
        }
      : {}),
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
  };
}
