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
});
