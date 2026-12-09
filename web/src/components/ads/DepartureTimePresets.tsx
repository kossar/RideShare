import { Schedule as ScheduleIcon } from "@mui/icons-material";
import { Box, Chip, Stack, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import { type DepartureTimePreset, getDeparturePresetDate } from "../../helpers/adWizardHelpers";

export interface DepartureTimePresetsProps {
  value: Date | null;
  onSelect: (nextDate: Date) => void;
}

const PRESETS: Array<{ key: DepartureTimePreset; labelKey: string }> = [
  { key: "todayEvening", labelKey: "wizard.timePresets.todayEvening" },
  { key: "tomorrowMorning", labelKey: "wizard.timePresets.tomorrowMorning" },
  { key: "thisFriday", labelKey: "wizard.timePresets.thisFriday" },
];

const DepartureTimePresets = ({ value, onSelect }: DepartureTimePresetsProps) => {
  const { t } = useTranslation();

  const isPresetSelected = (preset: DepartureTimePreset): boolean => {
    if (!value || Number.isNaN(value.getTime())) {
      return false;
    }
    const presetDate = getDeparturePresetDate(preset);
    return Math.abs(value.getTime() - presetDate.getTime()) < 60_000;
  };

  return (
    <Box sx={{ mt: 1.5, mb: 0.5 }}>
      <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 0.75 }}>
        {t("wizard.timePresets.label")}
      </Typography>
      <Stack direction="row" flexWrap="wrap" gap={1}>
        {PRESETS.map(({ key, labelKey }) => {
          const selected = isPresetSelected(key);
          return (
            <Chip
              key={key}
              icon={<ScheduleIcon fontSize="small" />}
              label={t(labelKey)}
              size="small"
              clickable
              color={selected ? "primary" : "default"}
              variant={selected ? "filled" : "outlined"}
              aria-pressed={selected}
              onClick={() => onSelect(getDeparturePresetDate(key))}
            />
          );
        })}
      </Stack>
    </Box>
  );
};

export default DepartureTimePresets;
