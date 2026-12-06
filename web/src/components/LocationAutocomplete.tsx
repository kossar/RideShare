import { LocationOnRounded as LocationOnRoundedIcon } from "@mui/icons-material";
import { Autocomplete, Box, CircularProgress, TextField, Typography } from "@mui/material";
import { useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import type { GeocodeSuggestionModel } from "../api/types";
import { CGeocode } from "../configuration";
import { AppContext } from "../context/AppContext";
import { BaseService } from "../services/BaseService";

export interface LocationAutocompleteProps {
  onSelectSuggestion: (suggestion: GeocodeSuggestionModel) => void;
  debounceMs?: number;
}

const LocationAutocomplete = ({
  onSelectSuggestion,
  debounceMs = 350,
}: LocationAutocompleteProps) => {
  const { t } = useTranslation();
  const { auth } = useContext(AppContext);
  const [inputValue, setInputValue] = useState("");
  const [options, setOptions] = useState<GeocodeSuggestionModel[]>([]);
  const [loading, setLoading] = useState(false);
  const skipNextFetchRef = useRef(false);

  useEffect(() => {
    if (skipNextFetchRef.current) {
      skipNextFetchRef.current = false;
      setLoading(false);
      return;
    }

    const controller = new AbortController();
    const trimmed = inputValue.trim();
    if (!auth.token || trimmed.length < 2) {
      setOptions([]);
      setLoading(false);
      return;
    }

    const timer = window.setTimeout(async () => {
      setLoading(true);
      const res = await BaseService.getAll<GeocodeSuggestionModel>(
        `${CGeocode}?q=${encodeURIComponent(trimmed)}&limit=5`,
        auth.token,
        controller.signal
      );
      if (controller.signal.aborted || res.aborted) {
        return;
      }
      if (res.ok && res.data) {
        setOptions(res.data);
      } else {
        setOptions([]);
      }
      setLoading(false);
    }, debounceMs);

    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [auth.token, debounceMs, inputValue]);

  return (
    <Autocomplete<GeocodeSuggestionModel, false, false, false>
      options={options}
      loading={loading}
      value={null}
      inputValue={inputValue}
      filterOptions={(x) => x}
      noOptionsText={t("wizard.locationAutocompleteNoOptions")}
      getOptionLabel={(option) => option.displayName ?? ""}
      isOptionEqualToValue={(a, b) =>
        a.displayName === b.displayName && a.latitude === b.latitude && a.longitude === b.longitude
      }
      onInputChange={(_, nextInput, reason) => {
        if (reason === "input" || reason === "clear") {
          setInputValue(nextInput);
        }
      }}
      onChange={(_, selected) => {
        if (selected) {
          skipNextFetchRef.current = true;
          onSelectSuggestion(selected);
          setInputValue(selected.displayName ?? "");
        }
      }}
      renderOption={(props, option) => (
        <Box
          component="li"
          {...props}
          key={`${option.latitude}-${option.longitude}-${option.displayName}`}
        >
          <LocationOnRoundedIcon fontSize="small" color="action" sx={{ mr: 1, flexShrink: 0 }} />
          <Box sx={{ minWidth: 0 }}>
            <Typography variant="body2" noWrap>
              {option.displayName}
            </Typography>
          </Box>
        </Box>
      )}
      renderInput={(params) => (
        <TextField
          {...params}
          size="small"
          label={t("wizard.locationAutocompleteLabel")}
          placeholder={t("wizard.locationAutocompletePlaceholder")}
          InputProps={{
            ...params.InputProps,
            endAdornment: (
              <>
                {loading ? <CircularProgress color="inherit" size={18} /> : null}
                {params.InputProps.endAdornment}
              </>
            ),
          }}
        />
      )}
      sx={{ mb: 1.5 }}
    />
  );
};

export default LocationAutocomplete;
