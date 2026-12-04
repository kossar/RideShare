import { Box, Button, Chip, Divider, Stack, TextField, Typography } from "@mui/material";
import { useState } from "react";
import { useTranslation } from "react-i18next";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";

export const MAX_ADDITIONAL_RECURRENCE_DATES = 11;

export interface RecurrenceDatePickerProps {
  dates: string[];
  onChange: (next: string[]) => void;
  scheduleName: string;
  onScheduleNameChange: (name: string) => void;
}

type RecurrenceErrorKey =
  "errorMissingDate" | "errorMaxDates" | "errorInvalidDate" | "errorDuplicateDate";

const RecurrenceDatePicker = ({
  dates,
  onChange,
  scheduleName,
  onScheduleNameChange,
}: RecurrenceDatePickerProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const [draftDate, setDraftDate] = useState("");
  const [errorKey, setErrorKey] = useState<RecurrenceErrorKey | null>(null);

  const errorMessage = errorKey
    ? t(`wizard.recurrence.${errorKey}`, { max: MAX_ADDITIONAL_RECURRENCE_DATES + 1 })
    : undefined;

  const handleAdd = () => {
    setErrorKey(null);
    if (!draftDate) {
      setErrorKey("errorMissingDate");
      return;
    }
    if (dates.length >= MAX_ADDITIONAL_RECURRENCE_DATES) {
      setErrorKey("errorMaxDates");
      return;
    }
    const parsed = new Date(draftDate);
    if (Number.isNaN(parsed.getTime())) {
      setErrorKey("errorInvalidDate");
      return;
    }
    const iso = parsed.toISOString();
    if (dates.includes(iso)) {
      setErrorKey("errorDuplicateDate");
      return;
    }
    onChange([...dates, iso].sort());
    setDraftDate("");
  };

  const handleRemove = (iso: string) => {
    onChange(dates.filter((d) => d !== iso));
  };

  return (
    <Box sx={{ mt: 3, px: 2 }}>
      <Divider sx={{ mb: 2 }} />
      <Typography variant="subtitle1" fontWeight={600} gutterBottom>
        {t("wizard.recurrence.title")}
      </Typography>
      <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
        {t("wizard.recurrence.description", { max: MAX_ADDITIONAL_RECURRENCE_DATES + 1 })}
      </Typography>

      <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5} alignItems={{ sm: "center" }}>
        <TextField
          id="recurrence-date-input"
          label={t("wizard.recurrence.additionalDateLabel")}
          type="datetime-local"
          size="small"
          InputLabelProps={{ shrink: true }}
          value={draftDate}
          onChange={(e) => {
            setDraftDate(e.target.value);
            setErrorKey(null);
          }}
          error={Boolean(errorKey)}
          helperText={errorMessage}
          sx={{ flexGrow: 1 }}
        />
        <Button
          type="button"
          variant="outlined"
          onClick={handleAdd}
          disabled={dates.length >= MAX_ADDITIONAL_RECURRENCE_DATES}
        >
          {t("wizard.recurrence.addDateButton")}
        </Button>
      </Stack>

      {dates.length > 0 ? (
        <Box sx={{ mt: 2 }}>
          <TextField
            id="schedule-name-input"
            label={t("wizard.recurrence.scheduleNameLabel")}
            size="small"
            fullWidth
            inputProps={{ maxLength: 128 }}
            value={scheduleName}
            onChange={(e) => onScheduleNameChange(e.target.value)}
            sx={{ mb: 1.5 }}
          />
          <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 1 }}>
            {t("wizard.recurrence.totalRides", { count: dates.length + 1 })}
          </Typography>
          <Stack direction="row" flexWrap="wrap" gap={1}>
            {dates.map((iso) => (
              <Chip
                key={iso}
                label={ToTextHelper.dateToText(iso, lang)}
                onDelete={() => handleRemove(iso)}
                size="small"
              />
            ))}
          </Stack>
        </Box>
      ) : null}
    </Box>
  );
};

export default RecurrenceDatePicker;
