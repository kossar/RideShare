import EditLocationAltRoundedIcon from "@mui/icons-material/EditLocationAltRounded";
import LuggageRoundedIcon from "@mui/icons-material/LuggageRounded";
import NoLuggageRoundedIcon from "@mui/icons-material/NoLuggageRounded";
import PetsRoundedIcon from "@mui/icons-material/PetsRounded";
import SmokeFreeRoundedIcon from "@mui/icons-material/SmokeFreeRounded";
import SmokingRoomsRoundedIcon from "@mui/icons-material/SmokingRoomsRounded";
import { Chip, Stack } from "@mui/material";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";
import type { CreateUpdateTransportNeedModel } from "../../api/types";

export interface RidePreferencesValue {
  luggageSize?: CreateUpdateTransportNeedModel["luggageSize"];
  petsAllowed?: boolean | null;
  smokingAllowed?: boolean | null;
  flexiblePickup?: boolean | null;
}

export function hasRidePreferences(prefs?: RidePreferencesValue | null): boolean {
  if (!prefs) return false;
  return Boolean(
    prefs.luggageSize ||
    typeof prefs.petsAllowed === "boolean" ||
    typeof prefs.smokingAllowed === "boolean" ||
    typeof prefs.flexiblePickup === "boolean"
  );
}

export function getLuggageSizeLabel(luggageSize: string, t: TFunction): string {
  switch (luggageSize.toLowerCase()) {
    case "none":
      return t("ads.preferences.luggageNone");
    case "small":
      return t("ads.preferences.luggageSmall");
    case "medium":
      return t("ads.preferences.luggageMedium");
    case "large":
      return t("ads.preferences.luggageLarge");
    default:
      return luggageSize;
  }
}

export interface RidePreferenceChipsProps {
  preferences: RidePreferencesValue;
  size?: "small" | "medium";
}

const RidePreferenceChips = ({ preferences, size = "small" }: RidePreferenceChipsProps) => {
  const { t } = useTranslation();

  if (!hasRidePreferences(preferences)) {
    return null;
  }

  const normalizedLuggage = preferences.luggageSize?.trim() || null;

  return (
    <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap>
      {normalizedLuggage ? (
        <Chip
          size={size}
          variant="outlined"
          icon={
            normalizedLuggage.toLowerCase() === "none" ? (
              <NoLuggageRoundedIcon fontSize="small" />
            ) : (
              <LuggageRoundedIcon fontSize="small" />
            )
          }
          label={getLuggageSizeLabel(normalizedLuggage, t)}
        />
      ) : null}

      {typeof preferences.petsAllowed === "boolean" ? (
        <Chip
          size={size}
          variant="outlined"
          color={preferences.petsAllowed ? "success" : "default"}
          icon={<PetsRoundedIcon fontSize="small" />}
          label={
            preferences.petsAllowed
              ? t("ads.preferences.petsAllowed")
              : t("ads.preferences.petsNotAllowed")
          }
        />
      ) : null}

      {typeof preferences.smokingAllowed === "boolean" ? (
        <Chip
          size={size}
          variant="outlined"
          color={preferences.smokingAllowed ? "default" : "success"}
          icon={
            preferences.smokingAllowed ? (
              <SmokingRoomsRoundedIcon fontSize="small" />
            ) : (
              <SmokeFreeRoundedIcon fontSize="small" />
            )
          }
          label={
            preferences.smokingAllowed
              ? t("ads.preferences.smokingAllowed")
              : t("ads.preferences.smokingNotAllowed")
          }
        />
      ) : null}

      {typeof preferences.flexiblePickup === "boolean" ? (
        <Chip
          size={size}
          variant="outlined"
          color={preferences.flexiblePickup ? "info" : "default"}
          icon={<EditLocationAltRoundedIcon fontSize="small" />}
          label={
            preferences.flexiblePickup
              ? t("ads.preferences.flexiblePickup")
              : t("ads.preferences.fixedPickup")
          }
        />
      ) : null}
    </Stack>
  );
};

export default RidePreferenceChips;
