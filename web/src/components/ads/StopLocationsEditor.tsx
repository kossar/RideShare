import AddOutlinedIcon from "@mui/icons-material/AddOutlined";
import ArrowDownwardOutlinedIcon from "@mui/icons-material/ArrowDownwardOutlined";
import ArrowUpwardOutlinedIcon from "@mui/icons-material/ArrowUpwardOutlined";
import DeleteOutlineIcon from "@mui/icons-material/DeleteOutline";
import LocationOnRoundedIcon from "@mui/icons-material/LocationOnRounded";
import {
  Box,
  Button,
  Chip,
  Grid,
  IconButton,
  Paper,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { useTranslation } from "react-i18next";
import type { GeocodeSuggestionModel } from "../../api/types";
import type { StopLocationDraft } from "../../types/adWizardTypes";
import LocationAutocomplete from "../LocationAutocomplete";

export const MAX_STOP_LOCATIONS = 10;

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
}

const StopLocationsEditor = ({
  stops,
  onChange,
  errors,
  maxStops = MAX_STOP_LOCATIONS,
}: StopLocationsEditorProps) => {
  const { t } = useTranslation();

  const handleAddStop = () => {
    if (stops.length >= maxStops) return;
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
    onChange(stops.filter((_, i) => i !== index));
  };

  const handleMoveStop = (index: number, direction: -1 | 1) => {
    const targetIndex = index + direction;
    if (targetIndex < 0 || targetIndex >= stops.length) return;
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

      {stops.length === 0 ? (
        <Typography variant="caption" color="text.secondary" display="block">
          {t("ads.stops.emptyHint")}
        </Typography>
      ) : (
        <Stack spacing={1.5}>
          {stops.map((stop, index) => {
            const rowErr = errors?.[index];
            const hasCoords =
              typeof stop.latitude === "number" && typeof stop.longitude === "number";

            return (
              <Paper key={`stop-${index}`} variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
                <Stack
                  direction="row"
                  justifyContent="space-between"
                  alignItems="center"
                  sx={{ mb: 1 }}
                >
                  <Typography variant="caption" fontWeight={600} color="primary">
                    {t("ads.stops.stopNumber", { index: index + 1 })}
                  </Typography>
                  <Stack direction="row" spacing={0.5} alignItems="center">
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
                      disabled={index === 0}
                      onClick={() => handleMoveStop(index, -1)}
                    >
                      <ArrowUpwardOutlinedIcon fontSize="small" />
                    </IconButton>
                    <IconButton
                      size="small"
                      aria-label={t("ads.stops.moveDown")}
                      disabled={index === stops.length - 1}
                      onClick={() => handleMoveStop(index, 1)}
                    >
                      <ArrowDownwardOutlinedIcon fontSize="small" />
                    </IconButton>
                    <IconButton
                      size="small"
                      color="error"
                      aria-label={t("ads.stops.removeStop")}
                      onClick={() => handleRemoveStop(index)}
                    >
                      <DeleteOutlineIcon fontSize="small" />
                    </IconButton>
                  </Stack>
                </Stack>

                <LocationAutocomplete
                  id={`stop-autocomplete-${index}`}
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
