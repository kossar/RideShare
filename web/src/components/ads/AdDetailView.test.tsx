import { act, cleanup, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import type { TransportNeedModel, TransportOfferModel } from "../../api/types";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import AdDetailView, { type AdDetailViewProps } from "./AdDetailView";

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
    subscribeNotifications: vi.fn(() => () => {}),
    subscribeRideChat: vi.fn(() => () => {}),
  },
}));

const baseOffer: TransportOfferModel = {
  id: "offer-co-1",
  userId: "driver-1",
  createdAt: "2026-12-01T10:00:00Z",
  isOwner: false,
  contactUnlocked: false,
  availableSeatCount: 4,
  remainingSeatCount: 1,
  activeMatchCount: 0,
  price: 15,
  isAd: true,
  startAt: "2099-05-11T10:30:00Z",
  instantBookEnabled: false,
  instantBookVerifiedOnly: false,
  startLocation: { id: "loc-1", country: "Estonia", city: "Tallinn", address: null },
  destinationLocation: { id: "loc-2", country: "Estonia", city: "Tartu", address: null },
  vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: null },
  poster: {
    firstName: "Jaan",
    lastName: null,
    email: null,
    phoneNumber: null,
    contactUnlocked: false,
    emailConfirmed: true,
    averageRating: 4.9,
    reviewCount: 5,
    driverCompletedRidesCount: 5,
    passengerCompletedRidesCount: 0,
    acceptedCancellationCount: 0,
    lateCancellationCount: 0,
  },
  confirmedPassengers: [
    {
      userId: "pass-1",
      firstName: "Kati",
      emailConfirmed: true,
      averageRating: 4.7,
      reviewCount: 3,
      personCount: 1,
      pickupCity: "Tallinn",
      dropoffCity: "Paide",
    },
    {
      userId: "pass-2",
      firstName: "Mati",
      emailConfirmed: false,
      averageRating: null,
      reviewCount: 0,
      personCount: 2,
      pickupCity: "Paide",
      dropoffCity: "Tartu",
    },
  ],
  hasBlockedCoPassenger: false,
};

function renderAdDetailView(
  props: Partial<AdDetailViewProps> & { ad: TransportOfferModel | TransportNeedModel }
) {
  const { ad, ...rest } = props;
  return render(
    <MemoryRouter>
      <AdDetailView
        ad={ad}
        type="offer"
        count={4}
        isExpired={false}
        jwt="jwt-token"
        deleting={false}
        reportSuccess={false}
        blockSuccess={false}
        onStartEdit={vi.fn()}
        onRequestDelete={vi.fn()}
        onOpenReport={vi.fn()}
        onOpenBlock={vi.fn()}
        onDismissReportSuccess={vi.fn()}
        onDismissBlockSuccess={vi.fn()}
        {...rest}
      />
    </MemoryRouter>
  );
}

describe("AdDetailView confirmed co-passengers trust strip", () => {
  beforeEach(() => {
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0, hasMore: false },
    });
    vi.spyOn(TransportService, "getForNeed").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0, hasMore: false },
    });
  });

  afterEach(async () => {
    cleanup();
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("renders confirmed co-passengers with profile links, badges, seats, and segment cities for signed-in viewers", async () => {
    renderAdDetailView({ ad: baseOffer, jwt: "jwt-token" });

    expect(screen.getByTestId("confirmed-passengers-section")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Kinnitatud kaassõitjad" })).toBeInTheDocument();

    expect(screen.getByRole("link", { name: "Kati" })).toHaveAttribute("href", "/users/pass-1");
    expect(screen.getByRole("link", { name: "Mati" })).toHaveAttribute("href", "/users/pass-2");
    expect(screen.getByText("4.7 (3)")).toBeInTheDocument();
    expect(screen.getByText("1 koht")).toBeInTheDocument();
    expect(screen.getByText("2 kohta")).toBeInTheDocument();
    expect(screen.getByText("Tallinn → Paide")).toBeInTheDocument();
    expect(screen.getByText("Paide → Tartu")).toBeInTheDocument();
    expect(screen.queryByText(/Turvahoiatus/i)).not.toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });

    expect(screen.getByRole("heading", { name: "Confirmed passengers" })).toBeInTheDocument();
    expect(screen.getByText("1 seat")).toBeInTheDocument();
    expect(screen.getByText("2 seats")).toBeInTheDocument();
  });

  it("renders first names without profile links when viewer is anonymous", async () => {
    await act(async () => {
      await setAppLanguage("en");
    });

    renderAdDetailView({ ad: baseOffer, jwt: null });

    expect(screen.getByText("Kati")).toBeInTheDocument();
    expect(screen.getByText("Mati")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Kati" })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Mati" })).not.toBeInTheDocument();
    expect(screen.getByText("4.7 (3)")).toBeInTheDocument();
    expect(screen.getByText("1 seat")).toBeInTheDocument();
    expect(screen.getByText("Tallinn → Paide")).toBeInTheDocument();
  });

  it("displays a safety warning banner when hasBlockedCoPassenger is true, even if no unblocked co-passengers remain", async () => {
    const onlyBlockedOffer: TransportOfferModel = {
      ...baseOffer,
      confirmedPassengers: [],
      hasBlockedCoPassenger: true,
    };

    renderAdDetailView({ ad: onlyBlockedOffer, jwt: "jwt-token" });

    expect(screen.getByTestId("confirmed-passengers-section")).toBeInTheDocument();
    expect(
      screen.getByText(/Turvahoiatus: sellele sõidule on juba kinnitatud kasutaja/i)
    ).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });

    expect(
      screen.getByText(/Safety notice: A user you have blocked \(or who has blocked you\)/i)
    ).toBeInTheDocument();
  });

  it("hides the confirmed passengers section when there are no confirmed passengers and no blocked co-passenger", () => {
    const emptyOffer: TransportOfferModel = {
      ...baseOffer,
      confirmedPassengers: [],
      hasBlockedCoPassenger: false,
    };

    renderAdDetailView({ ad: emptyOffer, jwt: "jwt-token" });

    expect(screen.queryByTestId("confirmed-passengers-section")).not.toBeInTheDocument();
  });
});
