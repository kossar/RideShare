import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { AccountService } from "../../services/AccountService";
import ActiveSessionsSection from "./ActiveSessionsSection";

describe("ActiveSessionsSection", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("displays active sessions, revokes a specific session, and logs out other devices", async () => {
    const user = userEvent.setup();

    const getSessionsSpy = vi
      .spyOn(AccountService, "getSessions")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              id: "sess-current",
              deviceName: "Chrome on Windows",
              createdAt: "2026-12-08T01:00:00Z",
              expiresAt: "2027-03-08T01:00:00Z",
              isCurrent: true,
            },
            {
              id: "sess-phone",
              deviceName: "Safari on iPhone",
              createdAt: "2026-12-07T18:00:00Z",
              expiresAt: "2027-03-07T18:00:00Z",
              isCurrent: false,
            },
            {
              id: "sess-tablet",
              deviceName: "Firefox on Linux",
              createdAt: "2026-12-06T12:00:00Z",
              expiresAt: "2027-03-06T12:00:00Z",
              isCurrent: false,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 3,
          totalPages: 1,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              id: "sess-current",
              deviceName: "Chrome on Windows",
              createdAt: "2026-12-08T01:00:00Z",
              expiresAt: "2027-03-08T01:00:00Z",
              isCurrent: true,
            },
            {
              id: "sess-tablet",
              deviceName: "Firefox on Linux",
              createdAt: "2026-12-06T12:00:00Z",
              expiresAt: "2027-03-06T12:00:00Z",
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
              id: "sess-current",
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

    const revokeSessionSpy = vi.spyOn(AccountService, "revokeSession").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });
    const revokeOthersSpy = vi.spyOn(AccountService, "revokeOtherSessions").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const { container } = render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-123", refreshToken: "rt-123", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <ActiveSessionsSection />
      </AppContextProvider>
    );

    expect(await screen.findByText("Chrome on Windows")).toBeInTheDocument();
    expect(container.querySelector(".MuiListItemSecondaryAction-root")).toBeNull();
    expect(screen.getByText(/Praegune seade/i)).toBeInTheDocument();
    expect(screen.getByText("Safari on iPhone")).toBeInTheDocument();
    expect(screen.getByText("Firefox on Linux")).toBeInTheDocument();

    // Revoke single non-current session (Safari on iPhone)
    const revokeButtons = screen.getAllByRole("button", { name: /^Tühista seanss$/i });
    expect(revokeButtons).toHaveLength(2);
    await user.click(revokeButtons[0]);

    const dialogConfirmButtons = await screen.findAllByRole("button", {
      name: /^Tühista seanss$/i,
    });
    await user.click(dialogConfirmButtons[dialogConfirmButtons.length - 1]);

    await waitFor(() => {
      expect(revokeSessionSpy).toHaveBeenCalledWith("sess-phone", "jwt-123");
      expect(getSessionsSpy).toHaveBeenCalledTimes(2);
    });
    expect(await screen.findByText(/Seanss on tühistatud/i)).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    // Log out other devices
    await user.click(
      await screen.findByRole("button", { name: /Logi teistest seadmetest välja/i })
    );
    const confirmOthersBtns = await screen.findAllByRole("button", {
      name: /Logi teistest seadmetest välja/i,
    });
    await user.click(confirmOthersBtns[confirmOthersBtns.length - 1]);

    await waitFor(() => {
      expect(revokeOthersSpy).toHaveBeenCalledWith("jwt-123");
      expect(getSessionsSpy).toHaveBeenCalledTimes(3);
    });
    expect(await screen.findByText(/Kõik teised seadmed on välja logitud/i)).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
      expect(
        screen.queryByRole("button", { name: /Logi teistest seadmetest välja/i })
      ).not.toBeInTheDocument();
    });
  });

  it("shows error state with retry when loading sessions fails", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "getSessions")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Seansside viga"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 },
      });

    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <ActiveSessionsSection />
      </AppContextProvider>
    );

    expect(await screen.findByText("Seansside viga")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByText(/Aktiivseid seansse ei leitud/i)).toBeInTheDocument();
  });
});
