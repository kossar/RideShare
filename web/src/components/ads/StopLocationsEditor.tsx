import AddOutlinedIcon from "@mui/icons-material/AddOutlined";
import ArrowDownwardOutlinedIcon from "@mui/icons-material/ArrowDownwardOutlined";
import ArrowUpwardOutlinedIcon from "@mui/icons-material/ArrowUpwardOutlined";
import DeleteOutlineIcon from "@mui/icons-material/DeleteOutline";
import LocationOnRoundedIcon from "@mui/icons-material/LocationOnRounded";
import LockOutlinedIcon from "@mui/icons-material/LockOutlined";
import {
  Box,
  Button,
  Chip,
  FormHelperText,
  Grid,
  IconButton,
  Paper,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import type { GeocodeSuggestionModel } from "../../api/types";
import { canSwapAdjacentStops } from "../../helpers/multiStopHelpers";
import type { StopLocationDraft } from "../../types/adWizardTypes";
import LocationAutocomplete from "../LocationAutocomplete";

export const MAX_STOP_LOCATIONS = 10;

let nextStopRowKeySeq = 0;

function createStopRowKey(): string {
  nextStopRowKeySeq += 1;
  return `stop-row-${nextStopRowKeySeq}`;
}

function alignStopRowKeys(prev: string[], stops: StopLocationDraft[]): string[] {
  if (prev.length === stops.length) {
    return prev;
  }
  if (stops.length < prev.length) {
    return prev.slice(0, stops.length);
  }
  return [...prev, ...stops.slice(prev.length).map((stop) => stop.id ?? createStopRowKey())];
}

export interface StopRowError {
  cityError?: string;
  offsetError?: string;
  priceError?: string;
}

export interface StopLocationsEditorProps {
  stops: StopLocationDraft[];
  onChange: (stops: StopLocationDraft[]) => void;
  errors?: StopRowError[];
  maxStops?: number;
  bookedStopIds?: ReadonlyArray<string> | null;
  listError?: string;
}

const StopLocationsEditor = ({
  stops,
  onChange,
  errors,
  maxStops = MAX_STOP_LOCATIONS,
  bookedStopIds,
  listError,
}: StopLocationsEditorProps) => {
  const { t } = useTranslation();
  const bookedStopIdSet = useMemo(
    () => new Set((bookedStopIds ?? []).filter((id): id is string => Boolean(id))),
    [bookedStopIds]
  );
  const [rowKeys, setRowKeys] = useState<string[]>(() =>
    stops.map((stop) => stop.id ?? createStopRowKey())
  );

  useEffect(() => {
    setRowKeys((prev) => alignStopRowKeys(prev, stops));
  }, [stops]);

  const handleAddStop = () => {
    if (stops.length >= maxStops) return;
    setRowKeys((prev) => [...alignStopRowKeys(prev, stops), createStopRowKey()]);
    onChange([
      ...stops,
      {
        city: "",
        address: "",
        latitude: null,
        longitude: null,
        estimatedOffsetMinutes: null,
        priceFromStart: null,
      },
    ]);
  };

  const handleUpdateStop = (index: number, patch: Partial<StopLocationDraft>) => {
    const next = stops.map((s, i) => (i === index ? { ...s, ...patch } : s));
    onChange(next);
  };

  const handleRemoveStop = (index: number) => {
    const target = stops[index];
    if (target?.id && bookedStopIdSet.has(target.id)) return;
    setRowKeys((prev) => alignStopRowKeys(prev, stops).filter((_, i) => i !== index));
    onChange(stops.filter((_, i) => i !== index));
  };

  const handleMoveStop = (index: number, direction: -1 | 1) => {
    if (!canSwapAdjacentStops(stops, index, direction, bookedStopIdSet)) return;
    const targetIndex = index + direction;
    setRowKeys((prev) => {
      const nextKeys = [...alignStopRowKeys(prev, stops)];
      const [movedKey] = nextKeys.splice(index, 1);
      nextKeys.splice(targetIndex, 0, movedKey);
      return nextKeys;
    });
    const next = [...stops];
    const [moved] = next.splice(index, 1);
    next.splice(targetIndex, 0, moved);
    onChange(next);
  };

  const handleSelectSuggestion = (index: number, suggestion: GeocodeSuggestionModel) => {
    handleUpdateStop(index, {
      city: suggestion.city || stops[index]?.city || "",
      address: suggestion.address || stops[index]?.address || "",
      latitude: suggestion.latitude ?? null,
      longitude: suggestion.longitude ?? null,
    });
  };

  return (
    <Box sx={{ mt: 2 }}>
      <Stack
        direction="row"
        justifyContent="space-between"
        alignItems="center"
        spacing={1}
        sx={{ mb: 1 }}
      >
        <Typography variant="subtitle2" color="text.secondary">
          {t("ads.stops.sectionTitle")}
        </Typography>
        <Button
          type="button"
          size="small"
          variant="outlined"
          startIcon={<AddOutlinedIcon />}
          disabled={stops.length >= maxStops}
          onClick={handleAddStop}
        >
          {t("ads.stops.addStop")}
        </Button>
      </Stack>

      {listError ? (
        <FormHelperText error sx={{ mb: 1 }}>
          {listError}
        </FormHelperText>
      ) : null}

      {stops.length === 0 ? (
        <Typography variant="caption" color="text.secondary" display="block">
          {t("ads.stops.emptyHint")}
        </Typography>
      ) : (
        <Stack spacing={1.5}>
          {stops.map((stop, index) => {
            const rowKey = stop.id ?? rowKeys[index] ?? `stop-${index}`;
            const rowErr = errors?.[index];
            const hasCoords =
              typeof stop.latitude === "number" && typeof stop.longitude === "number";
            const isStopLocked = Boolean(stop.id && bookedStopIdSet.has(stop.id));
            const canMoveUp = index > 0 && canSwapAdjacentStops(stops, index, -1, bookedStopIdSet);
            const canMoveDown =
              index < stops.length - 1 && canSwapAdjacentStops(stops, index, 1, bookedStopIdSet);

            return (
              <Paper key={rowKey} variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
                <Stack
                  direction="row"
                  justifyContent="space-between"
                  alignItems="center"
                  flexWrap="wrap"
                  useFlexGap
                  gap={1}
                  sx={{ mb: 1 }}
                >
                  <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                    <Typography variant="caption" fontWeight={600} color="primary">
                      {t("ads.stops.stopNumber", { index: index + 1 })}
                    </Typography>
                    {isStopLocked ? (
                      <Chip
                        icon={<LockOutlinedIcon fontSize="small" />}
                        size="small"
                        color="warning"
                        variant="outlined"
                        label={t("ads.stops.lockedByBooking")}
                      />
                    ) : null}
                  </Stack>
                  <Stack
                    direction="row"
                    spacing={0.5}
                    alignItems="center"
                    flexWrap="wrap"
                    useFlexGap
                  >
                    {hasCoords ? (
                      <Chip
                        icon={<LocationOnRoundedIcon fontSize="small" />}
                        size="small"
                        color="primary"
                        variant="outlined"
                        label={t("wizard.locationCoordinatesBadge", {
                          lat: stop.latitude!.toFixed(4),
                          lon: stop.longitude!.toFixed(4),
                        })}
                        onDelete={() =>
                          handleUpdateStop(index, { latitude: null, longitude: null })
                        }
                      />
                    ) : null}
                    <IconButton
                      size="small"
                      aria-label={t("ads.stops.moveUp")}
                      disabled={!canMoveUp}
                      onClick={() => handleMoveStop(index, -1)}
                    >
                      <ArrowUpwardOutlinedIcon fontSize="small" />
                    </IconButton>
                    <IconButton
                      size="small"
                      aria-label={t("ads.stops.moveDown")}
                      disabled={!canMoveDown}
                      onClick={() => handleMoveStop(index, 1)}
                    >
                      <ArrowDownwardOutlinedIcon fontSize="small" />
                    </IconButton>
                    <IconButton
                      size="small"
                      color="error"
                      aria-label={t("ads.stops.removeStop")}
                      disabled={isStopLocked}
                      onClick={() => handleRemoveStop(index)}
                    >
                      <DeleteOutlineIcon fontSize="small" />
                    </IconButton>
                  </Stack>
                </Stack>

                <LocationAutocomplete
                  id={`stop-autocomplete-${rowKey}`}
                  label={t("ads.stops.searchLabel")}
                  onSelectSuggestion={(s) => handleSelectSuggestion(index, s)}
                  sx={{ mb: 1.5 }}
                />

                <Grid container spacing={1.5}>
                  <Grid item xs={12} sm={4}>
                    <TextField
                      required
                      fullWidth
                      size="small"
                      label={t("ads.stops.cityLabel")}
                      value={stop.city}
                      error={Boolean(rowErr?.cityError)}
                      helperText={rowErr?.cityError}
                      onChange={(e) =>
                        handleUpdateStop(index, {
                          city: e.target.value,
                          latitude: null,
                          longitude: null,
                        })
                      }
                    />
                  </Grid>
                  <Grid item xs={12} sm={4}>
                    <TextField
                      fullWidth
                      size="small"
                      label={t("ads.stops.addressLabel")}
                      value={stop.address}
                      onChange={(e) =>
                        handleUpdateStop(index, {
                          address: e.target.value,
                          latitude: null,
                          longitude: null,
                        })
                      }
                    />
                  </Grid>
                  <Grid item xs={6} sm={2}>
                    <TextField
                      fullWidth
                      size="small"
                      type="number"
                      label={t("ads.stops.offsetLabel")}
                      placeholder="60"
                      inputProps={{ min: 0, max: 10080 }}
                      value={stop.estimatedOffsetMinutes ?? ""}
                      error={Boolean(rowErr?.offsetError)}
                      helperText={rowErr?.offsetError}
                      onChange={(e) => {
                        const raw = e.target.value.trim();
                        if (!raw) {
                          handleUpdateStop(index, { estimatedOffsetMinutes: null });
                        } else {
                          const parsed = Number.parseInt(raw, 10);
                          handleUpdateStop(index, {
                            estimatedOffsetMinutes: Number.isFinite(parsed) ? parsed : null,
                          });
                        }
                      }}
                    />
                  </Grid>
                  <Grid item xs={6} sm={2}>
                    <TextField
                      fullWidth
                      size="small"
                      type="number"
                      label={t("ads.stops.priceFromStartLabel")}
                      placeholder={t("ads.stops.priceFromStartAuto")}
                      inputProps={{ min: 0, step: "0.01" }}
                      value={stop.priceFromStart ?? ""}
                      error={Boolean(rowErr?.priceError)}
                      helperText={rowErr?.priceError}
                      onChange={(e) => {
                        const raw = e.target.value.trim();
                        if (!raw) {
                          handleUpdateStop(index, { priceFromStart: null });
                        } else {
                          const parsed = Number.parseFloat(raw);
                          handleUpdateStop(index, {
                            priceFromStart: Number.isFinite(parsed) ? parsed : null,
                          });
                        }
                      }}
                    />
                  </Grid>
                </Grid>
              </Paper>
            );
          })}
        </Stack>
      )}
    </Box>
  );
};

export default StopLocationsEditor;
