import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import i18n from "../../i18n";
import { NotificationService } from "../../services/NotificationService";
import NotificationPreferencesSection from "./NotificationPreferencesSection";

describe("NotificationPreferencesSection", () => {
  afterEach(async () => {
    vi.restoreAllMocks();
    await i18n.changeLanguage("et");
  });

  it("loads preferences, toggles channels, and saves updated preferences", async () => {
    const user = userEvent.setup();

    vi.spyOn(NotificationService, "getPreferences").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        preferences: [
          {
            type: "OfferReceived",
            emailEnabled: true,
            pushEnabled: true,
            inAppEnabled: true,
          },
          {
            type: "ChatMessageReceived",
            emailEnabled: false,
            pushEnabled: true,
            inAppEnabled: true,
          },
        ],
        departureReminderMinutes: [1440, 60],
      },
    });

    const updateSpy = vi.spyOn(NotificationService, "updatePreferences").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        preferences: [
          {
            type: "OfferReceived",
            emailEnabled: false,
            pushEnabled: true,
            inAppEnabled: true,
          },
          {
            type: "ChatMessageReceived",
            emailEnabled: false,
            pushEnabled: true,
            inAppEnabled: false,
          },
        ],
        departureReminderMinutes: [1440, 60],
      },
    });

    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <NotificationPreferencesSection />
      </AppContextProvider>
    );

    expect(await screen.findByText(/Saabunud sõidupakkumised/i)).toBeInTheDocument();
    expect(screen.getByText(/Vestlussõnumid/i)).toBeInTheDocument();

    const saveBtn = screen.getByRole("button", { name: /Salvesta eelistused/i });
    expect(saveBtn).toBeDisabled();

    const offerEmailSwitch = screen.getByRole("switch", {
      name: /E-mail teavitused: Saabunud sõidupakkumised/i,
    });
    const chatInAppSwitch = screen.getByRole("switch", {
      name: /Rakenduses teavitused: Vestlussõnumid/i,
    });

    expect(offerEmailSwitch).toBeChecked();
    expect(chatInAppSwitch).toBeChecked();

    await user.click(offerEmailSwitch);
    await user.click(chatInAppSwitch);

    expect(offerEmailSwitch).not.toBeChecked();
    expect(chatInAppSwitch).not.toBeChecked();
    expect(saveBtn).toBeEnabled();

    await user.click(saveBtn);

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        {
          preferences: [
            {
              type: "OfferReceived",
              emailEnabled: false,
              pushEnabled: true,
              inAppEnabled: true,
            },
            {
              type: "ChatMessageReceived",
              emailEnabled: false,
              pushEnabled: true,
              inAppEnabled: false,
            },
          ],
        },
        "jwt-123"
      );
    });

    expect(await screen.findByText(/Teavituste eelistused on salvestatud/i)).toBeInTheDocument();
    expect(saveBtn).toBeDisabled();
  });

  it("shows error state with retry on load failure and renders English translations", async () => {
    const user = userEvent.setup();
    await i18n.changeLanguage("en");

    vi.spyOn(NotificationService, "getPreferences")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Preferences load error"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          preferences: [
            {
              type: "AlertMatched",
              emailEnabled: true,
              pushEnabled: false,
              inAppEnabled: true,
            },
          ],
          departureReminderMinutes: [1440, 60],
        },
      });

    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <NotificationPreferencesSection />
      </AppContextProvider>
    );

    expect(await screen.findByText("Preferences load error")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Try again/i }));

    expect(await screen.findByText("Saved route alerts")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Save preferences/i })).toBeDisabled();
  });

  it("allows adding preset and custom pre-departure reminder lead times and saving them", async () => {
    const user = userEvent.setup();
    await i18n.changeLanguage("en");

    vi.spyOn(NotificationService, "getPreferences").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        preferences: [
          {
            type: "DepartureReminder",
            emailEnabled: true,
            pushEnabled: true,
            inAppEnabled: true,
          },
        ],
        departureReminderMinutes: [1440, 60],
      },
    });

    const updateSpy = vi.spyOn(NotificationService, "updatePreferences").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        preferences: [
          {
            type: "DepartureReminder",
            emailEnabled: true,
            pushEnabled: true,
            inAppEnabled: true,
          },
        ],
        departureReminderMinutes: [1440, 120, 60, 15],
      },
    });

    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <NotificationPreferencesSection />
      </AppContextProvider>
    );

    expect(await screen.findByText("Pre-departure reminders")).toBeInTheDocument();
    expect(screen.getByText("Pre-departure reminder schedule")).toBeInTheDocument();

    // Add 15 min preset chip (2 chips exist: active list + preset list; preset chip isn't active yet)
    await user.click(screen.getByRole("button", { name: "15 minutes before" }));

    // Add custom 2 hours reminder via form
    await user.click(screen.getByRole("button", { name: /Add reminder/i }));

    const saveBtn = screen.getByRole("button", { name: /Save preferences/i });
    expect(saveBtn).toBeEnabled();
    await user.click(saveBtn);

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        {
          preferences: [
            {
              type: "DepartureReminder",
              emailEnabled: true,
              pushEnabled: true,
              inAppEnabled: true,
            },
          ],
          departureReminderMinutes: [1440, 120, 60, 15],
        },
        "jwt-123"
      );
    });
  });
});
