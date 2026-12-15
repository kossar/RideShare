import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { AccountService } from "../../services/AccountService";
import BlockedUsersSection from "./BlockedUsersSection";

describe("BlockedUsersSection", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("loads blocked users, handles unblock confirmation, and shows empty state afterwards", async () => {
    const user = userEvent.setup();

    const getBlocksSpy = vi
      .spyOn(AccountService, "getBlocks")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              id: "blk-1",
              blockedUserId: "user-2",
              firstName: "Jaan",
              lastName: "Kivi",
              createdAt: "2026-12-07T10:00:00Z",
              hasUpcomingAcceptedRide: false,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          totalPages: 1,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [],
          page: 1,
          pageSize: 20,
          totalCount: 0,
          totalPages: 0,
        },
      });

    const unblockSpy = vi.spyOn(AccountService, "unblockUser").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const { container } = render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <BlockedUsersSection />
      </AppContextProvider>
    );

    expect(await screen.findByText("Jaan Kivi")).toBeInTheDocument();
    expect(container.querySelector(".MuiListItemSecondaryAction-root")).toBeNull();

    await user.click(screen.getByRole("button", { name: /Eemalda blokeering/i }));
    const confirmBtns = await screen.findAllByRole("button", { name: /Eemalda blokeering/i });
    await user.click(confirmBtns[confirmBtns.length - 1]);

    await waitFor(() => {
      expect(unblockSpy).toHaveBeenCalledWith("user-2", "jwt-123");
      expect(getBlocksSpy).toHaveBeenCalledTimes(2);
    });

    expect(await screen.findByText(/Kasutaja blokeering on eemaldatud/i)).toBeInTheDocument();
    expect(await screen.findByText(/Sa ei ole ühtegi kasutajat blokeerinud/i)).toBeInTheDocument();
  });

  it("shows error state with retry when loading fails", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "getBlocks")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Serveri tõrge"],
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
        <BlockedUsersSection />
      </AppContextProvider>
    );

    expect(await screen.findByText("Serveri tõrge")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByText(/Sa ei ole ühtegi kasutajat blokeerinud/i)).toBeInTheDocument();
  });
});
