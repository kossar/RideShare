import BoltRoundedIcon from "@mui/icons-material/BoltRounded";
import {
  Box,
  Checkbox,
  FormControl,
  FormControlLabel,
  InputLabel,
  MenuItem,
  Select,
  Stack,
  Switch,
  Typography,
} from "@mui/material";
import { useTranslation } from "react-i18next";

export interface InstantBookValue {
  instantBookEnabled: boolean;
  instantBookVerifiedOnly: boolean;
  instantBookExcludeRecentNoShows: boolean;
  instantBookMinRating: number | null;
}

export interface InstantBookFieldsProps {
  value: InstantBookValue;
  onChange: (next: InstantBookValue) => void;
}

const PRESET_RATINGS = [3, 3.5, 4, 4.5, 5] as const;

const InstantBookFields = ({ value, onChange }: InstantBookFieldsProps) => {
  const { t } = useTranslation();

  const ratingOptions =
    value.instantBookMinRating != null &&
    !PRESET_RATINGS.includes(value.instantBookMinRating as (typeof PRESET_RATINGS)[number])
      ? [...PRESET_RATINGS, value.instantBookMinRating].sort((a, b) => a - b)
      : [...PRESET_RATINGS];

  const selectValue = value.instantBookMinRating != null ? String(value.instantBookMinRating) : "";

  return (
    <Box
      sx={{
        mt: 2,
        p: 2,
        border: 1,
        borderColor: value.instantBookEnabled ? "success.main" : "divider",
        borderRadius: 1.5,
      }}
    >
      <Stack direction="row" spacing={0.75} alignItems="center" sx={{ mb: 0.5 }}>
        <BoltRoundedIcon
          fontSize="small"
          color={value.instantBookEnabled ? "success" : "action"}
          aria-hidden="true"
        />
        <Typography variant="subtitle2" color="text.primary">
          {t("ads.instantBook.sectionTitle")}
        </Typography>
      </Stack>

      <FormControlLabel
        control={
          <Switch
            checked={value.instantBookEnabled}
            inputProps={{ role: "switch" }}
            onChange={(_e, checked) =>
              onChange({
                instantBookEnabled: checked,
                instantBookVerifiedOnly: checked ? value.instantBookVerifiedOnly : false,
                instantBookExcludeRecentNoShows: checked
                  ? value.instantBookEnabled
                    ? value.instantBookExcludeRecentNoShows
                    : true
                  : false,
                instantBookMinRating: checked ? value.instantBookMinRating : null,
              })
            }
          />
        }
        label={t("ads.instantBook.toggleLabel")}
      />

      <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 1 }}>
        {t("ads.instantBook.toggleHint")}
      </Typography>

      {value.instantBookEnabled ? (
        <Stack spacing={1.5} sx={{ mt: 1.5 }}>
          <FormControlLabel
            control={
              <Checkbox
                checked={value.instantBookVerifiedOnly}
                onChange={(_e, checked) =>
                  onChange({
                    ...value,
                    instantBookVerifiedOnly: checked,
                  })
                }
              />
            }
            label={t("ads.instantBook.verifiedOnlyLabel")}
          />

          <Box>
            <FormControlLabel
              control={
                <Checkbox
                  checked={value.instantBookExcludeRecentNoShows}
                  onChange={(_e, checked) =>
                    onChange({
                      ...value,
                      instantBookExcludeRecentNoShows: checked,
                    })
                  }
                />
              }
              label={t("ads.instantBook.excludeRecentNoShowsLabel")}
            />
            <Typography variant="caption" color="text.secondary" display="block" sx={{ ml: 4 }}>
              {t("ads.instantBook.excludeRecentNoShowsHint")}
            </Typography>
          </Box>

          <FormControl size="small" fullWidth>
            <InputLabel id="instant-book-min-rating-label">
              {t("ads.instantBook.minRatingLabel")}
            </InputLabel>
            <Select
              labelId="instant-book-min-rating-label"
              id="instant-book-min-rating-select"
              label={t("ads.instantBook.minRatingLabel")}
              value={selectValue}
              onChange={(e) => {
                const raw = e.target.value;
                onChange({
                  ...value,
                  instantBookMinRating: raw === "" ? null : Number(raw),
                });
              }}
            >
              <MenuItem value="">
                <em>{t("ads.instantBook.anyRating")}</em>
              </MenuItem>
              {ratingOptions.map((rating) => (
                <MenuItem key={rating} value={String(rating)}>
                  {t("ads.instantBook.ratingOption", { rating })}
                </MenuItem>
              ))}
            </Select>
          </FormControl>
        </Stack>
      ) : null}
    </Box>
  );
};

export default InstantBookFields;
