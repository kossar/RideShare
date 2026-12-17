import { format } from "date-fns";
import i18n, { normalizeLanguage, SupportedLanguage } from "../i18n";
import type { LocationDraft, VehicleDraft } from "../types/adWizardTypes";
import { getDateFnsLocale } from "./dateLocale";

export class ToTextHelper {
  static locationToText = (location: LocationDraft): string => {
    return [location.address, location.city, location.province, location.country]
      .filter((part): part is string => Boolean(part && part.trim()))
      .join(", ");
  };

  static vehicleToText = (vehicle: VehicleDraft): string => {
    return [vehicle.number, vehicle.color, vehicle.make, vehicle.model]
      .filter((part): part is string => Boolean(part && part.trim()))
      .join(" ");
  };

  static dateToText = (
    date: Date | string | null | undefined,
    language?: SupportedLanguage
  ): string => {
    if (!date) {
      return "";
    }
    const lang = language ?? normalizeLanguage(i18n.language);
    const locale = getDateFnsLocale(lang);
    if (lang === "en") {
      return format(new Date(date), "MMM d, yyyy HH:mm", { locale });
    }
    return format(new Date(date), "dd.MM.yyyy HH:mm", { locale });
  };

  static dateOnlyToText = (
    date: Date | string | null | undefined,
    language?: SupportedLanguage
  ): string => {
    if (!date) {
      return "";
    }
    const lang = language ?? normalizeLanguage(i18n.language);
    const locale = getDateFnsLocale(lang);
    if (lang === "en") {
      return format(new Date(date), "MMM d, yyyy", { locale });
    }
    return format(new Date(date), "dd.MM.yyyy", { locale });
  };
}
