import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { ScheduleItemModel } from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { TransportService } from "../../services/TransportService";
import MobileNextRideCard from "./MobileNextRideCard";

const baseItem: ScheduleItemModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "base",
  targetAdId: "offer-base",
  targetAdType: "Offer",
  role: "Passenger",
  status: "Open",
  originCity: "Tallinn",
  originAddress: "",
  destinationCity: "Tartu",
  destinationAddress: "",
  startAt: new Date(Date.now() + 24 * 60 * 60 * 1000).toISOString(),
  price: 12,
  seatCount: 1,
  unreadMessageCount: 0,
  canDecide: false,
  canReview: false,
  hasReviewed: false,
  canComplete: false,
  canReportNoShow: false,
  canDisputeNoShow: false,
  hasDisputedNoShow: false,
  canConfirmAttendance: false,
  canCheckIn: false,
  canShareLiveLocation: false,
};

function mockSchedule(...responses: ScheduleItemModel[][]) {
  const spy = vi.spyOn(TransportService, "getSchedule");
  for (const items of responses) {
    spy.mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: { items, page: 1, pageSize: 5, totalCount: items.length, totalPages: 1 },
    });
  }
  return spy;
}

function renderCard() {
  return render(
    <MemoryRouter>
      <AppContextProvider
        value={{
          auth: { token: "jwt-123", firstname: "Kati", lastname: "Kask" },
          setState: vi.fn(),
        }}
      >
        <MobileNextRideCard />
      </AppContextProvider>
    </MemoryRouter>
  );
}

describe("MobileNextRideCard", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("highlights the confirmed ride over earlier unconfirmed items and shows ride-day boarding details", async () => {
    const openEarlier: ScheduleItemModel = {
      ...baseItem,
      id: "need-open",
      targetAdId: "need-open",
      targetAdType: "Need",
      originCity: "Pärnu",
      destinationCity: "Viljandi",
      startAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
    };
    const submittedEarlier: ScheduleItemModel = {
      ...baseItem,
      id: "match-submitted",
      status: "Submitted",
      originCity: "Narva",
      destinationCity: "Rakvere",
      startAt: new Date(Date.now() + 2 * 60 * 60 * 1000).toISOString(),
    };
    const activeAccepted: ScheduleItemModel = {
      ...baseItem,
      id: "match-active",
      targetAdId: "offer-active",
      status: "Accepted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      startAt: new Date(Date.now() - 2 * 60 * 60 * 1000).toISOString(),
      estimatedPickupAt: new Date(Date.now() + 30 * 60 * 1000).toISOString(),
      matchedPickupStop: {
        orderIndex: 1,
        city: "Kose",
        address: "Bussijaam 3",
        isRouteOrigin: false,
        isRouteDestination: false,
      },
      vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", color: "Sinine", number: "123ABC" },
      counterpartUserId: "user-drv",
      counterpartName: "Jaan Tamm",
      counterpartPhoneNumber: "+372 5111 2222",
      unreadMessageCount: 2,
      canComplete: true,
      canReportNoShow: true,
    };

    const user = userEvent.setup();
    const scheduleSpy = mockSchedule(
      [activeAccepted, openEarlier, submittedEarlier].sort((a, b) =>
        (a.startAt ?? "").localeCompare(b.startAt ?? "")
      ),
      [openEarlier, submittedEarlier]
    );
    const completeSpy = vi.spyOn(TransportService, "complete").mockResolvedValue({
      ok: true,
      statusCode: 200,
    });

    renderCard();

    const card = await screen.findByTestId("mobile-next-ride-card");
    expect(within(card).getByText(/Tallinn → Tartu/)).toBeInTheDocument();
    expect(within(card).queryByText(/Pärnu → Viljandi/)).not.toBeInTheDocument();
    expect(within(card).getByText("Käimas")).toBeInTheDocument();
    expect(within(card).getByText(/^Hinnanguline pealevõtmine:/)).toBeInTheDocument();
    expect(within(card).getByText("Pealevõtmine: Bussijaam 3, Kose")).toBeInTheDocument();
    expect(within(card).getByText("Sinine Skoda Octavia (123ABC)")).toBeInTheDocument();
    expect(within(card).getByText("Juht: Jaan Tamm")).toBeInTheDocument();
    expect(within(card).getByRole("link", { name: /Helista: Jaan Tamm/ })).toHaveAttribute(
      "href",
      "tel:+372 5111 2222"
    );
    expect(
      within(card).getByRole("button", { name: /Vestlus \(2 lugemata sõnumit\)/ })
    ).toBeInTheDocument();
    expect(within(card).getByText("2")).toBeInTheDocument();
    expect(within(card).getByRole("button", { name: /Jaga sõidu staatust/ })).toBeInTheDocument();
    expect(within(card).getByRole("link", { name: /^Vaata$/ })).toHaveAttribute(
      "href",
      "/transportoffers/offer-active"
    );

    await user.click(within(card).getByRole("button", { name: /^Kinnita sõit tehtuks$/ }));

    await waitFor(() => {
      expect(completeSpy).toHaveBeenCalledWith("match-active", "jwt-123");
      expect(scheduleSpy).toHaveBeenCalledTimes(2);
    });
    expect(
      await screen.findByText(/Sõit on märgitud lõpetatuks\. Saad nüüd kaaslasele hinnangu anda\./)
    ).toBeInTheDocument();
    // After completion the card falls back to the next (unconfirmed) item.
    expect(await screen.findByText(/Pärnu → Viljandi/)).toBeInTheDocument();
  });

  it("falls back to startAt and origin address and hides confirmed-only actions for unconfirmed items", async () => {
    const accepted: ScheduleItemModel = {
      ...baseItem,
      id: "match-future",
      status: "Accepted",
      role: "Driver",
      originAddress: "Viru 1",
      counterpartName: "Kati Kask",
      counterpartPhoneNumber: null,
    };
    mockSchedule([accepted]);

    const { unmount } = renderCard();

    const card = await screen.findByTestId("mobile-next-ride-card");
    expect(within(card).queryByText(/Hinnanguline pealevõtmine/)).not.toBeInTheDocument();
    expect(within(card).getByText("Pealevõtmine: Viru 1")).toBeInTheDocument();
    expect(within(card).getByText("Reisija: Kati Kask")).toBeInTheDocument();
    expect(within(card).queryByRole("link", { name: /Helista/ })).not.toBeInTheDocument();
    expect(within(card).queryByText("Käimas")).not.toBeInTheDocument();
    expect(
      within(card).queryByRole("button", { name: /Kinnita sõit tehtuks/ })
    ).not.toBeInTheDocument();
    unmount();

    mockSchedule([{ ...baseItem, id: "need-open", targetAdType: "Need", targetAdId: "need-open" }]);
    renderCard();
    const openCard = await screen.findByTestId("mobile-next-ride-card");
    expect(within(openCard).getByText("Avatud")).toBeInTheDocument();
    expect(within(openCard).queryByRole("button", { name: /Vestlus/ })).not.toBeInTheDocument();
    expect(
      within(openCard).queryByRole("button", { name: /Jaga sõidu staatust/ })
    ).not.toBeInTheDocument();
  });
});
