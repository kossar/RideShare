import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import type { TransportAdListModel } from "../../api/types";
import CardContainer from "../../components/card/CardContainer";
import { AppContextProvider } from "../../context/AppContext";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import HomeIndex from "./HomeIndex";

function mockMatchMedia(matches: boolean) {
  Object.defineProperty(window, "matchMedia", {
    writable: true,
    value: vi.fn().mockImplementation((query: string) => ({
      matches,
      media: query,
      onchange: null,
      addListener: vi.fn(),
      removeListener: vi.fn(),
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
      dispatchEvent: vi.fn(),
    })),
  });
}

describe("HomeIndex responsive sidebar & request cancellation", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("does not mount UpcomingRidesSidebar or fetch schedule on mobile/tablet (< lg) viewports", async () => {
    mockMatchMedia(false);
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    const scheduleSpy = vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 5, totalCount: 0, totalPages: 0 },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Hetkel aktiivseid kuulutusi ei ole/i)).toBeInTheDocument();
    expect(screen.queryByText(/Järgmised sõidud/i)).not.toBeInTheDocument();
    expect(scheduleSpy).not.toHaveBeenCalled();
  });

  it("mounts UpcomingRidesSidebar and fetches schedule on desktop (>= lg) viewports", async () => {
    mockMatchMedia(true);
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    const scheduleSpy = vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 5, totalCount: 0, totalPages: 0 },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Järgmised sõidud/i)).toBeInTheDocument();
    await waitFor(() => expect(scheduleSpy).toHaveBeenCalledTimes(1));
  });

  it("renders an error alert with retry instead of empty state when latest ads fetch fails", async () => {
    mockMatchMedia(false);
    const getAllSpy = vi
      .spyOn(BaseService, "getAll")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 0,
        messages: ["Server ei ole kättesaadav."],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: [],
      });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Server ei ole kättesaadav/i)).toBeInTheDocument();
    expect(screen.queryByText(/Hetkel aktiivseid kuulutusi ei ole/i)).not.toBeInTheDocument();

    const user = userEvent.setup();
    const retryButton = screen.getByRole("button", { name: /Proovi uuesti/i });
    await user.click(retryButton);

    expect(await screen.findByText(/Hetkel aktiivseid kuulutusi ei ole/i)).toBeInTheDocument();
    expect(getAllSpy).toHaveBeenCalledTimes(2);
  });
});

describe("CardContainer remaining seats & Full badge", () => {
  const baseOfferAd: TransportAdListModel = {
    id: "offer-1",
    startLocationCity: "Tallinn",
    destinationLocationCity: "Tartu",
    personSeatCount: 3,
    remainingSeatCount: 2,
    price: 12,
    isTransportNeed: false,
    startAt: "2026-12-20T12:00:00Z",
    createdAt: "2026-12-01T10:00:00Z",
    userCanView: true,
    posterEmailConfirmed: true,
    posterReviewCount: 0,
  };

  afterEach(async () => {
    await act(async () => {
      await setAppLanguage("et");
    });
  });

  function renderCard(ad: TransportAdListModel) {
    return render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-token", firstname: "Mari", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <CardContainer transportAd={ad} />
        </AppContextProvider>
      </MemoryRouter>
    );
  }

  it("displays remaining seats on offers when partially booked", async () => {
    renderCard(baseOfferAd);

    expect(screen.getByText("Pakkumine: 2 / 3 kohta vaba")).toBeInTheDocument();
    expect(screen.queryByText("Täis")).not.toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("Offer: 2 / 3 seats left")).toBeInTheDocument();
    expect(screen.queryByText("Full")).not.toBeInTheDocument();
  });

  it("displays Full badge when remainingSeatCount reaches 0", async () => {
    renderCard({ ...baseOfferAd, remainingSeatCount: 0 });

    expect(screen.getByText("Pakkumine: 0 / 3 kohta vaba")).toBeInTheDocument();
    expect(screen.getByText("Täis")).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("Offer: 0 / 3 seats left")).toBeInTheDocument();
    expect(screen.getByText("Full")).toBeInTheDocument();
  });

  it("renders transport needs without Full badge", () => {
    renderCard({
      ...baseOfferAd,
      id: "need-1",
      isTransportNeed: true,
      personSeatCount: 2,
      remainingSeatCount: null,
    });

    expect(screen.getByText("Soov: 2 kohta")).toBeInTheDocument();
    expect(screen.queryByText("Täis")).not.toBeInTheDocument();
  });
});
