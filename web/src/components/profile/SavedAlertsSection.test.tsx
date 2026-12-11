import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import Profile from "../../containers/identity/Profile";
import { AccountService } from "../../services/AccountService";
import { AlertService } from "../../services/AlertService";

describe("Saved Route Alerts management in Profile", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("lists, validates, creates, and deletes saved route alerts from Profile alerts tab", async () => {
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

    const getAlertsSpy = vi.spyOn(AlertService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "alert-1",
            adType: "Offer",
            originCity: "Tallinn",
            destinationCity: "Tartu",
            maxPrice: 15,
            minSeats: 2,
            isActive: true,
            createdAt: "2026-12-08T00:00:00Z",
          },
        ],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
      },
    });
    const createSpy = vi.spyOn(AlertService, "create").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "alert-2",
        adType: "Offer",
        originCity: "Pärnu",
        destinationCity: "Tallinn",
        isActive: true,
        createdAt: "2026-12-08T00:00:00Z",
      },
    });
    const removeSpy = vi.spyOn(AlertService, "remove").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    render(
      <MemoryRouter initialEntries={["/account/profile?tab=alerts"]}>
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

    expect(await screen.findByText("Tallinn → Tartu")).toBeInTheDocument();
    expect(screen.getByText(/Kuni 15 €/i)).toBeInTheDocument();

    // Open Add Alert dialog & verify Zod validation requires at least one city
    await user.click(screen.getByRole("button", { name: /Lisa teavitus/i }));
    const dialog = await screen.findByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /^Salvesta$/i }));
    expect(
      await within(dialog).findByText(/Sisesta vähemalt algus- või sihtkoht/i)
    ).toBeInTheDocument();
    expect(createSpy).not.toHaveBeenCalled();

    // Fill cities and save
    await user.type(within(dialog).getByLabelText(/Alguskoht/i), "Pärnu");
    await user.type(within(dialog).getByLabelText(/Sihtkoht/i), "Tallinn");
    await user.click(within(dialog).getByRole("button", { name: /^Salvesta$/i }));

    await waitFor(() => {
      expect(createSpy).toHaveBeenCalledWith(
        {
          adType: "Offer",
          originCity: "Pärnu",
          destinationCity: "Tallinn",
          fromDate: null,
          toDate: null,
          maxPrice: null,
          minSeats: null,
        },
        "jwt-123"
      );
    });

    // Delete existing alert
    await user.click(await screen.findByRole("button", { name: /Kustuta Tallinn → Tartu/i }));
    const confirmDialog = await screen.findByRole("dialog");
    await user.click(within(confirmDialog).getByRole("button", { name: /^Kustuta$/i }));

    await waitFor(() => {
      expect(removeSpy).toHaveBeenCalledWith("alert-1", "jwt-123");
    });
    expect(getAlertsSpy).toHaveBeenCalled();
  });
});
