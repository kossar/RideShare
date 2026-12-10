import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { BaseService } from "../../services/BaseService";
import AdDetail from "./AdDetail";
import MyAds from "./MyAds";

describe("MyAds history & reschedule flow", () => {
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

    // Active tab shows active need
    expect(await screen.findByText(/Tallinn → Tartu/)).toBeInTheDocument();
    expect(screen.queryByText(/Pärnu → Tallinn/)).not.toBeInTheDocument();

    // Switch to History / Expired tab
    await user.click(screen.getByRole("tab", { name: /Ajalugu/i }));
    expect(await screen.findByText(/Pärnu → Tallinn/)).toBeInTheDocument();
    expect(screen.getByText("Aegunud")).toBeInTheDocument();

    const rescheduleLink = screen.getByRole("link", { name: /Muuda aega \/ Avalda uuesti/i });
    expect(rescheduleLink).toHaveAttribute("href", "/transportoffers/offer-past-1?edit=1");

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

    // Submitting without changing past StartAt shows future-date validation error
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));
    expect(await screen.findByText(/Väljumisaeg peab olema tulevikus/i)).toBeInTheDocument();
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
});
