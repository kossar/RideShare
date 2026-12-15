import ChatBubbleOutlineRoundedIcon from "@mui/icons-material/ChatBubbleOutlineRounded";
import MusicNoteRoundedIcon from "@mui/icons-material/MusicNoteRounded";
import MusicOffRoundedIcon from "@mui/icons-material/MusicOffRounded";
import TranslateRoundedIcon from "@mui/icons-material/TranslateRounded";
import { Chip, Stack } from "@mui/material";
import { useTranslation } from "react-i18next";
import {
  formatSpokenLanguageChipLabel,
  getChattinessLabel,
  getMusicPreferenceLabel,
} from "../../helpers/travelerProfileHelpers";
import { normalizeLanguage } from "../../i18n";

export interface TravelerVibeValue {
  chattiness?: string | null;
  musicPreference?: string | null;
  spokenLanguages?: readonly string[] | null;
}

export function hasTravelerVibe(value?: TravelerVibeValue | null): boolean {
  if (!value) {
    return false;
  }

  return Boolean(
    value.chattiness?.trim() ||
    value.musicPreference?.trim() ||
    (value.spokenLanguages && value.spokenLanguages.length > 0)
  );
}

export interface TravelerVibeChipsProps extends TravelerVibeValue {
  size?: "small" | "medium";
  maxLanguages?: number;
}

const TravelerVibeChips = ({
  chattiness,
  musicPreference,
  spokenLanguages,
  size = "small",
  maxLanguages,
}: TravelerVibeChipsProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);

  const normalizedChattiness = chattiness?.trim() || null;
  const normalizedMusic = musicPreference?.trim() || null;
  const normalizedLanguages = (spokenLanguages ?? [])
    .map((code) => code.trim().toLowerCase())
    .filter(Boolean);

  if (!normalizedChattiness && !normalizedMusic && normalizedLanguages.length === 0) {
    return null;
  }

  const visibleLanguages =
    typeof maxLanguages === "number" && maxLanguages > 0
      ? normalizedLanguages.slice(0, maxLanguages)
      : normalizedLanguages;
  const hiddenLanguagesCount = normalizedLanguages.length - visibleLanguages.length;

  return (
    <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap>
      {normalizedChattiness ? (
        <Chip
          size={size}
          variant="outlined"
          icon={<ChatBubbleOutlineRoundedIcon fontSize="small" />}
          label={getChattinessLabel(normalizedChattiness, t)}
        />
      ) : null}

      {normalizedMusic ? (
        <Chip
          size={size}
          variant="outlined"
          icon={
            normalizedMusic.toLowerCase() === "nomusic" ? (
              <MusicOffRoundedIcon fontSize="small" />
            ) : (
              <MusicNoteRoundedIcon fontSize="small" />
            )
          }
          label={getMusicPreferenceLabel(normalizedMusic, t)}
        />
      ) : null}

      {visibleLanguages.map((code) => (
        <Chip
          key={code}
          size={size}
          variant="outlined"
          color="primary"
          icon={<TranslateRoundedIcon fontSize="small" />}
          label={formatSpokenLanguageChipLabel(code, lang)}
        />
      ))}

      {hiddenLanguagesCount > 0 ? (
        <Chip size={size} variant="outlined" label={`+${hiddenLanguagesCount}`} />
      ) : null}
    </Stack>
  );
};

export default TravelerVibeChips;
