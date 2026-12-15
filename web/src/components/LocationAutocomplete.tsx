import LocationOnRoundedIcon from "@mui/icons-material/LocationOnRounded";
import { Autocomplete, Box, CircularProgress, TextField, Typography } from "@mui/material";
import type { SxProps, Theme } from "@mui/material/styles";
import { useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import type { GeocodeSuggestionModel } from "../api/types";
import { CGeocode } from "../configuration";
import { AppContext } from "../context/AppContext";
import { BaseService } from "../services/BaseService";

export interface LocationAutocompleteProps {
  onSelectSuggestion: (suggestion: GeocodeSuggestionModel) => void;
  onClear?: () => void;
  onInputTextChange?: (nextText: string) => void;
  freeSolo?: boolean;
  value?: string;
  id?: string;
  label?: string;
  placeholder?: string;
  noOptionsText?: string;
  debounceMs?: number;
  error?: boolean;
  helperText?: string;
  sx?: SxProps<Theme>;
}

const LocationAutocomplete = ({
  onSelectSuggestion,
  onClear,
  onInputTextChange,
  freeSolo = false,
  value,
  id,
  label,
  placeholder,
  noOptionsText,
  debounceMs = 350,
  error = false,
  helperText,
  sx,
}: LocationAutocompleteProps) => {
  const { t } = useTranslation();
  const { auth } = useContext(AppContext);
  const [inputValue, setInputValue] = useState(value ?? "");
  const [options, setOptions] = useState<GeocodeSuggestionModel[]>([]);
  const [loading, setLoading] = useState(false);
  const skipNextFetchRef = useRef(false);
  const lastEmittedInputRef = useRef(value ?? "");

  useEffect(() => {
    if (value === undefined) return;
    if (value === lastEmittedInputRef.current) {
      return;
    }
    lastEmittedInputRef.current = value;
    skipNextFetchRef.current = true;
    setInputValue(value);
  }, [value]);

  useEffect(() => {
    if (skipNextFetchRef.current) {
      skipNextFetchRef.current = false;
      setLoading(false);
      return;
    }

    const controller = new AbortController();
    const trimmed = inputValue.trim();
    if (trimmed.length < 2) {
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
    <Autocomplete<GeocodeSuggestionModel, false, false, boolean>
      id={id}
      freeSolo={freeSolo}
      options={options}
      loading={loading}
      value={null}
      inputValue={inputValue}
      filterOptions={(x) => x}
      noOptionsText={noOptionsText ?? t("wizard.locationAutocompleteNoOptions")}
      getOptionLabel={(option) =>
        typeof option === "string" ? option : (option.displayName ?? "")
      }
      isOptionEqualToValue={(a, b) =>
        a.displayName === b.displayName && a.latitude === b.latitude && a.longitude === b.longitude
      }
      onInputChange={(_, nextInput, reason) => {
        if (reason === "input") {
          lastEmittedInputRef.current = nextInput;
          setInputValue(nextInput);
          onInputTextChange?.(nextInput);
          if (!nextInput.trim()) {
            onClear?.();
          }
        } else if (reason === "clear") {
          lastEmittedInputRef.current = "";
          setInputValue("");
          setOptions([]);
          onInputTextChange?.("");
          onClear?.();
        }
      }}
      onChange={(_, selected) => {
        if (typeof selected === "string") {
          return;
        }
        if (selected) {
          const nextLabel = selected.displayName ?? "";
          lastEmittedInputRef.current = nextLabel;
          skipNextFetchRef.current = true;
          onSelectSuggestion(selected);
          setInputValue(nextLabel);
        } else {
          lastEmittedInputRef.current = "";
          onClear?.();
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
          label={label ?? t("wizard.locationAutocompleteLabel")}
          placeholder={placeholder ?? t("wizard.locationAutocompletePlaceholder")}
          error={error}
          helperText={helperText}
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
      sx={sx ?? { mb: 1.5 }}
    />
  );
};

export default LocationAutocomplete;
