import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import type { ScheduleItemModel } from "../../api/types";
import UpcomingRidesSidebar from "../../components/schedule/UpcomingRidesSidebar";
import { AppContextProvider } from "../../context/AppContext";
import { TransportService } from "../../services/TransportService";
import MySchedule from "./MySchedule";

const sampleSchedule: ScheduleItemModel[] = [
  {
    id: "match-1",
    targetAdId: "offer-1",
    targetAdType: "Offer",
    role: "Driver",
    status: "Accepted",
    originCity: "Tallinn",
    originAddress: "Viru 1",
    destinationCity: "Tartu",
    startAt: "2026-12-20T10:00:00Z",
    price: 15,
    seatCount: 2,
    counterpartName: "Kati Kask",
  },
  {
    id: "need-2",
    targetAdId: "need-2",
    targetAdType: "Need",
    role: "Passenger",
    status: "Open",
    originCity: "Pärnu",
    originAddress: "Rüütli 5",
    destinationCity: "Tallinn",
    startAt: "2026-12-22T09:00:00Z",
    price: 10,
    seatCount: 1,
    counterpartName: null,
  },
];

describe("MySchedule page & UpcomingRidesSidebar", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renders driver and passenger schedule items with statuses and detail links", async () => {
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: sampleSchedule,
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findAllByText(/Tallinn → Tartu/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/Kati Kask/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/Kinnitatud/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/Avatud/i)).not.toHaveLength(0);

    const viewLinks = screen.getAllByRole("link", { name: /^Vaata$/i });
    expect(viewLinks.some((el) => el.getAttribute("href") === "/transportoffers/offer-1")).toBe(
      true
    );
    expect(viewLinks.some((el) => el.getAttribute("href") === "/transportneeds/need-2")).toBe(true);
  });

  it("shows empty state when user has no upcoming rides", async () => {
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(
      await screen.findByText(/Sul ei ole hetkel ühtegi eelseisvat sõitu/i)
    ).toBeInTheDocument();
  });

  it("renders UpcomingRidesSidebar only when authenticated", async () => {
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: sampleSchedule,
    });

    const { unmount } = render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <UpcomingRidesSidebar />
        </AppContextProvider>
      </MemoryRouter>
    );
    expect(screen.queryByText(/Järgmised sõidud/i)).not.toBeInTheDocument();
    unmount();

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <UpcomingRidesSidebar />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Järgmised sõidud/i)).toBeInTheDocument();
    expect(await screen.findByText(/Tallinn → Tartu/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Vaata kogu plaani/i })).toHaveAttribute(
      "href",
      "/my-schedule"
    );
  });

  it("displays error alert in UpcomingRidesSidebar when schedule fetch fails", async () => {
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: false,
      statusCode: 500,
      messages: ["Serveri viga"],
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <UpcomingRidesSidebar />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Serveri viga/i)).toBeInTheDocument();
    expect(screen.queryByText(/Eelseisvaid sõite pole/i)).not.toBeInTheDocument();
  });
});
