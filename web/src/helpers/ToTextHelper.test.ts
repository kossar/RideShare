import { ToTextHelper } from "./ToTextHelper";

describe("ToTextHelper", () => {
  it("formats location without rendering literal undefined for optional fields", () => {
    const text = ToTextHelper.locationToText({
      country: "Estonia",
      province: undefined,
      city: "Tallinn",
      address: "Narva mnt 1",
      description: undefined,
    });
    expect(text).toBe("Narva mnt 1, Tallinn, Estonia");
    expect(text).not.toContain("undefined");
  });

  it("formats vehicle without rendering literal undefined for optional fields", () => {
    const text = ToTextHelper.vehicleToText({
      number: "123ABC",
      make: "Audi",
      model: undefined,
    });
    expect(text).toBe("123ABC Audi");
    expect(text).not.toContain("undefined");
  });

  it("formats date using 24-hour HH:mm minutes (not MM month)", () => {
    const date = new Date(2026, 2, 5, 14, 7); // March 5, 2026 14:07 local time
    expect(ToTextHelper.dateToText(date)).toBe("05.03.2026 14:07");
    expect(ToTextHelper.dateToText(undefined)).toBe("");
  });
});
