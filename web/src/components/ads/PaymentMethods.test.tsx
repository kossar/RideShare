import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type {
  ScheduleItemModel,
  TransportAdListModel,
  TransportMatchModel,
  TransportOfferModel,
} from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { CreateInitialObjects } from "../../helpers/CreateInitialObjects";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import MySchedule from "../../containers/schedule/MySchedule";
import TransportOfferMainCreateEdit from "../TransportOfferMainCreateEdit";
import CardContainer from "../card/CardContainer";
import AdDetailView from "./AdDetailView";
import AdEditForm from "./AdEditForm";
import AdFilterBar, { EMPTY_AD_FILTERS } from "./AdFilterBar";
import { ActiveUserMatchCard, MatchCard } from "./MatchCard";

describe("Accepted payment methods and PII-gated transfer instructions", () => {
  beforeEach(async () => {
    await setAppLanguage("en");
  });

  afterEach(async () => {
    cleanup();
    vi.restoreAllMocks();
    await setAppLanguage("et");
  });

  it("supports toggling payment methods and editing transfer instructions in TransportOfferMainCreateEdit", async () => {
    const user = userEvent.setup();
    const setOffer = vi.fn();
    const initial = CreateInitialObjects.initTransportOffer();
    initial.price = 15;

    render(
      <TransportOfferMainCreateEdit
        transportOffer={initial}
        errors={ValidationInitializer.initialTransportOfferValidationState()}
        setTransportOffer={setOffer}
      />
    );

    const cashBtn = screen.getByRole("button", { name: "Cash" });
    const bankBtn = screen.getByRole("button", { name: "Bank transfer" });
    expect(cashBtn).toHaveAttribute("aria-pressed", "true");
    expect(bankBtn).toHaveAttribute("aria-pressed", "false");

    await user.click(bankBtn);
    expect(setOffer).toHaveBeenLastCalledWith(
      expect.objectContaining({
        acceptedPaymentMethods: ["Cash", "BankTransfer"],
      })
    );

    const instructionsInput = screen.getByLabelText("Transfer / payment instructions (optional)");
    fireEvent.change(instructionsInput, { target: { value: "EE1234567890" } });
    expect(setOffer).toHaveBeenLastCalledWith(
      expect.objectContaining({
        paymentInstructions: "EE1234567890",
      })
    );
  });

  it("initializes and submits payment methods and transfer instructions in AdEditForm", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 1 },
    });

    const offer: TransportOfferModel = {
      id: "offer-edit-pay",
      userId: "user-1",
      createdAt: "2026-12-01T10:00:00Z",
      isOwner: true,
      priorCompletedRidesWithViewer: 0,
      contactUnlocked: true,
      availableSeatCount: 3,
      remainingSeatCount: 3,
      activeMatchCount: 0,
      isOnWaitlist: false,
      waitlistCount: 0,
      startLocationId: "loc-1",
      destinationLocationId: "loc-2",
      vehicleId: "veh-1",
      startLocation: { id: "loc-1", country: "Estonia", city: "Tallinn", address: "Viru 1" },
      destinationLocation: {
        id: "loc-2",
        country: "Estonia",
        city: "Tartu",
        address: "Raekoja 1",
      },
      vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: "123ABC" },
      price: 15,
      acceptedPaymentMethods: ["BankTransfer"],
      paymentInstructions: "EE11223344",
      isAd: true,
      startAt: "2099-12-20T12:00:00Z",
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
    };

    const onSave = vi.fn().mockResolvedValue(undefined);
    render(
      <AppContextProvider
        value={{ auth: { token: null, firstname: "", lastname: "" }, setState: vi.fn() }}
      >
        <AdEditForm ad={offer} isNeed={false} onSave={onSave} onCancel={vi.fn()} />
      </AppContextProvider>
    );

    const bankChip = screen.getByRole("button", { name: "Bank transfer" });
    const cashChip = screen.getByRole("button", { name: "Cash" });
    expect(bankChip).toHaveAttribute("aria-pressed", "true");
    expect(cashChip).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByLabelText("Transfer / payment instructions (optional)")).toHaveValue(
      "EE11223344"
    );

    await user.click(cashChip);
    await user.click(screen.getByRole("button", { name: "Save" }));

    await waitFor(() => {
      expect(onSave).toHaveBeenCalledTimes(1);
    });
    expect(onSave.mock.calls[0][0]).toEqual(
      expect.objectContaining({
        acceptedPaymentMethods: ["BankTransfer", "Cash"],
        paymentInstructions: "EE11223344",
      })
    );
  });

  it("renders payment method filter and active chip in AdFilterBar", async () => {
    const user = userEvent.setup();
    const onApply = vi.fn();

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{ auth: { token: null, firstname: "", lastname: "" }, setState: vi.fn() }}
        >
          <AdFilterBar
            adType="Offer"
            filters={{ ...EMPTY_AD_FILTERS, paymentMethod: "BankTransfer" }}
            totalCount={1}
            loading={false}
            onApply={onApply}
            onReset={vi.fn()}
            onSortChange={vi.fn()}
          />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(screen.getByText("Payment: Bank transfer")).toBeInTheDocument();
    expect(screen.getByLabelText("Payment method")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Search" }));
    expect(onApply).toHaveBeenCalledWith(
      expect.objectContaining({ paymentMethod: "BankTransfer", page: 1 })
    );
  });

  it("renders payment chips on offer cards in CardContainer and hides on need cards", () => {
    const offerCard: TransportAdListModel = {
      id: "ad-offer-1",
      startLocationCity: "Tallinn",
      destinationLocationCity: "Tartu",
      personSeatCount: 3,
      remainingSeatCount: 2,
      price: 15,
      acceptedPaymentMethods: ["Cash", "BankTransfer"],
      isTransportNeed: false,
      startAt: "2099-12-20T12:00:00Z",
      createdAt: "2026-12-01T10:00:00Z",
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
    };

    const { rerender } = render(
      <MemoryRouter>
        <CardContainer transportAd={offerCard} />
      </MemoryRouter>
    );

    expect(screen.getByText("Cash")).toBeInTheDocument();
    expect(screen.getByText("Bank transfer")).toBeInTheDocument();

    rerender(
      <MemoryRouter>
        <CardContainer
          transportAd={{ ...offerCard, isTransportNeed: true, acceptedPaymentMethods: ["Cash"] }}
        />
      </MemoryRouter>
    );
    expect(screen.queryByText("Cash")).not.toBeInTheDocument();
  });

  it("shows payment chips publicly in AdDetailView and gates transfer instructions behind ContactUnlocked", () => {
    const baseOffer: TransportOfferModel = {
      id: "offer-detail-pay",
      userId: "driver-1",
      createdAt: "2026-12-01T10:00:00Z",
      isOwner: false,
      priorCompletedRidesWithViewer: 0,
      contactUnlocked: false,
      availableSeatCount: 3,
      remainingSeatCount: 2,
      activeMatchCount: 0,
      isOnWaitlist: false,
      waitlistCount: 0,
      price: 15,
      acceptedPaymentMethods: ["Cash", "BankTransfer"],
      paymentInstructions: null,
      isAd: true,
      startAt: "2099-12-20T12:00:00Z",
      startLocation: { id: "l1", country: "Estonia", city: "Tallinn" },
      destinationLocation: { id: "l2", country: "Estonia", city: "Tartu" },
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
    };

    const noop = vi.fn();
    const { rerender } = render(
      <MemoryRouter>
        <AdDetailView
          ad={baseOffer}
          type="offer"
          count={3}
          isExpired={false}
          deleting={false}
          reportSuccess={false}
          blockSuccess={false}
          onStartEdit={noop}
          onRequestDelete={noop}
          onOpenReport={noop}
          onOpenBlock={noop}
          onDismissReportSuccess={noop}
          onDismissBlockSuccess={noop}
        />
      </MemoryRouter>
    );

    expect(screen.getByText("Cash")).toBeInTheDocument();
    expect(screen.getByText("Bank transfer")).toBeInTheDocument();
    expect(
      screen.getByText("Transfer instructions are revealed once your booking is accepted.")
    ).toBeInTheDocument();

    rerender(
      <MemoryRouter>
        <AdDetailView
          ad={{
            ...baseOffer,
            contactUnlocked: true,
            paymentInstructions: "EE382200221012345678 Jaan Tamm",
          }}
          type="offer"
          count={3}
          isExpired={false}
          deleting={false}
          reportSuccess={false}
          blockSuccess={false}
          onStartEdit={noop}
          onRequestDelete={noop}
          onOpenReport={noop}
          onOpenBlock={noop}
          onDismissReportSuccess={noop}
          onDismissBlockSuccess={noop}
        />
      </MemoryRouter>
    );

    expect(screen.getByText("EE382200221012345678 Jaan Tamm")).toBeInTheDocument();
  });

  it("gates paymentInstructions behind acceptance in MatchCard and ActiveUserMatchCard", () => {
    const submittedMatch: TransportMatchModel = {
      id: "m-1",
      transportNeedId: "n-1",
      transportOfferId: "o-1",
      submitterUserId: "p-1",
      status: "Submitted",
      createdAt: "2026-12-01T10:00:00Z",
      personCount: 1,
      availableSeatCount: 3,
      price: 15,
      acceptedPaymentMethods: ["BankTransfer"],
      paymentInstructions: "EE999SECRET",
      priorCompletedRidesWithViewer: 0,
      contactUnlocked: false,
      canDecide: true,
      canCancel: false,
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
    };

    const noop = vi.fn();
    const { rerender } = render(
      <MemoryRouter>
        <MatchCard
          match={submittedMatch}
          isNeed={false}
          isBusy={false}
          onOpenChat={noop}
          onDecision={noop}
          onRequestCancel={noop}
        />
      </MemoryRouter>
    );

    expect(screen.getByText("Bank transfer")).toBeInTheDocument();
    expect(screen.queryByText("EE999SECRET")).not.toBeInTheDocument();

    rerender(
      <MemoryRouter>
        <ActiveUserMatchCard
          match={{ ...submittedMatch, status: "Accepted", contactUnlocked: true }}
          isNeed={false}
          isBusy={false}
          onOpenChat={noop}
          onRequestCancel={noop}
        />
      </MemoryRouter>
    );

    expect(screen.getByText("Bank transfer")).toBeInTheDocument();
    expect(screen.getByText("EE999SECRET")).toBeInTheDocument();
  });

  it("displays accepted payment methods and unlocked transfer instructions in MySchedule", async () => {
    vi.spyOn(TransportService, "getScheduleNeedsActionCount").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { count: 0 },
    });

    const acceptedItem: ScheduleItemModel = {
      id: "sched-acc-1",
      targetAdId: "offer-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Accepted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2099-12-20T12:00:00Z",
      price: 15,
      acceptedPaymentMethods: ["Cash", "BankTransfer"],
      paymentInstructions: "EE123456789012345678",
      seatCount: 1,
      counterpartUserId: "drv-1",
      counterpartName: "Jaan Tamm",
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

    const submittedItem: ScheduleItemModel = {
      ...acceptedItem,
      id: "sched-sub-1",
      status: "Submitted",
      paymentInstructions: "SHOULD_NOT_SHOW",
    };

    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [acceptedItem, submittedItem],
        page: 1,
        pageSize: 50,
        totalCount: 2,
        totalPages: 1,
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-token", firstname: "Ada", lastname: "Driver" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findAllByText("EE123456789012345678")).not.toHaveLength(0);
    expect(screen.queryByText("SHOULD_NOT_SHOW")).not.toBeInTheDocument();
  });
});
