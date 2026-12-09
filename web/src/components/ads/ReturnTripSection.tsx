import { Box, Checkbox, Divider, FormControlLabel } from "@mui/material";
import { AdapterDateFns } from "@mui/x-date-pickers/AdapterDateFnsV3";
import { DateTimePicker } from "@mui/x-date-pickers/DateTimePicker";
import { LocalizationProvider } from "@mui/x-date-pickers/LocalizationProvider";
import { enUS } from "date-fns/locale/en-US";
import { et } from "date-fns/locale/et";
import { useTranslation } from "react-i18next";
import { normalizeLanguage } from "../../i18n";

export interface ReturnTripSectionProps {
  enabled: boolean;
  onToggle: (enabled: boolean) => void;
  returnStartAt: Date | null;
  onReturnStartAtChange: (date: Date | null) => void;
  errorText?: string;
}

const ReturnTripSection = ({
  enabled,
  onToggle,
  returnStartAt,
  onReturnStartAtChange,
  errorText,
}: ReturnTripSectionProps) => {
  const { t, i18n } = useTranslation();
  const dateLocale = normalizeLanguage(i18n.language) === "en" ? enUS : et;

  return (
    <Box sx={{ mt: 3, px: 2 }}>
      <Divider sx={{ mb: 2 }} />
      <FormControlLabel
        control={
          <Checkbox
            id="return-trip-checkbox"
            checked={enabled}
            onChange={(e) => onToggle(e.target.checked)}
          />
        }
        label={t("wizard.returnTrip.checkboxLabel")}
      />
      {enabled ? (
        <Box sx={{ mt: 1 }}>
          <LocalizationProvider dateAdapter={AdapterDateFns} adapterLocale={dateLocale}>
            <DateTimePicker
              label={t("wizard.returnTrip.returnStartAtLabel")}
              value={returnStartAt}
              onChange={onReturnStartAtChange}
              slotProps={{
                textField: {
                  id: "return-start-at",
                  required: true,
                  fullWidth: true,
                  variant: "standard",
                  error: Boolean(errorText),
                  helperText: errorText || undefined,
                },
              }}
            />
          </LocalizationProvider>
        </Box>
      ) : null}
    </Box>
  );
};

export default ReturnTripSection;
