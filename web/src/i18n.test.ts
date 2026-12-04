import { afterEach, describe, expect, it } from "vitest";
import en from "./locales/en.json";
import et from "./locales/et.json";
import i18n, {
  LANGUAGE_STORAGE_KEY,
  loadStoredLanguage,
  normalizeLanguage,
  setAppLanguage,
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

  it("has identical translation keys between et.json and en.json", () => {
    const etFlat = flattenKeys(et);
    const enFlat = flattenKeys(en);

    const etKeys = Object.keys(etFlat).sort();
    const enKeys = Object.keys(enFlat).sort();

    expect(enKeys).toEqual(etKeys);
  });

  it("has non-empty translations and matching interpolation placeholders for every key", () => {
    const etFlat = flattenKeys(et);
    const enFlat = flattenKeys(en);

    for (const key of Object.keys(etFlat)) {
      expect(etFlat[key].trim().length, `Empty et translation for ${key}`).toBeGreaterThan(0);
      expect(enFlat[key].trim().length, `Empty en translation for ${key}`).toBeGreaterThan(0);
      expect(extractPlaceholders(enFlat[key]), `Placeholder mismatch for ${key}`).toEqual(
        extractPlaceholders(etFlat[key])
      );
    }
  });

  it("normalizes language codes and persists selection in localStorage", async () => {
    expect(normalizeLanguage(null)).toBe("et");
    expect(normalizeLanguage("et-EE")).toBe("et");
    expect(normalizeLanguage("en-US")).toBe("en");
    expect(normalizeLanguage("de")).toBe("et");

    await setAppLanguage("en");
    expect(i18n.language).toBe("en");
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe("en");
    expect(document.documentElement.lang).toBe("en");
    expect(loadStoredLanguage()).toBe("en");

    await setAppLanguage("et");
    expect(i18n.language).toBe("et");
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe("et");
    expect(document.documentElement.lang).toBe("et");
    expect(loadStoredLanguage()).toBe("et");
  });

  it("formats dates according to the active language", async () => {
    const sampleDate = new Date(2026, 4, 15, 9, 30);

    await setAppLanguage("et");
    expect(ToTextHelper.dateToText(sampleDate)).toBe("15.05.2026 09:30");

    await setAppLanguage("en");
    expect(ToTextHelper.dateToText(sampleDate)).toBe("May 15, 2026 09:30");
  });

  it("localizes Zod validation messages dynamically", async () => {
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
  });
});
