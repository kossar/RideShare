import CheckCircleOutlineIcon from "@mui/icons-material/CheckCircleOutline";
import DirectionsCarIcon from "@mui/icons-material/DirectionsCarOutlined";
import HourglassEmptyIcon from "@mui/icons-material/HourglassEmpty";
import LocationOnIcon from "@mui/icons-material/LocationOnRounded";
import ScheduleIcon from "@mui/icons-material/ScheduleOutlined";
import { Chip, Stack, Typography } from "@mui/material";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";
import type {
  CheckInTransportRequest,
  RideCheckInModel,
  RideCheckInUpdatedEvent,
} from "../../api/types";

export type CheckInActionStatus = CheckInTransportRequest["status"];

const DELAY_MINUTE_PRESETS = [5, 10, 15, 30, 45, 60] as const;

export function formatCheckInStatusText(checkIn: RideCheckInModel, t: TFunction): string | null {
  switch (checkIn.status) {
    case "Confirmed":
      return t("matching.checkIn.statusConfirmed");
    case "OnTheWay":
      return t("matching.checkIn.statusOnTheWay");
    case "ArrivedAtPickup":
      return t("matching.checkIn.statusArrivedAtPickup");
    case "RunningLate":
      return typeof checkIn.delayMinutes === "number" && checkIn.delayMinutes > 0
        ? t("matching.checkIn.statusRunningLateMinutes", { minutes: checkIn.delayMinutes })
        : t("matching.checkIn.statusRunningLate");
    default:
      return null;
  }
}

export function getCheckInChipColor(
  status: RideCheckInModel["status"]
): "info" | "success" | "warning" | "default" {
  switch (status) {
    case "Confirmed":
      return "success";
    case "OnTheWay":
      return "info";
    case "ArrivedAtPickup":
      return "success";
    case "RunningLate":
      return "warning";
    default:
      return "default";
  }
}

function getCheckInIcon(status: RideCheckInModel["status"]) {
  switch (status) {
    case "Confirmed":
      return <CheckCircleOutlineIcon fontSize="small" />;
    case "OnTheWay":
      return <DirectionsCarIcon fontSize="small" />;
    case "ArrivedAtPickup":
      return <LocationOnIcon fontSize="small" />;
    case "RunningLate":
      return <ScheduleIcon fontSize="small" />;
    default:
      return undefined;
  }
}

export function applyRideCheckInEvent<
  T extends {
    id?: string;
    driverCheckIn?: RideCheckInModel | null;
    passengerCheckIn?: RideCheckInModel | null;
  },
>(item: T, event: RideCheckInUpdatedEvent): T {
  if (item.id !== event.transportId) {
    return item;
  }

  const nextCheckIn: RideCheckInModel = {
    status: event.status,
    delayMinutes: event.delayMinutes ?? null,
    updatedAtUtc: event.updatedAtUtc,
  };

  return event.participantRole === "Driver"
    ? { ...item, driverCheckIn: nextCheckIn }
    : { ...item, passengerCheckIn: nextCheckIn };
}

export interface RideCheckInControlsProps {
  transportId?: string;
  status?: string | null;
  canConfirmAttendance?: boolean;
  canCheckIn?: boolean;
  ownCheckIn?: RideCheckInModel | null;
  counterpartCheckIn?: RideCheckInModel | null;
  counterpartRole: "Driver" | "Passenger";
  disabled?: boolean;
  onCheckIn?: (
    transportId: string,
    nextStatus: CheckInActionStatus,
    delayMinutes?: number | null
  ) => Promise<void> | void;
}

const ACTION_OPTIONS: Array<{
  status: CheckInActionStatus;
  labelKey: string;
  color: "info" | "success" | "warning";
}> = [
  { status: "OnTheWay", labelKey: "matching.checkIn.onTheWay", color: "info" },
  { status: "ArrivedAtPickup", labelKey: "matching.checkIn.arrivedAtPickup", color: "success" },
  { status: "RunningLate", labelKey: "matching.checkIn.runningLate", color: "warning" },
];

export const RideCheckInControls = ({
  transportId,
  status,
  canConfirmAttendance = false,
  canCheckIn = false,
  ownCheckIn,
  counterpartCheckIn,
  counterpartRole,
  disabled = false,
  onCheckIn,
}: RideCheckInControlsProps) => {
  const { t } = useTranslation();

  const isTerminalHidden = status === "Cancelled" || status === "Denied" || status === "Expired";
  const counterpartStatusText =
    counterpartCheckIn && !isTerminalHidden ? formatCheckInStatusText(counterpartCheckIn, t) : null;
  const ownStatusText =
    ownCheckIn && !isTerminalHidden ? formatCheckInStatusText(ownCheckIn, t) : null;

  const canActCheckIn = Boolean(status === "Accepted" && canCheckIn && transportId && onCheckIn);
  const canActConfirm = Boolean(
    status === "Accepted" && canConfirmAttendance && transportId && onCheckIn
  );
  const isConfirmationActive = Boolean(
    status === "Accepted" && (canConfirmAttendance || canCheckIn)
  );
  const showCounterpartAwaiting = isConfirmationActive && !counterpartStatusText;
  const showOwnAwaiting = canActConfirm && !canActCheckIn && !ownStatusText;
  const showOwnConfirmedInCheckInWindow = canActCheckIn && ownCheckIn?.status === "Confirmed";
  const showReadOnlyOwn = !canActCheckIn && !canActConfirm && Boolean(ownStatusText && ownCheckIn);

  if (
    !canActCheckIn &&
    !canActConfirm &&
    !counterpartStatusText &&
    !ownStatusText &&
    !showCounterpartAwaiting
  ) {
    return null;
  }

  const counterpartRoleLabel =
    counterpartRole === "Driver"
      ? t("matching.checkIn.roleDriver")
      : t("matching.checkIn.rolePassenger");

  const hasStatusPills = Boolean(
    counterpartStatusText ||
    showCounterpartAwaiting ||
    showReadOnlyOwn ||
    showOwnAwaiting ||
    showOwnConfirmedInCheckInWindow
  );

  return (
    <Stack spacing={0.75} sx={{ mt: 1 }}>
      {hasStatusPills ? (
        <Stack direction="row" spacing={0.75} alignItems="center" flexWrap="wrap" useFlexGap>
          {counterpartStatusText && counterpartCheckIn ? (
            <Chip
              size="small"
              color={getCheckInChipColor(counterpartCheckIn.status)}
              icon={getCheckInIcon(counterpartCheckIn.status)}
              label={t("matching.checkIn.pillLabel", {
                role: counterpartRoleLabel,
                status: counterpartStatusText,
              })}
            />
          ) : showCounterpartAwaiting ? (
            <Chip
              size="small"
              variant="outlined"
              color="default"
              icon={<HourglassEmptyIcon fontSize="small" />}
              label={t("matching.checkIn.pillLabel", {
                role: counterpartRoleLabel,
                status: t("matching.checkIn.statusAwaitingConfirmation"),
              })}
            />
          ) : null}
          {showOwnAwaiting ? (
            <Chip
              size="small"
              variant="outlined"
              color="default"
              icon={<HourglassEmptyIcon fontSize="small" />}
              label={t("matching.checkIn.pillLabel", {
                role: t("matching.checkIn.roleSelf"),
                status: t("matching.checkIn.statusAwaitingConfirmation"),
              })}
            />
          ) : null}
          {(showReadOnlyOwn || showOwnConfirmedInCheckInWindow) && ownStatusText && ownCheckIn ? (
            <Chip
              size="small"
              variant="outlined"
              color={getCheckInChipColor(ownCheckIn.status)}
              icon={getCheckInIcon(ownCheckIn.status)}
              label={t("matching.checkIn.pillLabel", {
                role: t("matching.checkIn.roleSelf"),
                status: ownStatusText,
              })}
            />
          ) : null}
        </Stack>
      ) : null}

      {canActConfirm && !canActCheckIn && transportId && onCheckIn ? (
        <Stack direction="row" spacing={0.75} alignItems="center" flexWrap="wrap" useFlexGap>
          <Typography variant="caption" color="text.secondary">
            {t("matching.checkIn.confirmLabel")}
          </Typography>
          <Chip
            size="small"
            clickable
            disabled={disabled}
            color={ownCheckIn?.status === "Confirmed" ? "success" : "primary"}
            variant={ownCheckIn?.status === "Confirmed" ? "filled" : "outlined"}
            icon={<CheckCircleOutlineIcon fontSize="small" />}
            label={
              ownCheckIn?.status === "Confirmed"
                ? t("matching.checkIn.confirmedSelf")
                : t("matching.checkIn.confirmAttendance")
            }
            aria-pressed={ownCheckIn?.status === "Confirmed"}
            onClick={() => void onCheckIn(transportId, "Confirmed", null)}
          />
        </Stack>
      ) : null}

      {canActCheckIn && transportId && onCheckIn ? (
        <Stack spacing={0.75}>
          <Stack direction="row" spacing={0.75} alignItems="center" flexWrap="wrap" useFlexGap>
            <Typography variant="caption" color="text.secondary">
              {t("matching.checkIn.label")}
            </Typography>
            {ACTION_OPTIONS.map((opt) => {
              const isSelected = ownCheckIn?.status === opt.status;
              return (
                <Chip
                  key={opt.status}
                  size="small"
                  clickable
                  disabled={disabled}
                  color={isSelected ? opt.color : "default"}
                  variant={isSelected ? "filled" : "outlined"}
                  icon={getCheckInIcon(opt.status)}
                  label={t(opt.labelKey)}
                  aria-pressed={isSelected}
                  onClick={() =>
                    void onCheckIn(
                      transportId,
                      opt.status,
                      opt.status === "RunningLate" ? (ownCheckIn?.delayMinutes ?? null) : null
                    )
                  }
                />
              );
            })}
          </Stack>
          {ownCheckIn?.status === "RunningLate" ? (
            <Stack
              direction="row"
              spacing={0.5}
              alignItems="center"
              flexWrap="wrap"
              useFlexGap
              role="group"
              aria-label={t("matching.checkIn.delayGroupAria")}
            >
              {DELAY_MINUTE_PRESETS.map((minutes) => {
                const isSelected = ownCheckIn.delayMinutes === minutes;
                return (
                  <Chip
                    key={minutes}
                    size="small"
                    clickable
                    disabled={disabled}
                    color={isSelected ? "warning" : "default"}
                    variant={isSelected ? "filled" : "outlined"}
                    label={t("matching.checkIn.delayOption", { minutes })}
                    aria-pressed={isSelected}
                    onClick={() => void onCheckIn(transportId, "RunningLate", minutes)}
                  />
                );
              })}
            </Stack>
          ) : null}
        </Stack>
      ) : null}
    </Stack>
  );
};

export default RideCheckInControls;
