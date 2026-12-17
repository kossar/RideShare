import i18n from "i18next";
import { initReactI18next } from "react-i18next";
import en from "./locales/en.json";
import et from "./locales/et.json";
import ru from "./locales/ru.json";
import uk from "./locales/uk.json";

export const LANGUAGE_STORAGE_KEY = "rideshare.lang";
export const SUPPORTED_LANGUAGES = ["et", "en", "uk", "ru"] as const;
export type SupportedLanguage = (typeof SUPPORTED_LANGUAGES)[number];

export type BackendLocale = "et" | "en-GB" | "uk" | "ru";

export const BACKEND_LOCALE_OPTIONS: ReadonlyArray<{
  value: BackendLocale;
  lang: SupportedLanguage;
  label: string;
}> = [
  { value: "et", lang: "et", label: "Eesti" },
  { value: "en-GB", lang: "en", label: "English" },
  { value: "uk", lang: "uk", label: "Українська" },
  { value: "ru", lang: "ru", label: "Русский" },
];

export function normalizeLanguage(value?: string | null): SupportedLanguage {
  if (!value) return "et";
  const lower = value.trim().toLowerCase().replace(/_/g, "-");
  if (lower === "en" || lower.startsWith("en-")) return "en";
  if (lower === "uk" || lower.startsWith("uk-")) return "uk";
  if (lower === "ru" || lower.startsWith("ru-")) return "ru";
  return "et";
}

export function toBackendLocale(lang: SupportedLanguage): BackendLocale {
  switch (lang) {
    case "en":
      return "en-GB";
    case "uk":
      return "uk";
    case "ru":
      return "ru";
    default:
      return "et";
  }
}

export function normalizeBackendLocale(value?: string | null): BackendLocale | "" {
  if (!value || !value.trim()) return "";
  const lower = value.trim().toLowerCase().replace(/_/g, "-");
  if (lower === "et" || lower.startsWith("et-")) return "et";
  if (lower === "en" || lower.startsWith("en-")) return "en-GB";
  if (lower === "uk" || lower.startsWith("uk-")) return "uk";
  if (lower === "ru" || lower.startsWith("ru-")) return "ru";
  return "";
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
      uk: { translation: uk },
      ru: { translation: ru },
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
