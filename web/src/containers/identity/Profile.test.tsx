import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { AxiosAdapter, AxiosError, AxiosHeaders } from "axios";
import { useCallback, useEffect, useRef, useState } from "react";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { EMPTY_AUTH } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { LANGUAGE_STORAGE_KEY, setAppLanguage } from "../../i18n";
import { AccountService } from "../../services/AccountService";
import { BaseService } from "../../services/BaseService";
import { NotificationService } from "../../services/NotificationService";
import { IAuth } from "../../types/IAuth";
import Profile from "./Profile";

describe("Profile page", () => {
  beforeEach(() => {
    vi.spyOn(AccountService, "getSessions").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 },
    });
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
        ],
        departureReminderMinutes: [1440, 60],
      },
    });
  });

  afterEach(async () => {
    vi.restoreAllMocks();
    window.localStorage.removeItem(LANGUAGE_STORAGE_KEY);
    await setAppLanguage("et");
  });

  it("loads profile, updates fields, and refreshes auth context", async () => {
    const user = userEvent.setup();
    const setState = vi.fn();

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });

    const updateSpy = vi.spyOn(AccountService, "updateProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari-Liis",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5559 9999",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState,
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    const firstNameInput = await screen.findByLabelText(/Eesnimi/i);
    expect(firstNameInput).toHaveValue("Mari");

    await user.clear(firstNameInput);
    await user.type(firstNameInput, "Mari-Liis");

    const phoneInput = screen.getByLabelText(/Telefon/i);
    await user.clear(phoneInput);
    await user.type(phoneInput, "+372 5559 9999");

    await user.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        {
          firstName: "Mari-Liis",
          lastName: "Tamm",
          email: "mari@rideshare.ee",
          phoneNumber: "+372 5559 9999",
          bio: null,
          chattiness: null,
          musicPreference: null,
          spokenLanguages: [],
        },
        "jwt-123"
      );
    });

    expect(setState).toHaveBeenCalledWith({
      token: "jwt-123",
      firstname: "Mari-Liis",
      lastname: "Tamm",
    });
    expect(await screen.findByText(/Profiili andmed on salvestatud/i)).toBeInTheDocument();
  });

  it("persists refreshed jwt and refreshToken when updating email without losing profile state", async () => {
    const user = userEvent.setup();
    const setStateSpy = vi.fn();

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const updateSpy = vi.spyOn(AccountService, "updateProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari-new@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: false,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
        jwtResponse: {
          token: "jwt-refreshed-email",
          refreshToken: "rt-refreshed-email",
          expiresAt: "2026-12-08T00:15:00Z",
          userId: "user-1",
          firstName: "Mari",
          lastName: "Tamm",
          roles: [],
        },
      },
    });
    const resendSpy = vi.spyOn(AccountService, "resendConfirmationEmail").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["Verification email sent."] },
    });

    const StatefulHarness = () => {
      const [auth, setAuth] = useState<IAuth>({
        token: "jwt-old",
        refreshToken: "rt-old",
        firstname: "Mari",
        lastname: "Tamm",
      });
      return (
        <MemoryRouter>
          <AppContextProvider
            value={{
              auth,
              setState: (next) => {
                setStateSpy(next);
                setAuth(next);
              },
            }}
          >
            <Profile />
          </AppContextProvider>
        </MemoryRouter>
      );
    };

    render(<StatefulHarness />);

    await screen.findByLabelText(/Eesnimi/i);
    expect(screen.queryByLabelText(/kinnita e-maili muutus/i)).not.toBeInTheDocument();
    const emailInput = screen.getByRole("textbox", { name: /^E-mail/i });
    await user.clear(emailInput);
    await user.type(emailInput, "mari-new@rideshare.ee");

    const currentPasswordInput = await screen.findByLabelText(/kinnita e-maili muutus/i);
    await user.type(currentPasswordInput, "Password1!");
    await user.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        {
          firstName: "Mari",
          lastName: "Tamm",
          email: "mari-new@rideshare.ee",
          currentPassword: "Password1!",
          phoneNumber: "+372 5551 2345",
          bio: null,
          chattiness: null,
          musicPreference: null,
          spokenLanguages: [],
        },
        "jwt-old"
      );
      expect(setStateSpy).toHaveBeenCalledWith({
        token: "jwt-refreshed-email",
        refreshToken: "rt-refreshed-email",
        firstname: "Mari",
        lastname: "Tamm",
      });
    });

    expect(await screen.findByText(/Profiili andmed on salvestatud/i)).toBeInTheDocument();

    // Follow-up action on the same page uses the refreshed JWT rather than the stale pre-change token
    const resendBtn = await screen.findByRole("button", { name: /Saada kinnituskiri uuesti/i });
    await user.click(resendBtn);
    await waitFor(() => {
      expect(resendSpy).toHaveBeenCalledWith("jwt-refreshed-email");
    });
  });

  it("requires current password before submitting an email change and surfaces backend rejection", async () => {
    const user = userEvent.setup();
    const setState = vi.fn();

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const updateSpy = vi.spyOn(AccountService, "updateProfile").mockResolvedValue({
      ok: false,
      statusCode: 400,
      errorCode: "invalid_credentials",
      messages: ["Incorrect current password."],
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState,
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByLabelText(/Eesnimi/i);
    const emailInput = screen.getByRole("textbox", { name: /^E-mail/i });
    await user.clear(emailInput);
    await user.type(emailInput, "mari-new@rideshare.ee");

    // Submitting without current password is blocked by client validation
    await user.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));
    expect(
      await screen.findByText(/Praegune parool on e-maili aadressi muutmiseks kohustuslik/i)
    ).toBeInTheDocument();
    expect(updateSpy).not.toHaveBeenCalled();

    // Entering an incorrect password submits and displays backend error without clearing auth
    const currentPasswordInput = screen.getByLabelText(/kinnita e-maili muutus/i);
    await user.type(currentPasswordInput, "WrongPassword1!");
    await user.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));

    expect(await screen.findByText(/Incorrect current password\./i)).toBeInTheDocument();
    expect(updateSpy).toHaveBeenCalledTimes(1);
    expect(setState).not.toHaveBeenCalled();
  });

  it("confirms account deletion and clears auth state", async () => {
    const user = userEvent.setup();
    const setState = vi.fn();

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const deleteSpy = vi.spyOn(AccountService, "deleteProfile").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState,
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByLabelText(/Eesnimi/i);
    await user.click(screen.getByRole("button", { name: /^Kustuta konto$/i }));
    await user.click(await screen.findByRole("button", { name: /Kustuta jäädavalt/i }));

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith("jwt-123");
      expect(setState).toHaveBeenCalledWith(EMPTY_AUTH);
    });
  });

  it("validates and changes password, keeps success banner visible after token refresh, and shows backend errors", async () => {
    const user = userEvent.setup();
    const setStateSpy = vi.fn();

    const getProfileSpy = vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const changePwdSpy = vi
      .spyOn(AccountService, "changePassword")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 400,
        messages: ["Incorrect password."],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          token: "jwt-refreshed-456",
          refreshToken: "rt-refreshed-456",
          expiresAt: "2026-12-08T00:15:00Z",
          userId: "user-1",
          firstName: "Mari",
          lastName: "Tamm",
          roles: [],
        },
      });

    const StatefulHarness = () => {
      const [auth, setAuth] = useState<IAuth>({
        token: "jwt-123",
        firstname: "Mari",
        lastname: "Tamm",
      });
      return (
        <MemoryRouter>
          <AppContextProvider
            value={{
              auth,
              setState: (next) => {
                setStateSpy(next);
                setAuth(next);
              },
            }}
          >
            <Profile />
          </AppContextProvider>
        </MemoryRouter>
      );
    };

    render(<StatefulHarness />);

    await screen.findByLabelText(/Eesnimi/i);
    await user.type(screen.getByLabelText(/Praegune parool/i), "WrongPassword1!");
    await user.type(screen.getByLabelText(/^Uus parool/i), "NewPassword2!");
    await user.type(screen.getByLabelText(/Korda uut parooli/i), "NewPassword2!");
    await user.click(screen.getByRole("button", { name: /Uuenda parooli/i }));

    expect(await screen.findByText(/Incorrect password\./i)).toBeInTheDocument();

    // Retry with valid password -> updates token WITHOUT unmounting ChangePasswordSection
    const currentInput = screen.getByLabelText(/Praegune parool/i);
    await user.clear(currentInput);
    await user.type(currentInput, "OldPassword1!");
    await user.click(screen.getByRole("button", { name: /Uuenda parooli/i }));

    await waitFor(() => {
      expect(changePwdSpy).toHaveBeenLastCalledWith(
        {
          currentPassword: "OldPassword1!",
          newPassword: "NewPassword2!",
          confirmNewPassword: "NewPassword2!",
        },
        "jwt-123"
      );
      expect(setStateSpy).toHaveBeenCalledWith({
        token: "jwt-refreshed-456",
        refreshToken: "rt-refreshed-456",
        firstname: "Mari",
        lastname: "Tamm",
      });
    });

    expect(await screen.findByText(/Parool on edukalt muudetud/i)).toBeInTheDocument();
    expect(getProfileSpy).toHaveBeenCalledTimes(1);
  });

  it("shows verified badge when emailConfirmed is true and hides resend banner", async () => {
    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/E-mail kinnitatud/i)).toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /Saada kinnituskiri uuesti/i })
    ).not.toBeInTheDocument();
  });

  it("resends verification email when unverified and shows rate-limit error on 429", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        emailConfirmed: false,
        createdAt: "2026-01-01T00:00:00Z",
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const resendSpy = vi
      .spyOn(AccountService, "resendConfirmationEmail")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { messages: ["Verification email sent."] },
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 429,
        messages: [],
      });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    const resendBtn = await screen.findByRole("button", { name: /Saada kinnituskiri uuesti/i });
    await user.click(resendBtn);

    await waitFor(() => {
      expect(resendSpy).toHaveBeenCalledWith("jwt-123");
    });
    expect(await screen.findByText(/Kinnituskiri saadetud/i)).toBeInTheDocument();

    await user.click(resendBtn);
    expect(await screen.findByText(/Liiga palju päringuid/i)).toBeInTheDocument();
  });

  it("switches to the Blocked users tab and displays blocked users", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const getBlocksSpy = vi.spyOn(AccountService, "getBlocks").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "blk-1",
            blockedUserId: "user-9",
            firstName: "Peeter",
            lastName: "Paju",
            createdAt: "2026-12-07T09:00:00Z",
            hasUpcomingAcceptedRide: false,
          },
        ],
        page: 1,
        pageSize: 20,
        totalCount: 1,
        totalPages: 1,
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByLabelText(/Eesnimi/i);
    await user.click(screen.getByRole("tab", { name: /Blokeeritud kasutajad/i }));

    await waitFor(() => {
      expect(getBlocksSpy).toHaveBeenCalledWith("jwt-123", 1, 20, expect.any(AbortSignal));
    });
    expect(await screen.findByText("Peeter Paju")).toBeInTheDocument();
  });

  it("downloads account data JSON export and handles rate-limit errors", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });

    const exportPayload = {
      exportedAt: "2026-12-08T00:00:00Z",
      profile: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        emailConfirmed: true,
        createdAt: "2026-01-01T00:00:00Z",
      },
      vehicles: [],
      locations: [],
      ads: { offers: [], needs: [] },
      bookings: [],
      reviews: [],
      notifications: [],
    };
    const exportSpy = vi
      .spyOn(AccountService, "exportData")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: exportPayload,
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 429,
        messages: [],
      });

    const originalCreateObjectURL = URL.createObjectURL;
    const originalRevokeObjectURL = URL.revokeObjectURL;
    const createObjectUrlSpy = vi.fn().mockReturnValue("blob:mock-export-url");
    const revokeObjectUrlSpy = vi.fn();
    Object.defineProperty(URL, "createObjectURL", {
      value: createObjectUrlSpy,
      configurable: true,
      writable: true,
    });
    Object.defineProperty(URL, "revokeObjectURL", {
      value: revokeObjectUrlSpy,
      configurable: true,
      writable: true,
    });
    const anchorClickSpy = vi
      .spyOn(HTMLAnchorElement.prototype, "click")
      .mockImplementation(() => undefined);

    try {
      render(
        <MemoryRouter>
          <AppContextProvider
            value={{
              auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
              setState: vi.fn(),
            }}
          >
            <Profile />
          </AppContextProvider>
        </MemoryRouter>
      );

      const exportBtn = await screen.findByRole("button", { name: /Laadi minu andmed alla/i });
      await user.click(exportBtn);

      await waitFor(() => {
        expect(exportSpy).toHaveBeenCalledWith("jwt-123");
      });
      expect(createObjectUrlSpy).toHaveBeenCalledTimes(1);
      expect(anchorClickSpy).toHaveBeenCalledTimes(1);
      expect(revokeObjectUrlSpy).toHaveBeenCalledWith("blob:mock-export-url");
      expect(await screen.findByText(/Sinu andmete eksport on alla laaditud/i)).toBeInTheDocument();

      await user.click(exportBtn);
      expect(await screen.findByText(/Liiga palju päringuid/i)).toBeInTheDocument();
    } finally {
      Object.defineProperty(URL, "createObjectURL", {
        value: originalCreateObjectURL,
        configurable: true,
        writable: true,
      });
      Object.defineProperty(URL, "revokeObjectURL", {
        value: originalRevokeObjectURL,
        configurable: true,
        writable: true,
      });
    }
  });

  it("renders active sessions section and allows logging out other devices", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    vi.spyOn(AccountService, "getSessions")
      .mockReset()
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              id: "sess-1",
              deviceName: "Chrome on Windows",
              createdAt: "2026-12-08T01:00:00Z",
              expiresAt: "2027-03-08T01:00:00Z",
              isCurrent: true,
            },
            {
              id: "sess-2",
              deviceName: "RideShare iOS",
              createdAt: "2026-12-07T01:00:00Z",
              expiresAt: "2027-03-07T01:00:00Z",
              isCurrent: false,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 2,
          totalPages: 1,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              id: "sess-1",
              deviceName: "Chrome on Windows",
              createdAt: "2026-12-08T01:00:00Z",
              expiresAt: "2027-03-08T01:00:00Z",
              isCurrent: true,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          totalPages: 1,
        },
      });
    const revokeOthersSpy = vi.spyOn(AccountService, "revokeOtherSessions").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("Chrome on Windows")).toBeInTheDocument();
    expect(screen.getByText("RideShare iOS")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Logi teistest seadmetest välja/i }));
    const confirmBtns = await screen.findAllByRole("button", {
      name: /Logi teistest seadmetest välja/i,
    });
    await user.click(confirmBtns[confirmBtns.length - 1]);

    await waitFor(() => {
      expect(revokeOthersSpy).toHaveBeenCalledWith("jwt-123");
    });
    expect(await screen.findByText(/Kõik teised seadmed on välja logitud/i)).toBeInTheDocument();
  });

  it("renders notification preferences section and saves toggled preferences", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const updatePrefsSpy = vi.spyOn(NotificationService, "updatePreferences").mockResolvedValue({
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
        ],
        departureReminderMinutes: [1440, 60],
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    const emailSwitch = await screen.findByRole("switch", {
      name: /E-mail teavitused: Saabunud sõidupakkumised/i,
    });
    await user.click(emailSwitch);
    await user.click(screen.getByRole("button", { name: /Salvesta eelistused/i }));

    await waitFor(() => {
      expect(updatePrefsSpy).toHaveBeenCalledWith(
        {
          preferences: [
            {
              type: "OfferReceived",
              emailEnabled: false,
              pushEnabled: true,
              inAppEnabled: true,
            },
          ],
        },
        "jwt-123"
      );
    });
    expect(await screen.findByText(/Teavituste eelistused on salvestatud/i)).toBeInTheDocument();
  });

  it("displays affected upcoming match count in Delete Account confirmation dialog", async () => {
    const user = userEvent.setup();

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 2,
        roles: [],
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByLabelText(/Eesnimi/i);
    await user.click(screen.getByRole("button", { name: /^Kustuta konto$/i }));

    expect(
      await screen.findByText(/Sul on 2 eelseisvat aktiivset sõidubroneeringut, mis tühistatakse/i)
    ).toBeInTheDocument();
  });

  it("preserves silently refreshed token and rotated refreshToken after 401 retry during profile update when jwtResponse is null", async () => {
    const user = userEvent.setup();
    const setStateSpy = vi.fn();

    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });

    axiosInstance.defaults.adapter = async (config) => {
      if (config.url?.includes("Account/Refresh")) {
        return {
          data: {
            token: "jwt-refreshed",
            refreshToken: "rt-rotated",
            expiresAt: "2026-12-14T18:00:00Z",
            userId: "user-1",
            firstName: "Mari",
            lastName: "Tamm",
            roles: [],
          },
          status: 200,
          statusText: "OK",
          headers: new AxiosHeaders(),
          config,
        };
      }

      const authHeader =
        typeof config.headers?.get === "function"
          ? config.headers.get("Authorization")
          : (config.headers as Record<string, unknown> | undefined)?.Authorization;

      if (config.url?.includes("Account/Profile") && config.method?.toLowerCase() === "put") {
        if (authHeader === "Bearer jwt-expired") {
          throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
            status: 401,
            statusText: "Unauthorized",
            headers: new AxiosHeaders(),
            config,
            data: {},
          });
        }
        expect(authHeader).toBe("Bearer jwt-refreshed");
        return {
          data: {
            id: "user-1",
            firstName: "Mari-Liis",
            lastName: "Tamm",
            email: "mari@rideshare.ee",
            phoneNumber: "+372 5551 2345",
            createdAt: "2026-01-01T00:00:00Z",
            emailConfirmed: true,
            reviewCount: 0,
            upcomingMatchCount: 0,
            roles: [],
            jwtResponse: null,
          },
          status: 200,
          statusText: "OK",
          headers: new AxiosHeaders(),
          config,
        };
      }

      throw new Error(`Unexpected request: ${config.method} ${config.url}`);
    };

    const StatefulHarness = () => {
      const [auth, setAuth] = useState<IAuth>({
        token: "jwt-expired",
        refreshToken: "rt-old",
        firstname: "Mari",
        lastname: "Tamm",
      });
      const authRef = useRef(auth);
      authRef.current = auth;

      const handleSetState = useCallback((next: IAuth) => {
        authRef.current = next;
        setStateSpy(next);
        setAuth(next);
      }, []);

      const getAuth = useCallback(() => authRef.current, []);

      useEffect(() => {
        BaseService.setTokenRefreshHandler(async () => {
          const currentAuth = authRef.current;
          if (!currentAuth.refreshToken) {
            return { status: "rejected" };
          }
          const result = await AccountService.refreshToken(currentAuth.refreshToken);
          if (result.ok && result.data?.token) {
            handleSetState({
              token: result.data.token,
              refreshToken: result.data.refreshToken ?? currentAuth.refreshToken,
              firstname: result.data.firstName ?? currentAuth.firstname,
              lastname: result.data.lastName ?? currentAuth.lastname,
            });
            return { status: "refreshed", token: result.data.token };
          }
          return { status: "rejected" };
        });
        return () => {
          BaseService.setTokenRefreshHandler(undefined);
        };
      }, [handleSetState]);

      return (
        <MemoryRouter>
          <AppContextProvider
            value={{
              auth,
              setState: handleSetState,
              getAuth,
            }}
          >
            <Profile />
            <div data-testid="ctx-token">{auth.token}</div>
            <div data-testid="ctx-refresh-token">{auth.refreshToken}</div>
          </AppContextProvider>
        </MemoryRouter>
      );
    };

    try {
      render(<StatefulHarness />);

      const firstNameInput = await screen.findByLabelText(/Eesnimi/i);
      await user.clear(firstNameInput);
      await user.type(firstNameInput, "Mari-Liis");
      await user.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));

      expect(await screen.findByText(/Profiili andmed on salvestatud/i)).toBeInTheDocument();
      expect(screen.getByTestId("ctx-token")).toHaveTextContent("jwt-refreshed");
      expect(screen.getByTestId("ctx-refresh-token")).toHaveTextContent("rt-rotated");
      expect(setStateSpy).toHaveBeenLastCalledWith({
        token: "jwt-refreshed",
        refreshToken: "rt-rotated",
        firstname: "Mari-Liis",
        lastname: "Tamm",
      });
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
      BaseService.setTokenRefreshHandler(undefined);
    }
  });

  it("displays an active cooldown warning banner with expiry timestamp and hides it when null or expired", async () => {
    const activeUntil = "2099-05-15T09:30:00Z";
    const expectedFormattedDate = ToTextHelper.dateToText(activeUntil, "et");

    const getProfileSpy = vi.spyOn(AccountService, "getProfile").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        noShowCooldownUntilUtc: activeUntil,
        roles: [],
      },
    });

    const { unmount } = render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(
      await screen.findByText(/Ajutine broneerimis- ja kuulutamispiirang/i)
    ).toBeInTheDocument();
    expect(
      screen.getByText(new RegExp(expectedFormattedDate.replace(/\./g, "\\.")))
    ).toBeInTheDocument();

    unmount();

    getProfileSpy.mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        noShowCooldownUntilUtc: "2020-01-01T00:00:00Z",
        roles: [],
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByLabelText(/Eesnimi/i);
    expect(
      screen.queryByText(/Ajutine broneerimis- ja kuulutamispiirang/i)
    ).not.toBeInTheDocument();
  });

  it("supports uploading and removing profile avatar with validation and initials fallback", async () => {
    const user = userEvent.setup({ applyAccept: false });

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        avatarUrl: null,
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const uploadSpy = vi.spyOn(AccountService, "uploadAvatar").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { avatarUrl: "/api/uploads/avatars/mari-1.webp" },
    });
    const deleteSpy = vi.spyOn(AccountService, "deleteAvatar").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Initials fallback is shown when avatarUrl is null and Remove button is hidden
    expect(await screen.findByText("MT")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Eemalda pilt/i })).not.toBeInTheDocument();

    const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement;
    expect(fileInput).not.toBeNull();

    // Reject invalid MIME type client-side without calling API
    const badMimeFile = new File(["not-image"], "notes.txt", { type: "text/plain" });
    await user.upload(fileInput, badMimeFile);
    expect(
      await screen.findByText(/Palun vali JPEG-, PNG- või WebP-vormingus pilt/i)
    ).toBeInTheDocument();
    expect(uploadSpy).not.toHaveBeenCalled();

    // Reject oversized (> 2 MB) file client-side
    const bigBytes = new Uint8Array(2 * 1024 * 1024 + 10);
    const bigFile = new File([bigBytes], "huge.jpg", { type: "image/jpeg" });
    await user.upload(fileInput, bigFile);
    expect(await screen.findByText(/Profiilipilt võib olla kuni 2 MB/i)).toBeInTheDocument();
    expect(uploadSpy).not.toHaveBeenCalled();

    // Valid image upload succeeds and displays avatar image + Remove button
    const validFile = new File([new Uint8Array([0xff, 0xd8, 0xff])], "avatar.jpg", {
      type: "image/jpeg",
    });
    await user.upload(fileInput, validFile);

    await waitFor(() => {
      expect(uploadSpy).toHaveBeenCalledWith(validFile, "jwt-123");
    });
    expect(await screen.findByText(/Profiilipilt on uuendatud/i)).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Mari Tamm" })).toHaveAttribute(
      "src",
      expect.stringContaining("/api/uploads/avatars/mari-1.webp")
    );

    // Removing avatar clears image back to initials fallback
    const removeBtn = await screen.findByRole("button", { name: /Eemalda pilt/i });
    await user.click(removeBtn);

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith("jwt-123");
    });
    expect(await screen.findByText(/Profiilipilt on eemaldatud/i)).toBeInTheDocument();
    expect(screen.getByText("MT")).toBeInTheDocument();
  });

  it("validates traveler bio max length of 300 characters client-side", async () => {
    const user = userEvent.setup();

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        bio: "Tallinn–Tartu sõitja",
        chattiness: "Moderate",
        musicPreference: "DriversChoice",
        spokenLanguages: ["et"],
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });
    const updateSpy = vi.spyOn(AccountService, "updateProfile");

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    const bioInput = await screen.findByLabelText(/Lühitutvustus/i);
    expect(bioInput).toHaveValue("Tallinn–Tartu sõitja");

    fireEvent.change(bioInput, { target: { value: "a".repeat(301) } });
    await user.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));

    expect(await screen.findByText(/Tutvustus ei tohi ületada 300 tähemärki/i)).toBeInTheDocument();
    expect(updateSpy).not.toHaveBeenCalled();
  }, 30_000);

  it("edits and saves traveler bio, chattiness, music preference, and spoken languages", async () => {
    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        bio: "Tallinn–Tartu sõitja",
        chattiness: "Moderate",
        musicPreference: "DriversChoice",
        spokenLanguages: ["et"],
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });

    const updateSpy = vi.spyOn(AccountService, "updateProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
        bio: "Armastan rahulikke sõite",
        chattiness: "Quiet",
        musicPreference: "OpenToRequests",
        spokenLanguages: ["et", "en"],
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        reviewCount: 0,
        upcomingMatchCount: 0,
        roles: [],
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    const bioInput = await screen.findByLabelText(/Lühitutvustus/i);
    fireEvent.change(bioInput, { target: { value: "Armastan rahulikke sõite" } });

    fireEvent.mouseDown(screen.getByLabelText(/Vestluseelistus/i));
    fireEvent.click(await screen.findByText(/Vaikne sõit/i));

    fireEvent.mouseDown(screen.getByLabelText(/Muusikaeelistus/i));
    fireEvent.click(await screen.findByText(/Avatud soovidele/i));

    const langInput = screen.getByLabelText(/Räägitavad keeled/i);
    fireEvent.mouseDown(langInput);
    fireEvent.click(await screen.findByText(/\(EN\)/i));

    fireEvent.click(screen.getByText(/Salvesta muudatused/i));

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        {
          firstName: "Mari",
          lastName: "Tamm",
          email: "mari@rideshare.ee",
          phoneNumber: "+372 5551 2345",
          bio: "Armastan rahulikke sõite",
          chattiness: "Quiet",
          musicPreference: "OpenToRequests",
          spokenLanguages: ["et", "en"],
        },
        "jwt-123"
      );
    });
  }, 30_000);

  it("saves preferredLocale in profile and switches UI language to Ukrainian", async () => {
    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Olena",
        lastName: "Kovalenko",
        email: "olena@rideshare.ee",
        phoneNumber: "+372 5551 0000",
        preferredLocale: "et",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        roles: [],
        reviewCount: 0,
        upcomingMatchCount: 0,
      },
    });

    const updateSpy = vi.spyOn(AccountService, "updateProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "user-1",
        firstName: "Olena",
        lastName: "Kovalenko",
        email: "olena@rideshare.ee",
        phoneNumber: "+372 5551 0000",
        preferredLocale: "uk",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        roles: [],
        reviewCount: 0,
        upcomingMatchCount: 0,
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Olena", lastname: "Kovalenko" },
            setState: vi.fn(),
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    const localeSelect = await screen.findByLabelText(/Eelistatud keel/i);
    fireEvent.mouseDown(localeSelect);
    fireEvent.click(await screen.findByRole("option", { name: "Українська" }));

    fireEvent.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        expect.objectContaining({
          preferredLocale: "uk",
        }),
        "jwt-123"
      );
    });

    await waitFor(() => {
      expect(window.localStorage.getItem("rideshare.lang")).toBe("uk");
      expect(screen.getByText(/Зміни профілю збережено/i)).toBeInTheDocument();
    });
  }, 30_000);
});
