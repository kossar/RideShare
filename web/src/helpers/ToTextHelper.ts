import { format } from "date-fns";
import { enUS } from "date-fns/locale/en-US";
import { et } from "date-fns/locale/et";
import i18n, { normalizeLanguage, SupportedLanguage } from "../i18n";
import type { LocationDraft, VehicleDraft } from "../types/adWizardTypes";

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
    if (lang === "en") {
      return format(new Date(date), "MMM d, yyyy HH:mm", { locale: enUS });
    }
    return format(new Date(date), "dd.MM.yyyy HH:mm", { locale: et });
  };

  static dateOnlyToText = (
    date: Date | string | null | undefined,
    language?: SupportedLanguage
  ): string => {
    if (!date) {
      return "";
    }
    const lang = language ?? normalizeLanguage(i18n.language);
    if (lang === "en") {
      return format(new Date(date), "MMM d, yyyy", { locale: enUS });
    }
    return format(new Date(date), "dd.MM.yyyy", { locale: et });
  };
}
