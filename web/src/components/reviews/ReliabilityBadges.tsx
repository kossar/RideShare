import DirectionsCarRoundedIcon from "@mui/icons-material/DirectionsCarRounded";
import ScheduleRoundedIcon from "@mui/icons-material/ScheduleRounded";
import VerifiedUserOutlinedIcon from "@mui/icons-material/VerifiedUserOutlined";
import WarningAmberRoundedIcon from "@mui/icons-material/WarningAmberRounded";
import { Chip, Stack } from "@mui/material";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";

export function formatCompletionRate(percent: number): string {
  return Number.isInteger(percent) ? String(percent) : percent.toFixed(1);
}

export function formatResponseSpeedValue(minutes: number, t: TFunction): string {
  if (minutes < 1) {
    return t("reliability.responseValueUnderMinute");
  }
  if (minutes < 60) {
    return t("reliability.responseValueMinutes", { count: minutes });
  }
  if (minutes < 1440) {
    return t("reliability.responseValueHours", { count: Math.max(1, Math.round(minutes / 60)) });
  }
  return t("reliability.responseValueDays", { count: Math.max(1, Math.round(minutes / 1440)) });
}

export function formatResponseSpeedChip(minutes: number, t: TFunction): string {
  if (minutes < 1) {
    return t("reliability.responseUnderMinute");
  }
  if (minutes < 60) {
    return t("reliability.responseMinutes", { count: minutes });
  }
  if (minutes < 1440) {
    return t("reliability.responseHours", { count: Math.max(1, Math.round(minutes / 60)) });
  }
  return t("reliability.responseDays", { count: Math.max(1, Math.round(minutes / 1440)) });
}

export interface ReliabilityBadgesProps {
  driverCompletedRidesCount?: number | null;
  passengerCompletedRidesCount?: number | null;
  acceptedCancellationCount?: number | null;
  lateCancellationCount?: number | null;
  reliableCompletionRatePercent?: number | null;
  medianResponseMinutes?: number | null;
}

const ReliabilityBadges = ({
  driverCompletedRidesCount,
  passengerCompletedRidesCount,
  acceptedCancellationCount,
  lateCancellationCount,
  reliableCompletionRatePercent,
  medianResponseMinutes,
}: ReliabilityBadgesProps) => {
  const { t } = useTranslation();

  const driverCount = driverCompletedRidesCount ?? 0;
  const passengerCount = passengerCompletedRidesCount ?? 0;
  const acceptedCancels = acceptedCancellationCount ?? 0;
  const lateCancels = lateCancellationCount ?? 0;
  const hasCompletionRate = typeof reliableCompletionRatePercent === "number";
  const hasResponseSpeed = typeof medianResponseMinutes === "number";
  const hasCompletedRides = driverCount > 0 || passengerCount > 0;
  const hasCancellations = acceptedCancels > 0 || lateCancels > 0;

  if (!hasCompletionRate && !hasResponseSpeed && !hasCompletedRides && !hasCancellations) {
    return null;
  }

  return (
    <Stack direction="row" spacing={0.75} alignItems="center" flexWrap="wrap" useFlexGap>
      {hasCompletionRate ? (
        <Chip
          size="small"
          variant="outlined"
          color={
            reliableCompletionRatePercent >= 90
              ? "success"
              : reliableCompletionRatePercent >= 75
                ? "default"
                : "warning"
          }
          icon={<VerifiedUserOutlinedIcon fontSize="small" />}
          label={t("reliability.completionRateChip", {
            rate: formatCompletionRate(reliableCompletionRatePercent),
          })}
        />
      ) : null}

      {hasResponseSpeed ? (
        <Chip
          size="small"
          variant="outlined"
          icon={<ScheduleRoundedIcon fontSize="small" />}
          label={formatResponseSpeedChip(medianResponseMinutes, t)}
        />
      ) : null}

      {hasCompletedRides ? (
        <Chip
          size="small"
          variant="outlined"
          icon={<DirectionsCarRoundedIcon fontSize="small" />}
          label={t("reliability.roleSplitSummary", {
            driver: driverCount,
            passenger: passengerCount,
          })}
        />
      ) : null}

      {lateCancels > 0 ? (
        <Chip
          size="small"
          variant="outlined"
          color="error"
          icon={<WarningAmberRoundedIcon fontSize="small" />}
          label={t("reliability.lateCancellationsChip", { count: lateCancels })}
        />
      ) : acceptedCancels > 0 ? (
        <Chip
          size="small"
          variant="outlined"
          color="warning"
          icon={<WarningAmberRoundedIcon fontSize="small" />}
          label={t("reliability.cancellationsChip", { count: acceptedCancels })}
        />
      ) : null}
    </Stack>
  );
};

export default ReliabilityBadges;
