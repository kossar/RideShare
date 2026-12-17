import { afterEach, describe, expect, it } from "vitest";
import en from "./locales/en.json";
import et from "./locales/et.json";
import ru from "./locales/ru.json";
import uk from "./locales/uk.json";
import i18n, {
  LANGUAGE_STORAGE_KEY,
  loadStoredLanguage,
  normalizeBackendLocale,
  normalizeLanguage,
  setAppLanguage,
  toBackendLocale,
} from "./i18n";
import { ToTextHelper } from "./helpers/ToTextHelper";
import { createLoginSchema } from "./validation/schemas";

function flattenKeys(obj: Record<string, unknown>, prefix = ""): Record<string, string> {
  const result: Record<string, string> = {};
  for (const [key, value] of Object.entries(obj)) {
    const fullKey = prefix ? `${prefix}.${key}` : key;
    if (value && typeof value === "object" && !Array.isArray(value)) {
      Object.assign(result, flattenKeys(value as Record<string, unknown>, fullKey));
    } else {
      result[fullKey] = String(value ?? "");
    }
  }
  return result;
}

function extractPlaceholders(text: string): string[] {
  const matches = text.match(/\{\{[^}]+\}\}/g) ?? [];
  return [...matches].sort();
}

describe("i18n locale parity and configuration", () => {
  afterEach(async () => {
    window.localStorage.removeItem(LANGUAGE_STORAGE_KEY);
    await setAppLanguage("et");
  });

  it("has identical translation keys across et, en, uk, and ru", () => {
    const etFlat = flattenKeys(et);
    const enFlat = flattenKeys(en);
    const ukFlat = flattenKeys(uk);
    const ruFlat = flattenKeys(ru);

    const etKeys = Object.keys(etFlat).sort();
    const enKeys = Object.keys(enFlat).sort();
    const ukKeys = Object.keys(ukFlat).sort();
    const ruKeys = Object.keys(ruFlat).sort();

    expect(enKeys).toEqual(etKeys);
    expect(ukKeys).toEqual(etKeys);
    expect(ruKeys).toEqual(etKeys);
  });

  it("has non-empty translations and matching interpolation placeholders for every key across all locales", () => {
    const locales = {
      et: flattenKeys(et),
      en: flattenKeys(en),
      uk: flattenKeys(uk),
      ru: flattenKeys(ru),
    };

    for (const key of Object.keys(locales.et)) {
      const expectedPlaceholders = extractPlaceholders(locales.et[key]);
      for (const [lang, flat] of Object.entries(locales)) {
        expect(flat[key].trim().length, `Empty ${lang} translation for ${key}`).toBeGreaterThan(0);
        expect(
          extractPlaceholders(flat[key]),
          `Placeholder mismatch in ${lang} for ${key}`
        ).toEqual(expectedPlaceholders);
      }
    }
  });

  it("normalizes language codes and persists selection in localStorage", async () => {
    expect(normalizeLanguage(null)).toBe("et");
    expect(normalizeLanguage("et-EE")).toBe("et");
    expect(normalizeLanguage("en-US")).toBe("en");
    expect(normalizeLanguage("uk")).toBe("uk");
    expect(normalizeLanguage("uk-UA")).toBe("uk");
    expect(normalizeLanguage("ru")).toBe("ru");
    expect(normalizeLanguage("ru-RU")).toBe("ru");
    expect(normalizeLanguage("de")).toBe("et");

    expect(toBackendLocale("et")).toBe("et");
    expect(toBackendLocale("en")).toBe("en-GB");
    expect(toBackendLocale("uk")).toBe("uk");
    expect(toBackendLocale("ru")).toBe("ru");

    expect(normalizeBackendLocale("et-EE")).toBe("et");
    expect(normalizeBackendLocale("en-US")).toBe("en-GB");
    expect(normalizeBackendLocale("uk-UA")).toBe("uk");
    expect(normalizeBackendLocale("ru_RU")).toBe("ru");
    expect(normalizeBackendLocale("de")).toBe("");

    for (const lang of ["en", "uk", "ru", "et"] as const) {
      await setAppLanguage(lang);
      expect(i18n.language).toBe(lang);
      expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe(lang);
      expect(document.documentElement.lang).toBe(lang);
      expect(loadStoredLanguage()).toBe(lang);
    }
  });

  it("formats dates according to the active language", async () => {
    const sampleDate = new Date(2026, 4, 15, 9, 30);

    await setAppLanguage("et");
    expect(ToTextHelper.dateToText(sampleDate)).toBe("15.05.2026 09:30");

    await setAppLanguage("en");
    expect(ToTextHelper.dateToText(sampleDate)).toBe("May 15, 2026 09:30");

    await setAppLanguage("uk");
    expect(ToTextHelper.dateToText(sampleDate)).toBe("15.05.2026 09:30");

    await setAppLanguage("ru");
    expect(ToTextHelper.dateToText(sampleDate)).toBe("15.05.2026 09:30");
  });

  it("localizes Zod validation messages dynamically across all locales", async () => {
    await setAppLanguage("et");
    const etResult = createLoginSchema().safeParse({ email: "", password: "" });
    expect(etResult.success).toBe(false);
    if (!etResult.success) {
      expect(etResult.error.flatten().fieldErrors.email?.[0]).toBe("E-mail on kohustuslik");
    }

    await setAppLanguage("en");
    const enResult = createLoginSchema().safeParse({ email: "", password: "" });
    expect(enResult.success).toBe(false);
    if (!enResult.success) {
      expect(enResult.error.flatten().fieldErrors.email?.[0]).toBe("Email is required");
    }

    await setAppLanguage("uk");
    const ukResult = createLoginSchema().safeParse({ email: "", password: "" });
    expect(ukResult.success).toBe(false);
    if (!ukResult.success) {
      expect(ukResult.error.flatten().fieldErrors.email?.[0]).toBe("Ел. пошта обов'язкова");
    }

    await setAppLanguage("ru");
    const ruResult = createLoginSchema().safeParse({ email: "", password: "" });
    expect(ruResult.success).toBe(false);
    if (!ruResult.success) {
      expect(ruResult.error.flatten().fieldErrors.email?.[0]).toBe("Эл. почта обязательна");
    }
  });
});
