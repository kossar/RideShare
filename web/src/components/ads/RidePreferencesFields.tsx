import EditLocationAltRoundedIcon from "@mui/icons-material/EditLocationAltRounded";
import LuggageRoundedIcon from "@mui/icons-material/LuggageRounded";
import NoLuggageRoundedIcon from "@mui/icons-material/NoLuggageRounded";
import PetsRoundedIcon from "@mui/icons-material/PetsRounded";
import SmokeFreeRoundedIcon from "@mui/icons-material/SmokeFreeRounded";
import SmokingRoomsRoundedIcon from "@mui/icons-material/SmokingRoomsRounded";
import { Box, Chip, Stack, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import type { RidePreferencesValue } from "./RidePreferenceChips";

export interface RidePreferencesFieldsProps {
  value: RidePreferencesValue;
  onChange: (next: RidePreferencesValue) => void;
}

const LUGGAGE_OPTIONS = [
  { value: "None", key: "ads.preferences.luggageNone", isNone: true },
  { value: "Small", key: "ads.preferences.luggageSmall", isNone: false },
  { value: "Medium", key: "ads.preferences.luggageMedium", isNone: false },
  { value: "Large", key: "ads.preferences.luggageLarge", isNone: false },
] as const;

const RidePreferencesFields = ({ value, onChange }: RidePreferencesFieldsProps) => {
  const { t } = useTranslation();

  const toggleLuggage = (option: NonNullable<RidePreferencesValue["luggageSize"]>) => {
    onChange({
      ...value,
      luggageSize: value.luggageSize === option ? null : option,
    });
  };

  const toggleBoolean = (
    field: "petsAllowed" | "smokingAllowed" | "flexiblePickup",
    targetValue: boolean
  ) => {
    onChange({
      ...value,
      [field]: value[field] === targetValue ? null : targetValue,
    });
  };

  return (
    <Box sx={{ mt: 2 }}>
      <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 1 }}>
        {t("ads.preferences.sectionTitle")}
      </Typography>

      <Stack spacing={1.5}>
        <Box>
          <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 0.5 }}>
            {t("ads.preferences.luggageLabel")}
          </Typography>
          <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
            {LUGGAGE_OPTIONS.map((opt) => {
              const selected = value.luggageSize === opt.value;
              return (
                <Chip
                  key={opt.value}
                  clickable
                  size="small"
                  aria-pressed={selected}
                  color={selected ? "primary" : "default"}
                  variant={selected ? "filled" : "outlined"}
                  icon={
                    opt.isNone ? (
                      <NoLuggageRoundedIcon fontSize="small" />
                    ) : (
                      <LuggageRoundedIcon fontSize="small" />
                    )
                  }
                  label={t(opt.key)}
                  onClick={() => toggleLuggage(opt.value)}
                />
              );
            })}
          </Stack>
        </Box>

        <Box>
          <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 0.5 }}>
            {t("ads.preferences.petsLabel")}
          </Typography>
          <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
            <Chip
              clickable
              size="small"
              aria-pressed={value.petsAllowed === true}
              color={value.petsAllowed === true ? "success" : "default"}
              variant={value.petsAllowed === true ? "filled" : "outlined"}
              icon={<PetsRoundedIcon fontSize="small" />}
              label={t("ads.preferences.petsAllowed")}
              onClick={() => toggleBoolean("petsAllowed", true)}
            />
            <Chip
              clickable
              size="small"
              aria-pressed={value.petsAllowed === false}
              color={value.petsAllowed === false ? "primary" : "default"}
              variant={value.petsAllowed === false ? "filled" : "outlined"}
              icon={<PetsRoundedIcon fontSize="small" />}
              label={t("ads.preferences.petsNotAllowed")}
              onClick={() => toggleBoolean("petsAllowed", false)}
            />
          </Stack>
        </Box>

        <Box>
          <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 0.5 }}>
            {t("ads.preferences.smokingLabel")}
          </Typography>
          <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
            <Chip
              clickable
              size="small"
              aria-pressed={value.smokingAllowed === false}
              color={value.smokingAllowed === false ? "success" : "default"}
              variant={value.smokingAllowed === false ? "filled" : "outlined"}
              icon={<SmokeFreeRoundedIcon fontSize="small" />}
              label={t("ads.preferences.smokingNotAllowed")}
              onClick={() => toggleBoolean("smokingAllowed", false)}
            />
            <Chip
              clickable
              size="small"
              aria-pressed={value.smokingAllowed === true}
              color={value.smokingAllowed === true ? "primary" : "default"}
              variant={value.smokingAllowed === true ? "filled" : "outlined"}
              icon={<SmokingRoomsRoundedIcon fontSize="small" />}
              label={t("ads.preferences.smokingAllowed")}
              onClick={() => toggleBoolean("smokingAllowed", true)}
            />
          </Stack>
        </Box>

        <Box>
          <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 0.5 }}>
            {t("ads.preferences.pickupLabel")}
          </Typography>
          <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
            <Chip
              clickable
              size="small"
              aria-pressed={value.flexiblePickup === true}
              color={value.flexiblePickup === true ? "info" : "default"}
              variant={value.flexiblePickup === true ? "filled" : "outlined"}
              icon={<EditLocationAltRoundedIcon fontSize="small" />}
              label={t("ads.preferences.flexiblePickup")}
              onClick={() => toggleBoolean("flexiblePickup", true)}
            />
            <Chip
              clickable
              size="small"
              aria-pressed={value.flexiblePickup === false}
              color={value.flexiblePickup === false ? "primary" : "default"}
              variant={value.flexiblePickup === false ? "filled" : "outlined"}
              icon={<EditLocationAltRoundedIcon fontSize="small" />}
              label={t("ads.preferences.fixedPickup")}
              onClick={() => toggleBoolean("flexiblePickup", false)}
            />
          </Stack>
        </Box>
      </Stack>
    </Box>
  );
};

export default RidePreferencesFields;
