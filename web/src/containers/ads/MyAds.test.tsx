import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import AdDetail from "./AdDetail";
import MyAds from "./MyAds";

function makeJwt(sub: string, jti = "1"): string {
  const encode = (obj: object) => btoa(JSON.stringify(obj));
  return `${encode({ alg: "HS256", typ: "JWT" })}.${encode({ sub, jti })}.sig`;
}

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

describe("MyAds history & reschedule flow", () => {
  beforeEach(() => {
    vi.spyOn(TransportService, "getForNeed").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0, hasMore: false },
    });
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0, hasMore: false },
    });
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("switches between Active and Past ads, badges expired ads, and links to reschedule edit mode", async () => {
    const user = userEvent.setup();
    const futureDate = new Date(Date.now() + 86_400_000).toISOString();
    const pastDate = new Date(Date.now() - 86_400_000 * 3).toISOString();

    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.includes("TransportNeeds/mine") && endpoint.includes("status=active")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "need-active-1",
                startLocationCity: "Tallinn",
                destinationLocationCity: "Tartu",
                personSeatCount: 1,
                price: 10,
                isTransportNeed: true,
                startAt: futureDate,
                createdAt: futureDate,
                userCanView: true,
                posterEmailConfirmed: true,
                posterReviewCount: 0,
                driverCompletedRidesCount: 0,
                passengerCompletedRidesCount: 0,
                acceptedCancellationCount: 0,
                lateCancellationCount: 0,
                instantBookEnabled: false,
                instantBookVerifiedOnly: false,
                pendingRequestCount: 2,
                unreadMessageCount: 3,
              },
            ],
            page: 1,
            pageSize: 50,
            totalCount: 1,
            totalPages: 1,
          },
        };
      }
      if (endpoint.includes("TransportOffers/mine") && endpoint.includes("status=past")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "offer-past-1",
                startLocationCity: "Pärnu",
                destinationLocationCity: "Tallinn",
                personSeatCount: 3,
                price: 14,
                isTransportNeed: false,
                startAt: pastDate,
                createdAt: pastDate,
                userCanView: true,
                posterEmailConfirmed: true,
                posterReviewCount: 0,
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

    render(
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MyAds />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Active tab shows active need and actionable pending/unread badges
    expect(await screen.findByText(/Tallinn → Tartu/)).toBeInTheDocument();
    expect(screen.getByText(/2 ootel taotlust/i)).toBeInTheDocument();
    expect(screen.getByText(/3 lugemata sõnumit/i)).toBeInTheDocument();
    expect(screen.queryByText(/Pärnu → Tallinn/)).not.toBeInTheDocument();

    // Switch to History / Expired tab
    await user.click(screen.getByRole("tab", { name: /Ajalugu/i }));
    expect(await screen.findByText(/Pärnu → Tallinn/)).toBeInTheDocument();
    expect(screen.getByText("Aegunud")).toBeInTheDocument();

    expect(
      screen.queryByRole("link", { name: /Muuda aega \/ Avalda uuesti/i })
    ).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Sõida uuesti/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Postita tagasisõit/i })).toBeInTheDocument();

    expect(getPagedSpy).toHaveBeenCalledWith(
      expect.stringContaining("TransportOffers/mine?page=1&pageSize=50&status=past"),
      "jwt-123",
      expect.any(AbortSignal)
    );
  });

  it("opens AdDetail directly in edit mode with expired warning when navigated with ?edit=1", async () => {
    const pastDate = new Date(Date.now() - 86_400_000 * 2).toISOString();

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "need-past-1",
        isOwner: true,
        personCount: 2,
        price: 12,
        startAt: pastDate,
        createdAt: pastDate,
        description: "Paindlik aeg",
        startLocation: {
          country: "Estonia",
          city: "Tartu",
          address: "Raekoja 1",
        },
        destinationLocation: {
          country: "Estonia",
          city: "Tallinn",
          address: "Viru 1",
        },
      },
    });

    render(
      <MemoryRouter initialEntries={["/transportneeds/need-past-1?edit=1"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportneeds/:id" element={<AdDetail type="need" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/See kuulutus on aegunud/i)).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.getByText(/Muuda kuulutust/i)).toBeInTheDocument();
    });

    // Submitting without changing past StartAt shows inline future-date validation error
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));
    expect(await screen.findByText(/Algusaeg peab olema tulevikus/i)).toBeInTheDocument();
  });

  it("does not open edit mode when a non-owner visits AdDetail with ?edit=1", async () => {
    const pastDate = new Date(Date.now() - 86_400_000 * 2).toISOString();

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "need-past-2",
        isOwner: false,
        personCount: 1,
        price: 10,
        startAt: pastDate,
        createdAt: pastDate,
        startLocation: { country: "Estonia", city: "Tartu", address: "Raekoja 1" },
        destinationLocation: { country: "Estonia", city: "Tallinn", address: "Viru 1" },
      },
    });

    render(
      <MemoryRouter initialEntries={["/transportneeds/need-past-2?edit=1"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportneeds/:id" element={<AdDetail type="need" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Aegunud/i)).toBeInTheDocument();
    expect(screen.queryByText(/Muuda kuulutust/i)).not.toBeInTheDocument();
  });

  it("loads additional pages with Load more when user has more than 50 ads", async () => {
    const user = userEvent.setup();
    const futureBase = Date.now() + 86_400_000;

    const makeNeed = (index: number) => ({
      id: `need-${index}`,
      startLocationCity: `Origin${index}`,
      destinationLocationCity: "Tartu",
      personSeatCount: 1,
      price: 10,
      isTransportNeed: true,
      startAt: new Date(futureBase + index * 60_000).toISOString(),
      createdAt: new Date(futureBase - index * 60_000).toISOString(),
      userCanView: true,
      posterEmailConfirmed: true,
      posterReviewCount: 0,
      driverCompletedRidesCount: 0,
      passengerCompletedRidesCount: 0,
      acceptedCancellationCount: 0,
      lateCancellationCount: 0,
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      pendingRequestCount: 0,
      unreadMessageCount: 0,
    });

    const page1Items = Array.from({ length: 50 }, (_, i) => makeNeed(i + 1));
    const page2Items = Array.from({ length: 5 }, (_, i) => makeNeed(i + 51));

    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.includes("TransportNeeds/mine") && endpoint.includes("page=1")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: page1Items,
            page: 1,
            pageSize: 50,
            totalCount: 55,
            totalPages: 2,
          },
        };
      }
      if (endpoint.includes("TransportNeeds/mine") && endpoint.includes("page=2")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: page2Items,
            page: 2,
            pageSize: 50,
            totalCount: 55,
            totalPages: 2,
          },
        };
      }
      return {
        ok: true,
        statusCode: 200,
        data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
      };
    });

    render(
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MyAds />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Origin1 → Tartu/)).toBeInTheDocument();
    expect(screen.getByText(/Origin50 → Tartu/)).toBeInTheDocument();
    expect(screen.queryByText(/Origin51 → Tartu/)).not.toBeInTheDocument();
    expect(screen.getByText("Kuvatakse 50 / 55")).toBeInTheDocument();

    const loadMoreBtn = screen.getByRole("button", { name: /Laadi veel/i });
    await user.click(loadMoreBtn);

    expect(await screen.findByText(/Origin51 → Tartu/)).toBeInTheDocument();
    expect(screen.getByText(/Origin55 → Tartu/)).toBeInTheDocument();
    expect(screen.getByText("Kuvatakse 55 / 55")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Laadi veel/i })).not.toBeInTheDocument();

    expect(getPagedSpy).toHaveBeenCalledWith(
      expect.stringContaining("TransportNeeds/mine?page=2&pageSize=50&status=active"),
      "jwt-123",
      expect.any(AbortSignal)
    );
    // Offers already reached totalPages=0, so page=2 should not be requested for offers
    expect(getPagedSpy).not.toHaveBeenCalledWith(
      expect.stringContaining("TransportOffers/mine?page=2"),
      expect.anything(),
      expect.anything()
    );
  });

  it("shows an error alert without losing loaded items if Load more fails", async () => {
    const user = userEvent.setup();
    const futureDate = new Date(Date.now() + 86_400_000).toISOString();

    vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.includes("TransportOffers/mine") && endpoint.includes("page=1")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "offer-1",
                startLocationCity: "Tallinn",
                destinationLocationCity: "Tartu",
                personSeatCount: 2,
                price: 12,
                isTransportNeed: false,
                startAt: futureDate,
                createdAt: futureDate,
                userCanView: true,
                posterEmailConfirmed: true,
                posterReviewCount: 0,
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
            pageSize: 50,
            totalCount: 55,
            totalPages: 2,
          },
        };
      }
      if (endpoint.includes("TransportOffers/mine") && endpoint.includes("page=2")) {
        return {
          ok: false,
          statusCode: 500,
          messages: ["Juurdelaadimine ebaõnnestus"],
        };
      }
      return {
        ok: true,
        statusCode: 200,
        data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
      };
    });

    render(
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MyAds />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Tallinn → Tartu/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Laadi veel/i }));

    expect(await screen.findByText(/Juurdelaadimine ebaõnnestus/i)).toBeInTheDocument();
    expect(screen.getByText(/Tallinn → Tartu/)).toBeInTheDocument();
  });

  it("badges recurring ads with series name and deletes entire future series after confirmation", async () => {
    const user = userEvent.setup();
    const futureDate = new Date(Date.now() + 86_400_000).toISOString();
    const pastDate = new Date(Date.now() - 86_400_000 * 2).toISOString();
    let seriesDeleted = false;

    vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.includes("TransportOffers/mine") && endpoint.includes("status=active")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: seriesDeleted
              ? []
              : [
                  {
                    id: "offer-series-1",
                    startLocationCity: "Tallinn",
                    destinationLocationCity: "Tartu",
                    personSeatCount: 3,
                    remainingSeatCount: 3,
                    price: 15,
                    isTransportNeed: false,
                    startAt: futureDate,
                    createdAt: futureDate,
                    scheduleId: "sched-offer-1",
                    scheduleName: "Iganädalane sõit",
                    userCanView: true,
                    posterEmailConfirmed: true,
                    posterReviewCount: 0,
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
            pageSize: 50,
            totalCount: seriesDeleted ? 0 : 1,
            totalPages: seriesDeleted ? 0 : 1,
          },
        };
      }
      if (endpoint.includes("TransportNeeds/mine") && endpoint.includes("status=active")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "need-single-1",
                startLocationCity: "Pärnu",
                destinationLocationCity: "Tallinn",
                personSeatCount: 1,
                price: 10,
                isTransportNeed: true,
                startAt: futureDate,
                createdAt: futureDate,
                scheduleId: null,
                scheduleName: null,
                userCanView: true,
                posterEmailConfirmed: true,
                posterReviewCount: 0,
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
            pageSize: 50,
            totalCount: 1,
            totalPages: 1,
          },
        };
      }
      if (endpoint.includes("TransportNeeds/mine") && endpoint.includes("status=past")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "need-past-series-1",
                startLocationCity: "Narva",
                destinationLocationCity: "Tallinn",
                personSeatCount: 1,
                price: 12,
                isTransportNeed: true,
                startAt: pastDate,
                createdAt: pastDate,
                scheduleId: "sched-need-past",
                scheduleName: null,
                userCanView: true,
                posterEmailConfirmed: true,
                posterReviewCount: 0,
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

    const deleteSpy = vi.spyOn(BaseService, "deleteResource").mockImplementation(async () => {
      seriesDeleted = true;
      return { ok: true, statusCode: 204 };
    });

    render(
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MyAds />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Recurring badge is shown for the offer series, and both active ads expose more-actions menus
    expect(await screen.findByText("Iganädalane sõit")).toBeInTheDocument();
    expect(screen.getByText(/Pärnu → Tallinn/)).toBeInTheDocument();
    const moreActionButtons = screen.getAllByRole("button", { name: /Rohkem tegevusi/i });
    expect(moreActionButtons).toHaveLength(2);

    // Cancel confirmation dialog does not call deleteResource
    await user.click(moreActionButtons[1]);
    await user.click(await screen.findByRole("menuitem", { name: /Kustuta kogu sari/i }));
    expect(await screen.findByText(/Kustutada kogu korduv sari\?/i)).toBeInTheDocument();
    expect(screen.getByText(/Iganädalane sõit/i, { selector: "p" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Tühista/i }));
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    expect(deleteSpy).not.toHaveBeenCalled();

    // Confirm deletion calls deleteResource and reloads active ads
    const refreshedMoreButtons = await screen.findAllByRole("button", { name: /Rohkem tegevusi/i });
    await user.click(refreshedMoreButtons[1]);
    await user.click(await screen.findByRole("menuitem", { name: /Kustuta kogu sari/i }));
    await user.click(await screen.findByRole("button", { name: /^Kustuta$/i }));

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith("TransportOffers/schedule/sched-offer-1", "jwt-123");
    });
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    expect(
      await screen.findByText(/Kõik sarja tulevased kuulutused on kustutatud/i)
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByText(/Tallinn → Tartu/)).not.toBeInTheDocument();
    });

    // Past tab shows fallback recurring series badge without Delete entire series action
    await user.click(await screen.findByRole("tab", { name: /Ajalugu/i }));
    expect(await screen.findByText(/Narva → Tallinn/)).toBeInTheDocument();
    expect(screen.getByText("Korduv sari")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Kustuta kogu sari/i })).not.toBeInTheDocument();
  });

  it("shows an error alert when deleting a recurring series fails", async () => {
    const user = userEvent.setup();
    const futureDate = new Date(Date.now() + 86_400_000).toISOString();

    vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.includes("TransportNeeds/mine")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "need-series-1",
                startLocationCity: "Tartu",
                destinationLocationCity: "Tallinn",
                personSeatCount: 1,
                price: 12,
                isTransportNeed: true,
                startAt: futureDate,
                createdAt: futureDate,
                scheduleId: "sched-need-1",
                scheduleName: "Koolitee",
                userCanView: true,
                posterEmailConfirmed: true,
                posterReviewCount: 0,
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

    const deleteSpy = vi.spyOn(BaseService, "deleteResource").mockResolvedValue({
      ok: false,
      statusCode: 404,
      messages: ["Sarja ei leitud"],
    });

    render(
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MyAds />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("Koolitee")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Rohkem tegevusi/i }));
    await user.click(await screen.findByRole("menuitem", { name: /Kustuta kogu sari/i }));
    await user.click(await screen.findByRole("button", { name: /^Kustuta$/i }));

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith("TransportNeeds/schedule/sched-need-1", "jwt-123");
    });
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    expect(await screen.findByText("Sarja ei leitud")).toBeInTheDocument();
    expect(screen.getByText(/Tartu → Tallinn/)).toBeInTheDocument();
  });

  it("shows <24h warning and optional reason input when deleting a series with imminent active matches", async () => {
    const user = userEvent.setup();
    const soonDate = new Date(Date.now() + 5 * 60 * 60 * 1000).toISOString();
    const laterDate = new Date(Date.now() + 5 * 86_400_000).toISOString();

    vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.includes("TransportOffers/mine") && endpoint.includes("status=active")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "offer-series-soon",
                startLocationCity: "Tallinn",
                destinationLocationCity: "Tartu",
                personSeatCount: 3,
                remainingSeatCount: 2,
                price: 15,
                isTransportNeed: false,
                startAt: soonDate,
                createdAt: soonDate,
                scheduleId: "sched-soon-1",
                scheduleName: "Töösõit",
                userCanView: true,
                posterEmailConfirmed: true,
                posterReviewCount: 0,
                driverCompletedRidesCount: 0,
                passengerCompletedRidesCount: 0,
                acceptedCancellationCount: 0,
                lateCancellationCount: 0,
                instantBookEnabled: false,
                instantBookVerifiedOnly: false,
                pendingRequestCount: 0,
                activeMatchCount: 1,
                unreadMessageCount: 0,
              },
              {
                id: "offer-series-later",
                startLocationCity: "Tallinn",
                destinationLocationCity: "Tartu",
                personSeatCount: 3,
                remainingSeatCount: 3,
                price: 15,
                isTransportNeed: false,
                startAt: laterDate,
                createdAt: soonDate,
                scheduleId: "sched-soon-1",
                scheduleName: "Töösõit",
                userCanView: true,
                posterEmailConfirmed: true,
                posterReviewCount: 0,
                driverCompletedRidesCount: 0,
                passengerCompletedRidesCount: 0,
                acceptedCancellationCount: 0,
                lateCancellationCount: 0,
                instantBookEnabled: false,
                instantBookVerifiedOnly: false,
                pendingRequestCount: 0,
                activeMatchCount: 0,
                unreadMessageCount: 0,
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

    const deleteSpy = vi.spyOn(BaseService, "deleteResource").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    render(
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MyAds />
        </AppContextProvider>
      </MemoryRouter>
    );

    const moreButtons = await screen.findAllByRole("button", { name: /Rohkem tegevusi/i });
    await user.click(moreButtons[0]);
    await user.click(await screen.findByRole("menuitem", { name: /Kustuta kogu sari/i }));

    expect(
      await screen.findByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Selles sarjas tühistatakse 1 eelseisev aktiivne sõidubroneering/i)
    ).toBeInTheDocument();

    const reasonInput = screen.getByLabelText(/Tühistamise põhjus/i);
    await user.type(reasonInput, "Graafik muutus");
    await user.click(screen.getByRole("button", { name: /^Kustuta$/i }));

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith(
        "TransportOffers/schedule/sched-soon-1",
        "jwt-123",
        undefined,
        { reason: "Graafik muutus" }
      );
    });
  });

  it("preserves loaded Load More pages across silent auth.token rotation for the same user", async () => {
    const user = userEvent.setup();
    const tokenV1 = makeJwt("user-1", "v1");
    const tokenV2 = makeJwt("user-1", "v2");
    const futureBase = Date.now() + 86_400_000;

    const makeAd = (id: string, originCity: string, isTransportNeed: boolean, offset: number) => ({
      id,
      startLocationCity: originCity,
      destinationLocationCity: "Tartu",
      personSeatCount: isTransportNeed ? 1 : 3,
      remainingSeatCount: isTransportNeed ? undefined : 2,
      price: 12,
      isTransportNeed,
      startAt: new Date(futureBase + offset * 60_000).toISOString(),
      createdAt: new Date(futureBase - offset * 60_000).toISOString(),
      userCanView: true,
      posterEmailConfirmed: true,
      posterReviewCount: 0,
      driverCompletedRidesCount: 0,
      passengerCompletedRidesCount: 0,
      acceptedCancellationCount: 0,
      lateCancellationCount: 0,
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      pendingRequestCount: 0,
      unreadMessageCount: 0,
    });

    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.includes("TransportNeeds/mine") && endpoint.includes("page=1")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [makeAd("need-1", "NeedPage1", true, 1)],
            page: 1,
            pageSize: 50,
            totalCount: 3,
            totalPages: 3,
          },
        };
      }
      if (endpoint.includes("TransportNeeds/mine") && endpoint.includes("page=2")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [makeAd("need-2", "NeedPage2", true, 2)],
            page: 2,
            pageSize: 50,
            totalCount: 3,
            totalPages: 3,
          },
        };
      }
      if (endpoint.includes("TransportNeeds/mine") && endpoint.includes("page=3")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [makeAd("need-3", "NeedPage3", true, 3)],
            page: 3,
            pageSize: 50,
            totalCount: 3,
            totalPages: 3,
          },
        };
      }
      if (endpoint.includes("TransportOffers/mine") && endpoint.includes("page=1")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [makeAd("offer-1", "OfferPage1", false, 4)],
            page: 1,
            pageSize: 50,
            totalCount: 2,
            totalPages: 2,
          },
        };
      }
      if (endpoint.includes("TransportOffers/mine") && endpoint.includes("page=2")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [makeAd("offer-2", "OfferPage2", false, 5)],
            page: 2,
            pageSize: 50,
            totalCount: 2,
            totalPages: 2,
          },
        };
      }
      return {
        ok: true,
        statusCode: 200,
        data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
      };
    });

    const renderWithToken = (token: string) => (
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token, firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MyAds />
        </AppContextProvider>
      </MemoryRouter>
    );

    const { rerender, container } = render(renderWithToken(tokenV1));

    expect(await screen.findByText(/NeedPage1 → Tartu/)).toBeInTheDocument();
    expect(screen.getByText(/OfferPage1 → Tartu/)).toBeInTheDocument();

    // Load page 2 of needs and offers
    await user.click(screen.getByRole("button", { name: /Laadi veel/i }));
    expect(await screen.findByText(/NeedPage2 → Tartu/)).toBeInTheDocument();
    expect(screen.getByText(/OfferPage2 → Tartu/)).toBeInTheDocument();

    const callsBeforeRotation = getPagedSpy.mock.calls.length;

    // Simulate silent JWT rotation for the same user
    rerender(renderWithToken(tokenV2));

    expect(container.querySelectorAll(".MuiSkeleton-root")).toHaveLength(0);
    expect(getPagedSpy).toHaveBeenCalledTimes(callsBeforeRotation);
    expect(screen.getByText(/NeedPage1 → Tartu/)).toBeInTheDocument();
    expect(screen.getByText(/NeedPage2 → Tartu/)).toBeInTheDocument();
    expect(screen.getByText(/OfferPage1 → Tartu/)).toBeInTheDocument();
    expect(screen.getByText(/OfferPage2 → Tartu/)).toBeInTheDocument();

    // Subsequent Load More uses the newly rotated token
    await user.click(screen.getByRole("button", { name: /Laadi veel/i }));
    expect(await screen.findByText(/NeedPage3 → Tartu/)).toBeInTheDocument();
    expect(getPagedSpy).toHaveBeenCalledWith(
      expect.stringContaining("TransportNeeds/mine?page=3&pageSize=50&status=active"),
      tokenV2,
      expect.any(AbortSignal)
    );
  });

  it("reloads ads from page 1 when auth.token switches to a different user", async () => {
    const tokenUser1 = makeJwt("user-1", "v1");
    const tokenUser2 = makeJwt("user-2", "v1");
    const futureDate = new Date(Date.now() + 86_400_000).toISOString();

    const getPagedSpy = vi
      .spyOn(BaseService, "getPaged")
      .mockImplementation(async (endpoint, token) => {
        if (endpoint.includes("TransportNeeds/mine")) {
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: [
                {
                  id: token === tokenUser1 ? "need-u1" : "need-u2",
                  startLocationCity: token === tokenUser1 ? "Tallinn" : "Narva",
                  destinationLocationCity: "Tartu",
                  personSeatCount: 1,
                  price: 10,
                  isTransportNeed: true,
                  startAt: futureDate,
                  createdAt: futureDate,
                  userCanView: true,
                  posterEmailConfirmed: true,
                  posterReviewCount: 0,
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

    const renderWithToken = (token: string) => (
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token, firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MyAds />
        </AppContextProvider>
      </MemoryRouter>
    );

    const { rerender } = render(renderWithToken(tokenUser1));
    expect(await screen.findByText(/Tallinn → Tartu/)).toBeInTheDocument();

    rerender(renderWithToken(tokenUser2));
    expect(await screen.findByText(/Narva → Tartu/)).toBeInTheDocument();
    expect(getPagedSpy).toHaveBeenCalledWith(
      expect.stringContaining("TransportNeeds/mine?page=1&pageSize=50&status=active"),
      tokenUser2,
      expect.any(AbortSignal)
    );
  });
});
