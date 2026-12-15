import { render, screen, waitFor, waitForElementToBeRemoved, within } from "@testing-library/react";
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
            matchingActiveCount: 0,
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
        matchingActiveCount: 0,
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
          luggageSize: null,
          petsAllowed: null,
          smokingAllowed: null,
          flexiblePickup: null,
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

  it("supports pausing/resuming, editing preferences, and viewing current matches for an alert", async () => {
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

    vi.spyOn(AlertService, "getAll").mockResolvedValue({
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
            luggageSize: "Medium",
            petsAllowed: true,
            smokingAllowed: false,
            flexiblePickup: true,
            matchingActiveCount: 1,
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

    const setActiveSpy = vi.spyOn(AlertService, "setActive").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "alert-1",
        adType: "Offer",
        originCity: "Tallinn",
        destinationCity: "Tartu",
        maxPrice: 15,
        minSeats: 2,
        luggageSize: "Medium",
        petsAllowed: true,
        smokingAllowed: false,
        flexiblePickup: true,
        matchingActiveCount: 1,
        isActive: false,
        createdAt: "2026-12-08T00:00:00Z",
      },
    });

    const updateSpy = vi.spyOn(AlertService, "update").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "alert-1",
        adType: "Offer",
        originCity: "Tallinn",
        destinationCity: "Tartu",
        maxPrice: 20,
        minSeats: 2,
        luggageSize: "Large",
        petsAllowed: true,
        smokingAllowed: false,
        flexiblePickup: true,
        matchingActiveCount: 1,
        isActive: false,
        createdAt: "2026-12-08T00:00:00Z",
      },
    });

    const getMatchesSpy = vi.spyOn(AlertService, "getMatches").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            acceptedPaymentMethods: ["Cash"],
            id: "offer-match-1",
            startLocationCity: "Tallinn",
            destinationLocationCity: "Tartu",
            personSeatCount: 3,
            remainingSeatCount: 2,
            price: 14,
            isTransportNeed: false,
            startAt: "2027-05-10T10:00:00Z",
            createdAt: "2026-12-09T00:00:00Z",
            userCanView: true,
            posterEmailConfirmed: true,
            posterReviewCount: 0,
            driverReviewCount: 0,
            passengerReviewCount: 0,
            driverCompletedRidesCount: 0,
            passengerCompletedRidesCount: 0,
            acceptedCancellationCount: 0,
            lateCancellationCount: 0,
            instantBookEnabled: false,
            instantBookVerifiedOnly: false,
            pendingRequestCount: 0,
            unreadMessageCount: 0,
          },
        ],
        page: 1,
        pageSize: 20,
        totalCount: 1,
        totalPages: 1,
      },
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
    expect(screen.getByText("Keskmine pagas")).toBeInTheDocument();

    // View current matches badge opens live matches dialog
    await user.click(screen.getByRole("button", { name: /Vaata sobivaid vasteid \(1\)/i }));
    await waitFor(() => {
      expect(getMatchesSpy).toHaveBeenCalledWith(
        "alert-1",
        "jwt-123",
        1,
        20,
        expect.any(AbortSignal)
      );
    });
    const matchesDialog = await screen.findByRole("dialog");
    expect(matchesDialog.querySelector(".MuiListItemSecondaryAction-root")).toBeNull();
    expect(within(matchesDialog).getByText("Tallinn → Tartu")).toBeInTheDocument();
    expect(within(matchesDialog).getByRole("link", { name: /^Vaata$/i })).toHaveAttribute(
      "href",
      "/transportoffers/offer-match-1"
    );
    await user.click(within(matchesDialog).getByRole("button", { name: /^Sulge$/i }));
    await waitForElementToBeRemoved(() => screen.queryByRole("dialog"));

    // Pause via Switch
    const toggleSwitch = screen.getByRole("switch", {
      name: /Lülita teavitus Tallinn → Tartu sisse või välja/i,
    });
    await user.click(toggleSwitch);
    await waitFor(() => {
      expect(setActiveSpy).toHaveBeenCalledWith("alert-1", false, "jwt-123");
    });
    expect(await screen.findByText("Peatatud")).toBeInTheDocument();

    // Edit alert criteria & preferences
    await user.click(screen.getByRole("button", { name: /Muuda Tallinn → Tartu/i }));
    const editDialog = await screen.findByRole("dialog");
    const priceField = within(editDialog).getByLabelText(/Maksimum hind/i);
    await user.clear(priceField);
    await user.type(priceField, "20");

    await user.click(within(editDialog).getByLabelText(/Pagas/i));
    await user.click(await screen.findByRole("option", { name: /Suur pagas/i }));

    await user.click(within(editDialog).getByRole("button", { name: /^Salvesta$/i }));
    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        "alert-1",
        expect.objectContaining({
          adType: "Offer",
          originCity: "Tallinn",
          destinationCity: "Tartu",
          maxPrice: 20,
          minSeats: 2,
          luggageSize: "Large",
          petsAllowed: true,
          smokingAllowed: false,
          flexiblePickup: true,
        }),
        "jwt-123"
      );
    });
  });
});
