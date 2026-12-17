import type { Locale } from "date-fns";
import { enUS } from "date-fns/locale/en-US";
import { et } from "date-fns/locale/et";
import { ru } from "date-fns/locale/ru";
import { uk } from "date-fns/locale/uk";
import i18n, { normalizeLanguage, SupportedLanguage } from "../i18n";

export function getDateFnsLocale(language?: SupportedLanguage | string): Locale {
  const lang = normalizeLanguage(language ?? i18n.language);
  switch (lang) {
    case "en":
      return enUS;
    case "uk":
      return uk;
    case "ru":
      return ru;
    default:
      return et;
  }
}
