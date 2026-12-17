import type { TFunction } from "i18next";
import { normalizeLanguage } from "../i18n";

export const MAX_BIO_LENGTH = 300;
export const MAX_SPOKEN_LANGUAGES = 10;

export const CHATTINESS_OPTIONS = ["Quiet", "Moderate", "Chatty"] as const;
export type ChattinessOption = (typeof CHATTINESS_OPTIONS)[number];

export const MUSIC_PREFERENCE_OPTIONS = ["NoMusic", "DriversChoice", "OpenToRequests"] as const;
export type MusicPreferenceOption = (typeof MUSIC_PREFERENCE_OPTIONS)[number];

export const COMMON_SPOKEN_LANGUAGES = [
  "et",
  "en",
  "ru",
  "fi",
  "lv",
  "lt",
  "de",
  "sv",
  "uk",
  "pl",
  "fr",
  "es",
  "it",
  "nl",
  "da",
  "nb",
  "pt",
  "tr",
  "ar",
  "zh",
  "ja",
  "ko",
  "hi",
] as const;

export function getTravelerLanguageOptions(selectedCodes?: readonly string[] | null): string[] {
  const seen = new Set<string>();
  const options: string[] = [];

  for (const code of COMMON_SPOKEN_LANGUAGES) {
    if (!seen.has(code)) {
      seen.add(code);
      options.push(code);
    }
  }

  for (const raw of selectedCodes ?? []) {
    const normalized = raw.trim().toLowerCase();
    if (normalized && !seen.has(normalized)) {
      seen.add(normalized);
      options.push(normalized);
    }
  }

  return options;
}

function getLocalizedLanguageDisplayName(code: string, uiLang: string): string | null {
  const normalized = code.trim().toLowerCase();
  if (!normalized || typeof Intl === "undefined" || typeof Intl.DisplayNames !== "function") {
    return null;
  }

  try {
    const displayLocale = normalizeLanguage(uiLang);
    const displayNames = new Intl.DisplayNames([displayLocale], { type: "language" });
    const resolved = displayNames.of(normalized);
    if (!resolved || resolved.toLowerCase() === normalized) {
      return null;
    }
    return resolved.charAt(0).toUpperCase() + resolved.slice(1);
  } catch {
    return null;
  }
}

export function formatSpokenLanguageOptionLabel(code: string, uiLang: string): string {
  const upper = code.trim().toUpperCase();
  const displayName = getLocalizedLanguageDisplayName(code, uiLang);
  return displayName ? `${displayName} (${upper})` : upper;
}

export function formatSpokenLanguageChipLabel(code: string, uiLang: string): string {
  const displayName = getLocalizedLanguageDisplayName(code, uiLang);
  return displayName ?? code.trim().toUpperCase();
}

export function getChattinessLabel(value: string, t: TFunction): string {
  switch (value.toLowerCase()) {
    case "quiet":
      return t("profile.traveler.chattiness.Quiet");
    case "moderate":
      return t("profile.traveler.chattiness.Moderate");
    case "chatty":
      return t("profile.traveler.chattiness.Chatty");
    default:
      return value;
  }
}

export function getMusicPreferenceLabel(value: string, t: TFunction): string {
  switch (value.toLowerCase()) {
    case "nomusic":
      return t("profile.traveler.music.NoMusic");
    case "driverschoice":
      return t("profile.traveler.music.DriversChoice");
    case "opentorequests":
      return t("profile.traveler.music.OpenToRequests");
    default:
      return value;
  }
}
