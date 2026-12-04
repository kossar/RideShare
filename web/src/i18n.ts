import i18n from "i18next";
import { initReactI18next } from "react-i18next";
import en from "./locales/en.json";
import et from "./locales/et.json";

export const LANGUAGE_STORAGE_KEY = "rideshare.lang";
export const SUPPORTED_LANGUAGES = ["et", "en"] as const;
export type SupportedLanguage = (typeof SUPPORTED_LANGUAGES)[number];

export function normalizeLanguage(value?: string | null): SupportedLanguage {
  if (!value) return "et";
  const lower = value.toLowerCase();
  if (lower.startsWith("en")) return "en";
  return "et";
}

export function loadStoredLanguage(): SupportedLanguage {
  try {
    if (typeof window !== "undefined" && window.localStorage) {
      const stored = window.localStorage.getItem(LANGUAGE_STORAGE_KEY);
      if (stored) {
        return normalizeLanguage(stored);
      }
    }
  } catch {
    // Ignore storage access errors in restricted environments
  }
  return "et";
}

export function saveStoredLanguage(lang: SupportedLanguage): void {
  try {
    if (typeof window !== "undefined" && window.localStorage) {
      window.localStorage.setItem(LANGUAGE_STORAGE_KEY, lang);
    }
  } catch {
    // Ignore storage access errors in restricted environments
  }
}

export async function setAppLanguage(lang: SupportedLanguage): Promise<void> {
  saveStoredLanguage(lang);
  await i18n.changeLanguage(lang);
}

const initialLanguage = loadStoredLanguage();

if (!i18n.isInitialized) {
  void i18n.use(initReactI18next).init({
    resources: {
      et: { translation: et },
      en: { translation: en },
    },
    lng: initialLanguage,
    fallbackLng: "et",
    interpolation: {
      escapeValue: false,
    },
  });
}

if (typeof document !== "undefined") {
  document.documentElement.lang = normalizeLanguage(i18n.language);
}

i18n.on("languageChanged", (lng) => {
  if (typeof document !== "undefined") {
    document.documentElement.lang = normalizeLanguage(lng);
  }
});

export default i18n;
