import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import Profile from "../../containers/identity/Profile";
import TransportOfferCreateEdit from "../../containers/transport-offers/TransportOfferCreateEdit";
import { AccountService } from "../../services/AccountService";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import RideMatchingSection from "../ads/RideMatchingSection";

vi.mock("../../services/RealtimeService", () => ({
  RealtimeService: {
    getStatus: () => "connected" as const,
    onStatusChange: vi.fn((cb: (s: "connected") => void) => {
      cb("connected");
      return () => {};
    }),
    onReconnected: vi.fn(() => () => {}),
    subscribeMatchStatusChanged: vi.fn(() => () => {}),
    subscribeRideCheckInUpdated: vi.fn(() => () => {}),
    subscribeRideLocationUpdated: vi.fn(() => () => {}),
    subscribeNotifications: vi.fn(() => () => {}),
    subscribeRideChat: vi.fn(() => () => {}),
  },
}));

describe("Saved Vehicles & Locations management and reuse (#119)", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("supports listing, adding, editing, and deleting vehicles from Profile My Vehicles tab", async () => {
    const user = userEvent.setup({ delay: null });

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

    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [{ id: "veh-1", make: "Skoda", model: "Octavia", number: "123ABC" }],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
      },
    });
    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 409,
        messages: ["Sellise registrinumbriga sõiduk on juba olemas."],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: { id: "veh-2", make: "Toyota", model: "Corolla", number: "999XYZ" },
      });
    const putSpy = vi.spyOn(BaseService, "put").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });
    const deleteSpy = vi.spyOn(BaseService, "delete").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const { container } = render(
      <MemoryRouter initialEntries={["/account/profile?tab=vehicles"]}>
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

    expect(await screen.findByText("Skoda Octavia")).toBeInTheDocument();
    expect(container.querySelector(".MuiListItemSecondaryAction-root")).toBeNull();
    expect(screen.getByText("123ABC")).toBeInTheDocument();

    // Add a new vehicle: empty license plate shows Zod validation error first
    await user.click(screen.getByRole("button", { name: /Lisa sõiduk/i }));
    const dialog = await screen.findByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /^Salvesta$/i }));
    expect(await within(dialog).findByText(/Registrinumber on kohustuslik/i)).toBeInTheDocument();
    expect(postSpy).not.toHaveBeenCalled();

    // First API attempt fails with 409 and shows error INSIDE dialog
    await user.type(within(dialog).getByLabelText(/Sõiduki mark/i), "Toyota");
    await user.type(within(dialog).getByLabelText(/Sõiduki mudel/i), "Corolla");
    await user.type(within(dialog).getByLabelText(/Registrinumber/i), "999XYZ");
    await user.type(within(dialog).getByLabelText(/Sõiduki värv/i), "Sinine");
    await user.type(within(dialog).getByLabelText(/Vaikimisi kohtade arv/i), "4");
    await user.click(within(dialog).getByRole("button", { name: /^Salvesta$/i }));

    expect(
      await within(dialog).findByText(/Sellise registrinumbriga sõiduk on juba olemas/i)
    ).toBeInTheDocument();

    // Second attempt succeeds
    await user.click(within(dialog).getByRole("button", { name: /^Salvesta$/i }));
    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledWith(
        expect.objectContaining({
          make: "Toyota",
          model: "Corolla",
          color: "Sinine",
          defaultSeatCount: 4,
          number: "999XYZ",
        }),
        "Vehicles",
        "jwt-123"
      );
    });
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    // Edit existing vehicle
    await user.click(await screen.findByRole("button", { name: /Muuda Skoda Octavia/i }));
    const editDialog = await screen.findByRole("dialog");
    const editNumberInput = within(editDialog).getByLabelText(/Registrinumber/i);
    await user.clear(editNumberInput);
    await user.type(editNumberInput, "123UPD");
    await user.click(within(editDialog).getByRole("button", { name: /^Salvesta$/i }));

    await waitFor(() => {
      expect(putSpy).toHaveBeenCalledWith(
        "Vehicles",
        "veh-1",
        expect.objectContaining({ id: "veh-1", make: "Skoda", model: "Octavia", number: "123UPD" }),
        "jwt-123"
      );
    });
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    // Delete existing vehicle (wait for edit dialog exit transition to finish)
    await user.click(await screen.findByRole("button", { name: /Kustuta Skoda Octavia/i }));
    const confirmDialog = await screen.findByRole("dialog");
    await user.click(within(confirmDialog).getByRole("button", { name: /^Kustuta$/i }));

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith("Vehicles", "veh-1", "jwt-123");
    });
    expect(getPagedSpy).toHaveBeenCalled();
  });

  it("supports listing and adding saved locations from Profile Saved Locations tab", async () => {
    const user = userEvent.setup({ delay: null });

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
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [{ id: "loc-1", country: "Estonia", city: "Tallinn", address: "Viru 1" }],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
      },
    });
    const postSpy = vi.spyOn(BaseService, "post").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: { id: "loc-2", country: "Eesti", city: "Tartu", address: "Raekoja 1" },
    });
    const deleteSpy = vi.spyOn(BaseService, "delete").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const { container } = render(
      <MemoryRouter initialEntries={["/account/profile?tab=locations"]}>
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

    expect(await screen.findByText("Tallinn, Viru 1")).toBeInTheDocument();
    expect(container.querySelector(".MuiListItemSecondaryAction-root")).toBeNull();

    await user.click(screen.getByRole("button", { name: /Lisa aadress/i }));
    const dialog = await screen.findByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /^Salvesta$/i }));
    expect(await within(dialog).findByText(/Linn on kohustuslik/i)).toBeInTheDocument();
    expect(within(dialog).getByText(/Aadress on kohustuslik/i)).toBeInTheDocument();
    expect(postSpy).not.toHaveBeenCalled();

    await user.type(within(dialog).getByLabelText(/^Linn/i), "Tartu");
    await user.type(within(dialog).getByLabelText(/^Aadress/i), "Raekoja 1");
    await user.click(within(dialog).getByRole("button", { name: /^Salvesta$/i }));

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledWith(
        expect.objectContaining({ country: "Eesti", city: "Tartu", address: "Raekoja 1" }),
        "Locations",
        "jwt-123"
      );
    });
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    // Delete existing location
    await user.click(await screen.findByRole("button", { name: /Kustuta Tallinn, Viru 1/i }));
    const confirmDialog = await screen.findByRole("dialog");
    await user.click(within(confirmDialog).getByRole("button", { name: /^Kustuta$/i }));

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith("Locations", "loc-1", "jwt-123");
    });
  });

  it("auto-selects a saved vehicle in RideMatchingSection and submits vehicleId", async () => {
    const user = userEvent.setup({ delay: null });

    vi.spyOn(TransportService, "getForNeed").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0, hasMore: false },
    });
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [{ id: "veh-saved-1", make: "Volvo", model: "V60", number: "555VOL" }],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
      },
    });
    const offerSpy = vi.spyOn(TransportService, "offerForNeed").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        acceptedPaymentMethods: ["Cash"],
        id: "match-1",
        transportNeedId: "need-1",
        transportOfferId: "offer-1",
        submitterUserId: "user-1",
        status: "Submitted",
        createdAt: "2026-12-08T00:00:00Z",
        personCount: 1,
        availableSeatCount: 2,
        price: 10,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: false,
        canDecide: false,
        canCancel: true,
        canComplete: false,
        canReportNoShow: false,
        canDisputeNoShow: false,
        hasDisputedNoShow: false,
        canReview: false,
        hasReviewed: false,
        canConfirmAttendance: false,
        canCheckIn: false,
        unreadMessageCount: 0,
        instantBookFallback: false,
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-1"
          isOwner={false}
          defaultCount={2}
          defaultPrice={10}
          jwt="jwt-123"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /Tee pakkumine/i }));

    // Saved vehicle is auto-selected so manual license plate input is hidden
    expect(screen.getByText(/Volvo V60 \(555VOL\)/i)).toBeInTheDocument();
    expect(screen.queryByLabelText(/Registrinumber/i)).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Saada pakkumine/i }));

    await waitFor(() => {
      expect(offerSpy).toHaveBeenCalledWith(
        "need-1",
        expect.objectContaining({
          vehicleId: "veh-saved-1",
          availableSeatCount: 2,
          price: 10,
        }),
        "jwt-123"
      );
    });
  });

  it("auto-preselects the first saved vehicle in TransportOfferCreateEdit", async () => {
    vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.startsWith("Vehicles")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [{ id: "veh-auto-1", make: "Audi", model: "A4", number: "777AUD" }],
            page: 1,
            pageSize: 50,
            totalCount: 1,
            totalPages: 1,
          },
        };
      }
      return {
        ok: true,
        statusCode: 200,
        data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
      };
    });

    const user = userEvent.setup({ delay: null });
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Step 1: Start location
    await user.type(await screen.findByLabelText(/^Linn/i), "Tallinn");
    await user.type(screen.getByLabelText(/^Aadress/i), "Viru 1");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 2: Destination location
    await user.type(await screen.findByLabelText(/^Linn/i), "Tartu");
    await user.type(screen.getByLabelText(/^Aadress/i), "Raekoja 1");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 3: Vehicle should already be pre-filled with Audi A4 / 777AUD
    expect(await screen.findByDisplayValue("777AUD")).toBeInTheDocument();
  });

  it("prefills availableSeatCount from the selected saved vehicle defaultSeatCount in TransportOfferCreateEdit", async () => {
    vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.startsWith("Vehicles")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "veh-auto-1",
                make: "Audi",
                model: "A4",
                color: "Must",
                defaultSeatCount: 3,
                number: "777AUD",
              },
              {
                id: "veh-auto-2",
                make: "VW",
                model: "Multivan",
                color: "Hõbedane",
                defaultSeatCount: 6,
                number: "888VAN",
              },
            ],
            page: 1,
            pageSize: 50,
            totalCount: 2,
            totalPages: 1,
          },
        };
      }
      return {
        ok: true,
        statusCode: 200,
        data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
      };
    });

    const user = userEvent.setup({ delay: null });
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(await screen.findByLabelText(/^Linn/i), "Tallinn");
    await user.type(screen.getByLabelText(/^Aadress/i), "Viru 1");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.type(await screen.findByLabelText(/^Linn/i), "Tartu");
    await user.type(screen.getByLabelText(/^Aadress/i), "Raekoja 1");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    expect(await screen.findByDisplayValue("777AUD")).toBeInTheDocument();
    await user.click(screen.getByLabelText(/Vali salvestatud sõiduk/i));
    await user.click(
      await screen.findByRole("option", { name: /Hõbedane VW Multivan \(888VAN\)/i })
    );
    expect(screen.getByDisplayValue("888VAN")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    expect(await screen.findByLabelText(/Vabu kohti/i)).toHaveValue(6);
  });
});
