import { Box, Button, Chip, Divider, Stack, TextField, Typography } from "@mui/material";
import { useState } from "react";
import { ToTextHelper } from "../../helpers/ToTextHelper";

export const MAX_ADDITIONAL_RECURRENCE_DATES = 11;

export interface RecurrenceDatePickerProps {
  dates: string[];
  onChange: (next: string[]) => void;
  scheduleName: string;
  onScheduleNameChange: (name: string) => void;
}

const RecurrenceDatePicker = ({
  dates,
  onChange,
  scheduleName,
  onScheduleNameChange,
}: RecurrenceDatePickerProps) => {
  const [draftDate, setDraftDate] = useState("");
  const [error, setError] = useState<string | null>(null);

  const handleAdd = () => {
    setError(null);
    if (!draftDate) {
      setError("Vali lisakuupäev ja kellaaeg.");
      return;
    }
    if (dates.length >= MAX_ADDITIONAL_RECURRENCE_DATES) {
      setError(`Kokku saab lisada kuni ${MAX_ADDITIONAL_RECURRENCE_DATES + 1} korduvat sõitu.`);
      return;
    }
    const parsed = new Date(draftDate);
    if (Number.isNaN(parsed.getTime())) {
      setError("Vigane kuupäev.");
      return;
    }
    const iso = parsed.toISOString();
    if (dates.includes(iso)) {
      setError("See kuupäev on juba lisatud.");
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
        Korduv sõit (valikuline)
      </Typography>
      <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
        Lisa täiendavaid väljumisaegu (kokku kuni {MAX_ADDITIONAL_RECURRENCE_DATES + 1} sõitu).
      </Typography>

      <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5} alignItems={{ sm: "center" }}>
        <TextField
          id="recurrence-date-input"
          label="Lisakuupäev"
          type="datetime-local"
          size="small"
          InputLabelProps={{ shrink: true }}
          value={draftDate}
          onChange={(e) => {
            setDraftDate(e.target.value);
            setError(null);
          }}
          error={Boolean(error)}
          helperText={error ?? undefined}
          sx={{ flexGrow: 1 }}
        />
        <Button
          type="button"
          variant="outlined"
          onClick={handleAdd}
          disabled={dates.length >= MAX_ADDITIONAL_RECURRENCE_DATES}
        >
          Lisa kuupäev
        </Button>
      </Stack>

      {dates.length > 0 ? (
        <Box sx={{ mt: 2 }}>
          <TextField
            id="schedule-name-input"
            label="Plaani nimi (valikuline)"
            size="small"
            fullWidth
            inputProps={{ maxLength: 128 }}
            value={scheduleName}
            onChange={(e) => onScheduleNameChange(e.target.value)}
            sx={{ mb: 1.5 }}
          />
          <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 1 }}>
            Kokku {dates.length + 1} sõitu:
          </Typography>
          <Stack direction="row" flexWrap="wrap" gap={1}>
            {dates.map((iso) => (
              <Chip
                key={iso}
                label={ToTextHelper.dateToText(iso)}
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
