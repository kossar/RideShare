import ScheduleIcon from "@mui/icons-material/Schedule";
import { Chip, Stack, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import type { DepartureTimeWindow } from "../../api/types";
import {
  DEPARTURE_TIME_WINDOWS,
  DEPARTURE_WINDOW_LABELS,
} from "../../helpers/departureWindowHelpers";

export interface DepartureTimeWindowChipsProps {
  selected: readonly DepartureTimeWindow[];
  onToggle: (window: DepartureTimeWindow) => void;
}

const DepartureTimeWindowChips = ({ selected, onToggle }: DepartureTimeWindowChipsProps) => {
  const { t } = useTranslation();

  return (
    <Stack
      direction="row"
      flexWrap="wrap"
      useFlexGap
      alignItems="center"
      gap={0.75}
      role="group"
      aria-label={t("ads.filter.departureWindowsAria")}
    >
      <Typography variant="caption" color="text.secondary" sx={{ mr: 0.25 }}>
        {t("ads.filter.departureWindowsLabel")}:
      </Typography>
      {DEPARTURE_TIME_WINDOWS.map((window) => {
        const isSelected = selected.includes(window);
        return (
          <Chip
            key={window}
            clickable
            size="small"
            icon={<ScheduleIcon fontSize="small" />}
            label={t(DEPARTURE_WINDOW_LABELS[window].labelKey)}
            color={isSelected ? "primary" : "default"}
            variant={isSelected ? "filled" : "outlined"}
            aria-pressed={isSelected}
            onClick={() => onToggle(window)}
          />
        );
      })}
    </Stack>
  );
};

export default DepartureTimeWindowChips;
