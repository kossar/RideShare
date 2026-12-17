import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type {
  NotificationModel,
  RideCheckInUpdatedEvent,
  TransportMatchModel,
} from "../../api/types";
import type { MatchStatusChangedEvent } from "../../services/RealtimeService";
import { AccountService } from "../../services/AccountService";
import { BaseService } from "../../services/BaseService";
import { ModerationService } from "../../services/ModerationService";
import { ReviewService } from "../../services/ReviewService";
import { TransportService } from "../../services/TransportService";
import RideMatchingSection from "./RideMatchingSection";

const paged = <T,>(items: T[]) => ({
  items,
  page: 1,
  pageSize: 50,
  totalCount: items.length,
  totalPages: items.length > 0 ? 1 : 0,
  hasMore: false,
});

const mockRealtime = vi.hoisted(() => {
  const matchListeners = new Set<(e: MatchStatusChangedEvent) => void>();
  const checkInListeners = new Set<(e: RideCheckInUpdatedEvent) => void>();
  const notifListeners = new Set<(n: NotificationModel) => void>();
  const reconnectListeners = new Set<() => void>();

  return {
    emitMatchStatus: (e: MatchStatusChangedEvent) => {
      for (const l of matchListeners) l(e);
    },
    emitRideCheckIn: (e: RideCheckInUpdatedEvent) => {
      for (const l of checkInListeners) l(e);
    },
    emitNotification: (n: NotificationModel) => {
      for (const l of notifListeners) l(n);
    },
    reset: () => {
      matchListeners.clear();
      checkInListeners.clear();
      notifListeners.clear();
      reconnectListeners.clear();
    },
    service: {
      getStatus: () => "connected" as const,
      onStatusChange: vi.fn((cb: (s: "connected") => void) => {
        cb("connected");
        return () => {};
      }),
      onReconnected: vi.fn((cb: () => void) => {
        reconnectListeners.add(cb);
        return () => reconnectListeners.delete(cb);
      }),
      subscribeMatchStatusChanged: vi.fn(
        (_jwt: string, cb: (e: MatchStatusChangedEvent) => void) => {
          matchListeners.add(cb);
          return () => matchListeners.delete(cb);
        }
      ),
      subscribeRideCheckInUpdated: vi.fn(
        (_jwt: string, cb: (e: RideCheckInUpdatedEvent) => void) => {
          checkInListeners.add(cb);
          return () => checkInListeners.delete(cb);
        }
      ),
      subscribeRideLocationUpdated: vi.fn(() => () => {}),
      subscribeNotifications: vi.fn((_jwt: string, cb: (n: NotificationModel) => void) => {
        notifListeners.add(cb);
        return () => notifListeners.delete(cb);
      }),
      subscribeRideChat: vi.fn(() => () => {}),
    },
  };
});

vi.mock("../../services/RealtimeService", () => ({
  RealtimeService: mockRealtime.service,
}));

const submittedMatch: TransportMatchModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "match-1",
  transportNeedId: "need-1",
  transportOfferId: "offer-1",
  submitterUserId: "user-2",
  status: "Submitted",
  createdAt: "2026-12-01T00:00:00Z",
  personCount: 2,
  availableSeatCount: 3,
  price: 15,
  description: "Sobib hästi",
  priorCompletedRidesWithViewer: 0,
  submitter: {
    firstName: "Kati",
    lastName: "Kask",
    email: "kati@rideshare.ee",
    phoneNumber: "+372 5551 2345",
    contactUnlocked: true,
    emailConfirmed: true,
    reviewCount: 0,
    driverReviewCount: 0,
    passengerReviewCount: 0,
    driverCompletedRidesCount: 0,
    passengerCompletedRidesCount: 0,
    acceptedCancellationCount: 0,
    lateCancellationCount: 0,
  },
  contactUnlocked: true,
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
};

describe("RideMatchingSection", () => {
  beforeEach(() => {
    mockRealtime.reset();
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("allows non-owner to submit a seat request and cancel it", async () => {
    const user = userEvent.setup();
    const getSpy = vi
      .spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([submittedMatch]) })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([{ ...submittedMatch, status: "Cancelled", canCancel: false }]),
      });
    const reqSpy = vi
      .spyOn(TransportService, "requestForOffer")
      .mockResolvedValue({ ok: true, statusCode: 201, data: submittedMatch });
    const cancelSpy = vi.spyOn(TransportService, "cancel").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...submittedMatch, status: "Cancelled", canCancel: false },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));
    await user.click(screen.getByRole("button", { name: /^Saada soov$/i }));

    await waitFor(() => {
      expect(reqSpy).toHaveBeenCalledWith(
        "offer-1",
        expect.objectContaining({ personCount: 1, price: 15 }),
        "jwt-passenger"
      );
    });

    expect(await screen.findByText(/Sinu esitatud soov/i)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Tühista$/i }));
    await user.click(await screen.findByRole("button", { name: /^Tühista taotlus$/i }));

    await waitFor(() => {
      expect(cancelSpy).toHaveBeenCalledWith("match-1", "jwt-passenger");
      expect(getSpy).toHaveBeenCalledTimes(3);
    });
  });

  it("allows listing owner to accept an incoming request", async () => {
    const user = userEvent.setup();
    const ownerViewMatch: TransportMatchModel = {
      ...submittedMatch,
      canDecide: true,
      vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: null },
      submitter: {
        firstName: "Kati",
        lastName: "Kask",
        email: null,
        phoneNumber: null,
        contactUnlocked: false,
        emailConfirmed: true,
        reviewCount: 0,
        driverReviewCount: 0,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
      contactUnlocked: false,
    };

    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([ownerViewMatch]) })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([
          {
            ...submittedMatch,
            status: "Accepted",
            contactUnlocked: true,
            submitter: { ...submittedMatch.submitter!, contactUnlocked: true },
            canDecide: false,
          },
        ]),
      });
    const acceptSpy = vi.spyOn(TransportService, "accept").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...submittedMatch,
        status: "Accepted",
        contactUnlocked: true,
        submitter: { ...submittedMatch.submitter!, contactUnlocked: true },
        canDecide: false,
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    const submitterLink = await screen.findByRole("link", { name: "Kati Kask" });
    expect(submitterLink).toHaveAttribute("href", "/users/user-2");
    expect(screen.queryByRole("link", { name: /kati@rideshare\.ee/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /\+372 5551 2345/i })).not.toBeInTheDocument();
    expect(
      screen.getByText(
        /Kontaktandmed, täpne pealevõtmise aadress ja auto number avaldatakse pärast kinnitamist/i
      )
    ).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Kinnita$/i }));

    await waitFor(() => {
      expect(acceptSpy).toHaveBeenCalledWith("match-1", "jwt-driver");
    });
    expect(await screen.findByText(/Broneering on kinnitatud/i)).toBeInTheDocument();
    expect(await screen.findByRole("link", { name: "kati@rideshare.ee" })).toHaveAttribute(
      "href",
      "mailto:kati@rideshare.ee"
    );
    expect(screen.getByRole("link", { name: "+372 5551 2345" })).toHaveAttribute(
      "href",
      "tel:+372 5551 2345"
    );
  });

  it("allows driver to submit an offer on a need and owner to decline it", async () => {
    const user = userEvent.setup();

    vi.spyOn(TransportService, "getForNeed")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([submittedMatch]) });
    const offerSpy = vi
      .spyOn(TransportService, "offerForNeed")
      .mockResolvedValue({ ok: true, statusCode: 201, data: submittedMatch });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-1"
          isOwner={false}
          defaultCount={2}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Tee pakkumine$/i }));
    await user.type(screen.getByLabelText(/Registrinumber/i), "123ABC");
    await user.click(screen.getByRole("button", { name: /^Saada pakkumine$/i }));

    await waitFor(() => {
      expect(offerSpy).toHaveBeenCalledWith(
        "need-1",
        expect.objectContaining({
          availableSeatCount: 2,
          price: 15,
          vehicle: expect.objectContaining({ number: "123ABC" }),
        }),
        "jwt-driver"
      );
    });
    unmount();

    // Owner declines incoming offer (plate & contact PII stay masked before acceptance)
    vi.spyOn(TransportService, "getForNeed")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([
          {
            ...submittedMatch,
            vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: null },
            contactUnlocked: false,
            submitter: {
              ...submittedMatch.submitter!,
              email: null,
              phoneNumber: null,
              contactUnlocked: false,
            },
            canDecide: true,
          },
        ]),
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([{ ...submittedMatch, status: "Denied", canDecide: false, canCancel: false }]),
      });
    const declineSpy = vi.spyOn(TransportService, "decline").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...submittedMatch, status: "Denied", canDecide: false, canCancel: false },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-1"
          isOwner={true}
          defaultCount={2}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    const declineBtn = await screen.findByRole("button", { name: /^Keeldu$/i });
    expect(screen.getByText(/Skoda Octavia/i)).toBeInTheDocument();
    expect(screen.queryByText(/\(\s*\)/)).not.toBeInTheDocument();
    await user.click(declineBtn);
    await waitFor(() => {
      expect(declineSpy).toHaveBeenCalledWith("match-1", "jwt-passenger");
    });
    expect(await screen.findByText(/Broneeringust keelduti/i)).toBeInTheDocument();
  });

  it("blocks new seat requests when offer is full and caps requests to remaining seats", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([]),
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          remainingSeats={0}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/See sõidupakkumine on hetkel täis/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov$/i })).not.toBeInTheDocument();
    unmount();

    const onMatchesChanged = vi.fn();
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          remainingSeats={1}
          defaultPrice={15}
          jwt="jwt-passenger"
          onMatchesChanged={onMatchesChanged}
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));
    const personCountInput = screen.getByLabelText(/Inimeste arv/i);
    await user.clear(personCountInput);
    await user.type(personCountInput, "2");
    await user.click(screen.getByRole("button", { name: /^Saada soov$/i }));

    expect(await screen.findByText(/Maksimaalselt 1 kohta/i)).toBeInTheDocument();
    expect(onMatchesChanged).not.toHaveBeenCalled();
  });

  it("refreshes matches on MatchStatusChanged and updates unread badge on NotificationCreated", async () => {
    const onMatchesChanged = vi.fn();
    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([submittedMatch]) })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([{ ...submittedMatch, status: "Accepted", canCancel: true }]),
      });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
          onMatchesChanged={onMatchesChanged}
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/Ootel/i)).toBeInTheDocument();

    act(() => {
      mockRealtime.emitNotification({
        id: "n-chat-1",
        type: "ChatMessageReceived",
        title: "New message",
        body: "Tere!",
        relatedTransportId: "match-1",
        isRead: false,
        createdAt: "2026-12-06T09:00:00Z",
      });
    });

    expect(await screen.findByLabelText(/Vestlus \(1 lugemata sõnumit\)/i)).toBeInTheDocument();

    act(() => {
      mockRealtime.emitMatchStatus({
        transportId: "match-1",
        transportNeedId: "need-1",
        transportOfferId: "offer-1",
        status: "Accepted",
        occurredAtUtc: "2026-12-08T12:00:00Z",
      });
    });

    expect(await screen.findByText(/Kinnitatud/i)).toBeInTheDocument();
    expect(onMatchesChanged).toHaveBeenCalledTimes(1);
  });

  it("shows late-cancellation warning for accepted ride <24h away and sends optional reason", async () => {
    const user = userEvent.setup();
    const soonStartAt = new Date(Date.now() + 6 * 60 * 60 * 1000).toISOString();
    const acceptedMatch: TransportMatchModel = {
      ...submittedMatch,
      status: "Accepted",
      canDecide: false,
      canCancel: true,
    };

    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([acceptedMatch]) })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([
          {
            ...acceptedMatch,
            status: "Cancelled",
            canCancel: false,
            cancellationReason: "Plaanid muutusid",
          },
        ]),
      });
    const cancelSpy = vi.spyOn(TransportService, "cancel").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...acceptedMatch,
        status: "Cancelled",
        canCancel: false,
        cancellationReason: "Plaanid muutusid",
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          startAt={soonStartAt}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Tühista$/i }));

    const dialog = await screen.findByRole("dialog");
    expect(
      within(dialog).getByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)
    ).toBeInTheDocument();

    await user.type(within(dialog).getByLabelText(/Tühistamise põhjus/i), "Plaanid muutusid");
    await user.click(within(dialog).getByRole("button", { name: /^Tühista taotlus$/i }));

    await waitFor(() => {
      expect(cancelSpy).toHaveBeenCalledWith("match-1", "jwt-passenger", "Plaanid muutusid");
    });
  });

  it("hides late-cancellation warning when accepted ride is >24h away or still submitted, and renders cancellation reason", async () => {
    const user = userEvent.setup();
    const laterStartAt = new Date(Date.now() + 48 * 60 * 60 * 1000).toISOString();
    const acceptedMatch: TransportMatchModel = {
      ...submittedMatch,
      status: "Accepted",
      canDecide: false,
      canCancel: true,
    };

    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([acceptedMatch]),
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          startAt={laterStartAt}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Tühista$/i }));
    const dialog = await screen.findByRole("dialog");
    expect(
      within(dialog).queryByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)
    ).not.toBeInTheDocument();
    unmount();

    // Owner view renders cancellationReason on cancelled MatchCard, and Submitted match <24h hides late warning
    const soonStartAt = new Date(Date.now() + 4 * 60 * 60 * 1000).toISOString();
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([
        {
          ...submittedMatch,
          status: "Cancelled",
          canCancel: false,
          cancellationReason: "Haigestusin",
        },
        {
          ...submittedMatch,
          id: "match-2",
          status: "Submitted",
          canDecide: false,
          canCancel: true,
        },
      ]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={3}
          defaultPrice={15}
          startAt={soonStartAt}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/Haigestusin/i)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Tühista$/i }));
    const submittedDialog = await screen.findByRole("dialog");
    expect(
      within(submittedDialog).queryByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)
    ).not.toBeInTheDocument();
  });

  it("preserves open OfferForNeedForm, RequestForOfferForm, and RideChatDrawer state across silent JWT refresh", async () => {
    const user = userEvent.setup();
    const makeJwt = (userId: string, jti: string) =>
      `hdr.${window.btoa(JSON.stringify({ nameid: userId, jti }))}.sig`;
    const jwtInitial = makeJwt("u-user", "1");
    const jwtRefreshed = makeJwt("u-user", "2");

    const getForNeedSpy = vi
      .spyOn(TransportService, "getForNeed")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([submittedMatch]) });
    const offerSpy = vi
      .spyOn(TransportService, "offerForNeed")
      .mockResolvedValue({ ok: true, statusCode: 201, data: submittedMatch });

    const { rerender, unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-1"
          isOwner={false}
          defaultCount={2}
          defaultPrice={15}
          jwt={jwtInitial}
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Tee pakkumine$/i }));
    await user.type(screen.getByLabelText(/Registrinumber/i), "999XYZ");

    rerender(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-1"
          isOwner={false}
          defaultCount={2}
          defaultPrice={15}
          jwt={jwtRefreshed}
        />
      </MemoryRouter>
    );

    expect(getForNeedSpy).toHaveBeenCalledTimes(1);
    expect(BaseService.getPaged).toHaveBeenCalledTimes(2);
    expect(screen.getByLabelText(/Registrinumber/i)).toHaveValue("999XYZ");

    await user.click(screen.getByRole("button", { name: /^Saada pakkumine$/i }));
    await waitFor(() => {
      expect(offerSpy).toHaveBeenCalledWith(
        "need-1",
        expect.objectContaining({ vehicle: expect.objectContaining({ number: "999XYZ" }) }),
        jwtRefreshed
      );
    });
    unmount();

    const getForOfferSpy = vi
      .spyOn(TransportService, "getForOffer")
      .mockResolvedValue({ ok: true, statusCode: 200, data: paged([]) });

    const offerView = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt={jwtInitial}
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));
    offerView.rerender(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt={jwtRefreshed}
        />
      </MemoryRouter>
    );

    expect(getForOfferSpy).toHaveBeenCalledTimes(1);
    expect(screen.getByRole("button", { name: /^Saada soov$/i })).toBeInTheDocument();
    offerView.unmount();

    const acceptedMatch: TransportMatchModel = {
      ...submittedMatch,
      status: "Accepted",
      canDecide: false,
      canCancel: true,
    };
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([acceptedMatch]),
    });
    const getMessagesSpy = vi
      .spyOn(TransportService, "getMessages")
      .mockResolvedValue({ ok: true, statusCode: 200, data: { items: [], hasMore: false } });

    const chatView = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt={jwtInitial}
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Vestlus$/i }));
    const chatInput = await screen.findByPlaceholderText(/Kirjuta sõnum/i);
    await user.type(chatInput, "Mustand enne värskendust");

    chatView.rerender(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt={jwtRefreshed}
        />
      </MemoryRouter>
    );

    expect(getMessagesSpy).toHaveBeenCalledTimes(1);
    expect(screen.getByPlaceholderText(/Kirjuta sõnum/i)).toHaveValue("Mustand enne värskendust");
  });

  it("renders Expired/NoShow badges and supports completion and no-show actions on MatchCard", async () => {
    const user = userEvent.setup();
    const pastAccepted: TransportMatchModel = {
      ...submittedMatch,
      id: "match-accepted-past",
      status: "Accepted",
      canDecide: false,
      canCancel: false,
      canComplete: true,
      canReportNoShow: true,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
    };
    const expiredMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "match-expired",
      status: "Expired",
      canDecide: false,
      canCancel: false,
    };
    const noShowMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "match-noshow",
      status: "NoShow",
      noShowReason: "Ei tulnud kokkulepitud kohta",
      canDecide: false,
      canCancel: false,
    };

    const getSpy = vi
      .spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([pastAccepted, expiredMatch, noShowMatch]),
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([
          { ...pastAccepted, status: "Completed", canComplete: false, canReportNoShow: true },
          expiredMatch,
          noShowMatch,
        ]),
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([
          { ...pastAccepted, status: "NoShow", canComplete: false, canReportNoShow: false },
          expiredMatch,
          noShowMatch,
        ]),
      });

    const completeSpy = vi.spyOn(TransportService, "complete").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...pastAccepted, status: "Completed" },
    });
    const noShowSpy = vi.spyOn(TransportService, "reportNoShow").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...pastAccepted, status: "NoShow" },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/^Aegunud$/i)).toBeInTheDocument();
    expect(screen.getByText(/^Ei ilmunud kohale$/i)).toBeInTheDocument();
    expect(screen.getByText(/Ei tulnud kokkulepitud kohta/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Kinnita sõit tehtuks$/i }));
    await waitFor(() => {
      expect(completeSpy).toHaveBeenCalledWith("match-accepted-past", "jwt-driver");
      expect(getSpy).toHaveBeenCalledTimes(2);
    });
    expect(
      await screen.findByText(/Sõit on märgitud lõpetatuks\. Saad nüüd kaaslasele hinnangu anda\./i)
    ).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Teata mitteilmumisest$/i }));
    const dialog = await screen.findByRole("dialog");
    await user.type(
      within(dialog).getByLabelText(/Lisainfo \(valikuline\)/i),
      "Reisija ei ilmunud"
    );
    await user.click(within(dialog).getByRole("button", { name: /^Esita mitteilmumise teade$/i }));

    await waitFor(() => {
      expect(noShowSpy).toHaveBeenCalledWith(
        "match-accepted-past",
        "jwt-driver",
        "Reisija ei ilmunud"
      );
      expect(getSpy).toHaveBeenCalledTimes(3);
    });
    expect(await screen.findByText(/Mitteilmumine on registreeritud\./i)).toBeInTheDocument();
  });

  it("keeps ActiveUserMatchCard visible across Completed and NoShow transitions with read-only chat and supports Expired status", async () => {
    const user = userEvent.setup();
    const pastAccepted: TransportMatchModel = {
      ...submittedMatch,
      id: "match-nonowner-past",
      status: "Accepted",
      canDecide: false,
      canCancel: false,
      canComplete: true,
      canReportNoShow: true,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
    };

    const getSpy = vi
      .spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([pastAccepted]),
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([
          { ...pastAccepted, status: "Completed", canComplete: false, canReportNoShow: true },
        ]),
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: paged([
          {
            ...pastAccepted,
            status: "NoShow",
            noShowReason: "Juht ei ilmunud kokkulepitud kohta",
            canComplete: false,
            canReportNoShow: false,
            canDisputeNoShow: false,
            hasDisputedNoShow: false,
            canConfirmAttendance: false,
            canCheckIn: false,
          },
        ]),
      });

    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    const completeSpy = vi.spyOn(TransportService, "complete").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...pastAccepted, status: "Completed", canComplete: false, canReportNoShow: true },
    });
    const noShowSpy = vi.spyOn(TransportService, "reportNoShow").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...pastAccepted,
        status: "NoShow",
        noShowReason: "Juht ei ilmunud kokkulepitud kohta",
        canComplete: false,
        canReportNoShow: false,
        canDisputeNoShow: false,
        hasDisputedNoShow: false,
        canConfirmAttendance: false,
        canCheckIn: false,
      },
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          adOwnerUserId="user-driver"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Kinnita sõit tehtuks$/i }));
    await waitFor(() => {
      expect(completeSpy).toHaveBeenCalledWith("match-nonowner-past", "jwt-passenger");
      expect(getSpy).toHaveBeenCalledTimes(2);
    });

    // ActiveUserMatchCard remains rendered with Completed status and post-completion Report no-show action
    expect(await screen.findByText(/^Lõpetatud$/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov$/i })).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Teata mitteilmumisest$/i }));
    const dialog = await screen.findByRole("dialog");
    await user.type(
      within(dialog).getByLabelText(/Lisainfo \(valikuline\)/i),
      "Juht ei ilmunud kokkulepitud kohta"
    );
    await user.click(within(dialog).getByRole("button", { name: /^Esita mitteilmumise teade$/i }));

    await waitFor(() => {
      expect(noShowSpy).toHaveBeenCalledWith(
        "match-nonowner-past",
        "jwt-passenger",
        "Juht ei ilmunud kokkulepitud kohta"
      );
      expect(getSpy).toHaveBeenCalledTimes(3);
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    // ActiveUserMatchCard remains rendered with NoShow badge, note, and read-only chat
    expect(await screen.findByText(/^Ei ilmunud kohale$/i)).toBeInTheDocument();
    expect(screen.getByText(/Juht ei ilmunud kokkulepitud kohta/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov$/i })).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Vestlus$/i }));
    expect(
      await screen.findByText(/See sobivus on suletud — uusi sõnumeid ei saa enam saata\./i)
    ).toBeInTheDocument();
    unmount();

    // Non-owner Expired match renders Expired badge and read-only chat without falling back to submit button
    vi.spyOn(TransportService, "getForOffer").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: paged([
        { ...submittedMatch, id: "match-nonowner-exp", status: "Expired", canCancel: false },
      ]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          adOwnerUserId="user-driver"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/^Aegunud$/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov$/i })).not.toBeInTheDocument();
  });

  it("paginates owner matches across pages and clamps back when totalPages shrinks", async () => {
    const user = userEvent.setup();
    const page1Match: TransportMatchModel = {
      ...submittedMatch,
      id: "match-p1",
      description: "Page 1 request",
      canDecide: true,
    };
    const page2Match: TransportMatchModel = {
      ...submittedMatch,
      id: "match-p2",
      description: "Page 2 request",
      canDecide: true,
    };

    const declineSpy = vi.spyOn(TransportService, "decline").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...page2Match, status: "Denied", canDecide: false, canCancel: false },
    });

    const getSpy = vi
      .spyOn(TransportService, "getForOffer")
      .mockImplementation(async (_offerId, _jwt, page = 1) => {
        const declinedCount = declineSpy.mock.calls.length;
        if (page === 2) {
          if (declinedCount > 0) {
            return {
              ok: true,
              statusCode: 200,
              data: {
                items: [],
                page: 2,
                pageSize: 50,
                totalCount: 1,
                totalPages: 1,
                hasMore: false,
              },
            };
          }
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: [page2Match],
              page: 2,
              pageSize: 50,
              totalCount: 2,
              totalPages: 2,
              hasMore: false,
            },
          };
        }

        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [page1Match],
            page: 1,
            pageSize: 50,
            totalCount: declinedCount > 0 ? 1 : 2,
            totalPages: declinedCount > 0 ? 1 : 2,
            hasMore: declinedCount === 0,
          },
        };
      });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText("Page 1 request")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Go to page 2" }));
    expect(await screen.findByText("Page 2 request")).toBeInTheDocument();
    expect(getSpy).toHaveBeenCalledWith("offer-1", "jwt-driver", 2);

    // Declining last match on page 2 shrinks totalPages to 1 -> clamps back to page 1
    await user.click(screen.getByRole("button", { name: /^Keeldu$/i }));
    expect(await screen.findByText("Page 1 request")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Go to page 2" })).not.toBeInTheDocument();
  });

  it("allows owner to report a match counterpart from MatchCard", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([submittedMatch]),
    });
    const reportSpy = vi.spyOn(ModerationService, "createReport").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rep-match-1",
        reporterId: "driver-1",
        reporterName: "Driver",
        targetUserId: "user-2",
        targetUserName: "Kati Kask",
        targetReviewIsDeleted: false,
        category: "UnsafeBehavior",
        reason: "Ohtlik käitumine sõidul",
        isDisputed: false,
        status: "Open",
        createdAt: "2026-12-11T10:00:00Z",
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    const reportBtn = await screen.findByRole("button", { name: /^Teata kasutajast$/i });
    await user.click(reportBtn);

    expect(await screen.findByText(/Teata kasutajast Kati Kask/i)).toBeInTheDocument();
    await user.click(screen.getByRole("combobox", { name: /Kategooria/i }));
    await user.click(screen.getByRole("option", { name: /Ohtlik käitumine/i }));
    await user.type(screen.getByPlaceholderText(/Selgita probleemi/i), "Ohtlik käitumine sõidul");
    await user.click(screen.getByRole("button", { name: /Saada teade/i }));

    await waitFor(() => {
      expect(reportSpy).toHaveBeenCalledWith(
        {
          targetUserId: "user-2",
          category: "UnsafeBehavior",
          reason: "Ohtlik käitumine sõidul",
        },
        "jwt-driver"
      );
    });
    expect(
      await screen.findByText(/Sinu teade on administraatoritele edastatud/i)
    ).toBeInTheDocument();
  });

  it("passes adOwnerName to RideChatDrawer from ActiveUserMatchCard and opens chat on ?openChat=", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([{ ...submittedMatch, status: "Accepted" }]),
    });
    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });
    vi.spyOn(TransportService, "markMessagesRead").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { markedCount: 0 },
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          adOwnerUserId="driver-1"
          adOwnerName="Jaan Juht"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Vestlus$/i }));
    expect(await screen.findByText("Vestlus: Jaan Juht")).toBeInTheDocument();
    unmount();

    // Deep-link via ?openChat=match-1 opens drawer automatically with counterpart name
    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-1?openChat=match-1"]}>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          adOwnerUserId="driver-1"
          adOwnerName="Jaan Juht"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText("Vestlus: Jaan Juht")).toBeInTheDocument();
  });

  it("allows offer owner with accepted passengers to broadcast a message to all passengers", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([
        { ...submittedMatch, id: "m-1", status: "Accepted" },
        { ...submittedMatch, id: "m-2", status: "Accepted", submitterUserId: "user-3" },
      ]),
    });
    const broadcastSpy = vi.spyOn(TransportService, "broadcastToOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        offerId: "offer-1",
        deliveredCount: 2,
        skippedBlockedCount: 0,
        messages: [],
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    const broadcastBtn = await screen.findByRole("button", {
      name: /Saada sõnum kõigile reisijatele/i,
    });
    await user.click(broadcastBtn);

    expect(
      await screen.findByText(/Saada üks kohtumise või sõidu teade kõigile 2 kinnitatud reisijale/i)
    ).toBeInTheDocument();

    // Empty submit shows zod validation error
    await user.click(screen.getByRole("button", { name: /Saada kõigile/i }));
    expect(await screen.findByText("Sõnum ei tohi olla tühi")).toBeInTheDocument();

    await user.type(
      screen.getByPlaceholderText(/Kirjuta teade kõigile kinnitatud reisijatele/i),
      "Peatun peauksest paremal"
    );
    await user.click(screen.getByRole("button", { name: /Saada kõigile/i }));

    await waitFor(() => {
      expect(broadcastSpy).toHaveBeenCalledWith(
        "offer-1",
        { content: "Peatun peauksest paremal" },
        "jwt-driver"
      );
    });
    expect(await screen.findByText("Teade saadetud 2 kinnitatud reisijale.")).toBeInTheDocument();
  });

  it("renders Cancelled and Denied match outcomes for non-owners with cancellationReason, read-only chat with counterpartName, and Request again action", async () => {
    const user = userEvent.setup();
    const cancelledMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "match-cancelled-1",
      status: "Cancelled",
      cancellationReason: "Auto läks remonti",
      canCancel: false,
    };
    const deniedMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "match-denied-1",
      status: "Denied",
      canCancel: false,
    };

    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    const getForOfferSpy = vi
      .spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([cancelledMatch]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([submittedMatch]) });

    const reqSpy = vi
      .spyOn(TransportService, "requestForOffer")
      .mockResolvedValue({ ok: true, statusCode: 201, data: submittedMatch });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          adOwnerUserId="driver-1"
          adOwnerName="Jaan Juht"
          isOwner={false}
          isExpired={false}
          defaultCount={3}
          remainingSeats={2}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/^Tühistatud$/i)).toBeInTheDocument();
    expect(screen.getByText(/Auto läks remonti/i)).toBeInTheDocument();

    // Read-only chat drawer opens with populated counterpartName
    await user.click(screen.getByRole("button", { name: /^Vestlus$/i }));
    expect(await screen.findByText("Vestlus: Jaan Juht")).toBeInTheDocument();
    expect(
      screen.getByText(/See sobivus on suletud — uusi sõnumeid ei saa enam saata\./i)
    ).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Sulge vestlus/i }));

    // Request again opens RequestForOfferForm and submits new request
    await user.click(screen.getByRole("button", { name: /^Esita soov uuesti$/i }));
    await user.click(screen.getByRole("button", { name: /^Saada soov$/i }));

    await waitFor(() => {
      expect(reqSpy).toHaveBeenCalledWith(
        "offer-1",
        expect.objectContaining({ personCount: 1, price: 15 }),
        "jwt-passenger"
      );
      expect(getForOfferSpy).toHaveBeenCalledTimes(2);
    });
    expect(await screen.findByText(/^Ootel$/i)).toBeInTheDocument();
    unmount();

    // Denied match on expired or full offer hides Request again and shows notice
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([deniedMatch]),
    });

    const expiredDenied = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          adOwnerUserId="driver-1"
          adOwnerName="Jaan Juht"
          isOwner={false}
          isExpired={true}
          defaultCount={3}
          remainingSeats={2}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/^Keeldutud$/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov uuesti$/i })).not.toBeInTheDocument();
    expect(
      screen.getByText(/See sõit on juba väljunud ega võta enam kohasoove vastu\./i)
    ).toBeInTheDocument();
    expiredDenied.unmount();

    // Future full offer with Denied match hides Request again and shows full notice
    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          adOwnerUserId="driver-1"
          adOwnerName="Jaan Juht"
          isOwner={false}
          isExpired={false}
          defaultCount={3}
          remainingSeats={0}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/^Keeldutud$/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov uuesti$/i })).not.toBeInTheDocument();
    expect(screen.getByText(/See sõidupakkumine on hetkel täis\./i)).toBeInTheDocument();
  });

  it("hides new offer/request form when isExpired is true and surfaces inline ReviewDialog on Completed match", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getForNeed").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: paged([]),
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-1"
          isOwner={false}
          isExpired={true}
          defaultCount={2}
          defaultPrice={10}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    expect(
      await screen.findByText(/See sõidusoov on juba aegunud ega võta enam pakkumisi vastu\./i)
    ).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Tee pakkumine$/i })).not.toBeInTheDocument();
    unmount();

    const completedUnreviewed: TransportMatchModel = {
      ...submittedMatch,
      id: "match-completed-1",
      status: "Completed",
      canCancel: false,
      canReview: true,
      hasReviewed: false,
    };

    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([completedUnreviewed]),
    });
    const reviewSpy = vi.spyOn(ReviewService, "create").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rev-2",
        transportId: "match-completed-1",
        reviewerId: "user-2",
        reviewerName: "Kati Kask",
        revieweeId: "driver-1",
        rating: 5,
        isPublished: false,
        publishedAt: null,
        createdAt: "2026-12-12T00:00:00Z",
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          adOwnerUserId="driver-1"
          adOwnerName="Jaan Juht"
          routeLabel="Tallinn → Tartu"
          isOwner={false}
          isExpired={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Hinda sõitu$/i }));
    await user.click(await screen.findByRole("button", { name: /Saada hinnang/i }));

    await waitFor(() => {
      expect(reviewSpy).toHaveBeenCalledWith(
        { transportId: "match-completed-1", rating: 5, comment: null },
        "jwt-passenger"
      );
    });
    expect(await screen.findByText(/^Hinnatud$/i)).toBeInTheDocument();
  });

  it("auto-computes multi-seat total price in RequestForOfferForm, preserves custom counter-offers, and labels totals on MatchCard", async () => {
    const user = userEvent.setup();
    const multiSeatMatch: TransportMatchModel = {
      ...submittedMatch,
      personCount: 2,
      price: 30,
      canDecide: true,
    };
    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([multiSeatMatch]) });
    const reqSpy = vi
      .spyOn(TransportService, "requestForOffer")
      .mockResolvedValue({ ok: true, statusCode: 201, data: multiSeatMatch });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={4}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));

    const seatsInput = screen.getByLabelText(/Inimeste arv/i);
    const priceInput = screen.getByLabelText(/Pakutav koguhind/i);
    expect(priceInput).toHaveValue(15);
    expect(screen.getByText(/Kuulutuse hind: 15 € \/ koht × 1 = 15 € kokku/i)).toBeInTheDocument();

    await user.clear(seatsInput);
    await user.type(seatsInput, "2");
    expect(priceInput).toHaveValue(30);
    expect(screen.getByText(/Kuulutuse hind: 15 € \/ koht × 2 = 30 € kokku/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Saada soov$/i }));
    await waitFor(() => {
      expect(reqSpy).toHaveBeenCalledWith(
        "offer-1",
        expect.objectContaining({ personCount: 2, price: 30 }),
        "jwt-passenger"
      );
    });

    // ActiveUserMatchCard displays seat count, total price, and per-seat breakdown
    expect(await screen.findByText(/Koguhind:/i)).toBeInTheDocument();
    expect(screen.getByText(/30 € \(15 € \/ koht\)/i)).toBeInTheDocument();
    unmount();

    // Custom counter-offer price is preserved if seat count changes afterward, and owner MatchCard labels total price
    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([multiSeatMatch]) });

    const { unmount: unmountCustom } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={4}
          defaultPrice={15}
          jwt="jwt-passenger-2"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));
    const customPriceInput = screen.getByLabelText(/Pakutav koguhind/i);
    await user.clear(customPriceInput);
    await user.type(customPriceInput, "25");

    const customSeatsInput = screen.getByLabelText(/Inimeste arv/i);
    await user.clear(customSeatsInput);
    await user.type(customSeatsInput, "3");
    expect(customPriceInput).toHaveValue(25);

    await user.click(screen.getByRole("button", { name: /^Saada soov$/i }));
    await waitFor(() => {
      expect(reqSpy).toHaveBeenLastCalledWith(
        "offer-1",
        expect.objectContaining({ personCount: 3, price: 25 }),
        "jwt-passenger-2"
      );
    });
    unmountCustom();

    vi.spyOn(TransportService, "getForOffer").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: paged([multiSeatMatch]),
    });
    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={4}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/Koguhind:/i)).toBeInTheDocument();
    expect(screen.getByText(/30 € \(15 € \/ koht\)/i)).toBeInTheDocument();
  });

  it("groups owner matches into Pending Requests (pinned at top), Confirmed Passengers with seat summary, and History", async () => {
    const pendingMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "m-pending",
      status: "Submitted",
      canDecide: true,
      submitter: { ...submittedMatch.submitter!, firstName: "Ootel", lastName: "Reisija" },
    };
    const confirmedMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "m-accepted",
      status: "Accepted",
      personCount: 2,
      canDecide: false,
      submitter: { ...submittedMatch.submitter!, firstName: "Kinnitatud", lastName: "Reisija" },
    };
    const historyMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "m-denied",
      status: "Denied",
      canDecide: false,
      canCancel: false,
      submitter: { ...submittedMatch.submitter!, firstName: "Keeldutud", lastName: "Reisija" },
    };

    vi.spyOn(TransportService, "getForOffer").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: paged([pendingMatch, confirmedMatch, historyMatch]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={4}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    const pendingHeading = await screen.findByText("Ootel taotlused");
    const confirmedHeading = screen.getByText("Kinnitatud reisijad");
    const historyHeading = screen.getByText("Ajalugu");
    expect(screen.getByText("2 / 4 kohta kinnitatud")).toBeInTheDocument();

    expect(
      pendingHeading.compareDocumentPosition(confirmedHeading) & Node.DOCUMENT_POSITION_FOLLOWING
    ).toBeTruthy();
    expect(
      confirmedHeading.compareDocumentPosition(historyHeading) & Node.DOCUMENT_POSITION_FOLLOWING
    ).toBeTruthy();
  });

  it("renders Add to Calendar and Share Trip Status actions on accepted matches", async () => {
    const user = userEvent.setup();
    const acceptedMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "match-accepted-1",
      status: "Accepted",
      canCancel: true,
    };

    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([acceptedMatch]),
    });
    const shareSpy = vi.spyOn(TransportService, "createOrGetShareLink").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        token: "ad-tok-1",
        sharePath: "/trip/ad-tok-1",
        shareUrl: "https://rideshare.ee/trip/ad-tok-1",
        expiresAtUtc: "2026-12-21T10:00:00Z",
        createdAtUtc: "2026-12-19T10:00:00Z",
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          startAt="2026-12-20T10:00:00Z"
          routeInfo={{
            originCity: "Tallinn",
            destinationCity: "Tartu",
            startAt: "2026-12-20T10:00:00Z",
            deepLinkPath: "/transportoffers/offer-1",
          }}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByRole("button", { name: /^Lisa kalendrisse$/i })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Jaga sõidu staatust$/i }));

    await waitFor(() => {
      expect(shareSpy).toHaveBeenCalledWith("match-accepted-1", "jwt-passenger");
    });
    expect(await screen.findByRole("textbox", { name: /Sõidu turvalink/i })).toHaveValue(
      `${window.location.origin}/trip/ad-tok-1`
    );
  });

  it("supports disputing a no-show from MatchCard and displays disputed badge", async () => {
    const user = userEvent.setup();
    const noShowMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "m-noshow-dispute",
      status: "NoShow",
      noShowReason: "Driver did not arrive",
      canDecide: false,
      canCancel: false,
      canDisputeNoShow: true,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
    };
    const disputedMatch: TransportMatchModel = {
      ...noShowMatch,
      canDisputeNoShow: false,
      hasDisputedNoShow: true,
    };

    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([noShowMatch]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([disputedMatch]) });

    const disputeSpy = vi.spyOn(TransportService, "disputeNoShow").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: disputedMatch,
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={4}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Vaidlustan mitteilmumise$/i }));
    await user.type(
      await screen.findByPlaceholderText(/Selgita, mis juhtus/i),
      "Ootasin peatuses 15 minutit"
    );
    await user.click(screen.getByRole("button", { name: /^Esita vaie$/i }));

    await waitFor(() => {
      expect(disputeSpy).toHaveBeenCalledWith(
        "m-noshow-dispute",
        "jwt-driver",
        "Ootasin peatuses 15 minutit"
      );
    });
    expect(await screen.findByText("Mitteilmumine vaidlustatud")).toBeInTheDocument();
  });

  it("shows inline email verification banner with one-click resend and preserves form state on 403 email_verification_required", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([submittedMatch]) });

    const reqSpy = vi
      .spyOn(TransportService, "requestForOffer")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 403,
        errorCode: "email_verification_required",
        messages: ["You must verify your email address before requesting a seat."],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: submittedMatch,
      });

    const resendSpy = vi.spyOn(AccountService, "resendConfirmationEmail").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["Verification email sent."] },
    });

    const scrollSpy = vi.fn();
    Element.prototype.scrollIntoView = scrollSpy;

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-unverified"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));
    const notesInput = await screen.findByLabelText(/Lisainfo/i);
    await user.type(notesInput, "Võtan ühe seljakoti kaasa");
    await user.click(screen.getByRole("button", { name: /^Saada soov$/i }));

    expect(
      await screen.findByText(/Palun kinnita enne sõitude lisamist või broneerimist oma e-posti/i)
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(scrollSpy).toHaveBeenCalledWith({ behavior: "smooth", block: "nearest" });
    });
    // Form remains open with entered values intact
    expect(screen.getByLabelText(/Lisainfo/i)).toHaveValue("Võtan ühe seljakoti kaasa");

    await user.click(screen.getByRole("button", { name: /Saada kinnituskiri uuesti/i }));
    await waitFor(() => {
      expect(resendSpy).toHaveBeenCalledWith("jwt-unverified");
    });
    expect(
      await screen.findByText(/Kinnituskiri saadetud! Palun kontrolli oma postkasti/i)
    ).toBeInTheDocument();

    // Retry submit after verifying email -> succeeds with preserved form value
    await user.click(screen.getByRole("button", { name: /^Saada soov$/i }));
    await waitFor(() => {
      expect(reqSpy).toHaveBeenCalledTimes(2);
    });
    expect(reqSpy).toHaveBeenLastCalledWith(
      "offer-1",
      expect.objectContaining({ description: "Võtan ühe seljakoti kaasa" }),
      "jwt-unverified"
    );
  });

  it("allows passenger to edit a Submitted seat request in place with pre-populated fields and preserves chat", async () => {
    const user = userEvent.setup();
    const initialSubmitted: TransportMatchModel = {
      ...submittedMatch,
      personCount: 2,
      price: 25,
      description: "Ülemiste peatus",
    };
    const updatedSubmitted: TransportMatchModel = {
      ...initialSubmitted,
      personCount: 3,
      price: 35,
      description: "Lennujaama peatus",
    };

    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([initialSubmitted]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([updatedSubmitted]) });

    const updateSpy = vi.spyOn(TransportService, "updateRequest").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: updatedSubmitted,
    });
    const cancelSpy = vi.spyOn(TransportService, "cancel");

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={4}
          remainingSeats={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText("Ülemiste peatus")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Muuda taotlust$/i }));

    const seatsInput = screen.getByLabelText(/Inimeste arv/i);
    const priceInput = screen.getByLabelText(/Pakutav koguhind/i);
    const notesInput = screen.getByLabelText(/Lisainfo/i);

    expect(seatsInput).toHaveValue(2);
    expect(priceInput).toHaveValue(25);
    expect(notesInput).toHaveValue("Ülemiste peatus");

    await user.clear(seatsInput);
    await user.type(seatsInput, "3");
    // Custom price stays 25 until explicitly changed
    expect(priceInput).toHaveValue(25);
    await user.clear(priceInput);
    await user.type(priceInput, "35");
    await user.clear(notesInput);
    await user.type(notesInput, "Lennujaama peatus");

    await user.click(screen.getByRole("button", { name: /^Salvesta muudatused$/i }));

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        "match-1",
        {
          personCount: 3,
          price: 35,
          description: "Lennujaama peatus",
        },
        "jwt-passenger"
      );
    });
    expect(cancelSpy).not.toHaveBeenCalled();
    expect(await screen.findByText(/Sõidusoov on uuendatud\./i)).toBeInTheDocument();
    expect(screen.getByText("Lennujaama peatus")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^Vestlus$/i })).toBeInTheDocument();
  });

  it("enforces remaining-seat limit, surfaces 409 conflicts on request edit, and hides Edit on Accepted or expired matches", async () => {
    const user = userEvent.setup();
    const pendingMatch: TransportMatchModel = {
      ...submittedMatch,
      personCount: 1,
      price: 15,
      description: "Algne märkus",
    };

    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([pendingMatch]),
    });
    const updateSpy = vi.spyOn(TransportService, "updateRequest").mockResolvedValueOnce({
      ok: false,
      statusCode: 409,
      messages: ["Not enough available seats on this ride offer."],
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={4}
          remainingSeats={2}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Muuda taotlust$/i }));
    const seatsInput = screen.getByLabelText(/Inimeste arv/i);

    // Client-side validation rejects exceeding remainingSeats (2)
    await user.clear(seatsInput);
    await user.type(seatsInput, "3");
    await user.click(screen.getByRole("button", { name: /^Salvesta muudatused$/i }));
    expect(await screen.findByText(/Maksimaalselt 2 kohta/i)).toBeInTheDocument();
    expect(updateSpy).not.toHaveBeenCalled();

    // Valid seat count hitting server-side 409 Conflict surfaces error and keeps form open
    await user.clear(seatsInput);
    await user.type(seatsInput, "2");
    await user.click(screen.getByRole("button", { name: /^Salvesta muudatused$/i }));

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledTimes(1);
    });
    expect(
      await screen.findByText(/Not enough available seats on this ride offer\./i)
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^Salvesta muudatused$/i })).toBeInTheDocument();
    unmount();

    // Accepted match does not expose Edit button
    vi.spyOn(TransportService, "getForOffer").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: paged([{ ...pendingMatch, status: "Accepted" }]),
    });
    const { unmount: unmountAccepted } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={4}
          remainingSeats={2}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );
    expect(await screen.findByText(/^Kinnitatud$/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Muuda taotlust$/i })).not.toBeInTheDocument();
    unmountAccepted();

    // Expired offer does not expose Edit button
    vi.spyOn(TransportService, "getForOffer").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: paged([pendingMatch]),
    });
    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          isExpired={true}
          defaultCount={4}
          remainingSeats={2}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );
    expect(await screen.findByText(/^Ootel$/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Muuda taotlust$/i })).not.toBeInTheDocument();
  });

  it("shows Rate ride on MatchCard immediately after confirming completion and updates in place to Reviewed on ReviewDialog submit", async () => {
    const user = userEvent.setup();
    const acceptedPast: TransportMatchModel = {
      ...submittedMatch,
      id: "match-owner-complete-1",
      status: "Accepted",
      canDecide: false,
      canCancel: false,
      canComplete: true,
      canReview: false,
      hasReviewed: false,
    };
    const completedReviewable: TransportMatchModel = {
      ...acceptedPast,
      status: "Completed",
      canComplete: false,
      canReview: true,
      hasReviewed: false,
    };

    vi.spyOn(TransportService, "getForNeed")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([acceptedPast]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([completedReviewable]) });
    const completeSpy = vi
      .spyOn(TransportService, "complete")
      .mockResolvedValue({ ok: true, statusCode: 200, data: completedReviewable });
    const reviewSpy = vi.spyOn(ReviewService, "create").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rev-owner-1",
        transportId: "match-owner-complete-1",
        reviewerId: "user-1",
        reviewerName: "Jaan Tamm",
        revieweeId: "user-2",
        rating: 5,
        comment: "Väga täpne juht",
        isPublished: false,
        publishedAt: null,
        createdAt: "2026-12-13T00:00:00Z",
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-1"
          routeLabel="Tallinn → Tartu"
          isOwner={true}
          isExpired={true}
          defaultCount={1}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(
      await screen.findByRole("button", { name: /^Kinnita sõit tehtuks$/i })
    ).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Hinda sõitu$/i })).not.toBeInTheDocument();
    expect(screen.queryByText(/^Hinnatud$/i)).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Kinnita sõit tehtuks$/i }));
    await waitFor(() => {
      expect(completeSpy).toHaveBeenCalledWith("match-owner-complete-1", "jwt-passenger");
    });

    expect(
      await screen.findByText(/Sõit on märgitud lõpetatuks\. Saad nüüd kaaslasele hinnangu anda\./i)
    ).toBeInTheDocument();
    const rateBtn = await screen.findByRole("button", { name: /^Hinda sõitu$/i });
    await user.click(rateBtn);

    const dialog = await screen.findByRole("dialog");
    expect(dialog).toHaveTextContent("Kati Kask");
    expect(dialog).toHaveTextContent("Tallinn → Tartu");

    await user.type(within(dialog).getByLabelText(/Kommentaar/i), "Väga täpne juht");
    await user.click(within(dialog).getByRole("button", { name: /Saada hinnang/i }));

    await waitFor(() => {
      expect(reviewSpy).toHaveBeenCalledWith(
        { transportId: "match-owner-complete-1", rating: 5, comment: "Väga täpne juht" },
        "jwt-passenger"
      );
    });

    expect(await screen.findByText(/Aitäh! Sinu hinnang on salvestatud\./i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Hinda sõitu$/i })).not.toBeInTheDocument();
    expect(screen.getByText(/^Hinnatud$/i)).toBeInTheDocument();
  });

  it("supports one-tap ride-day check-in chips, delay presets, SignalR counterpart updates, and read-only guard after completion", async () => {
    const user = userEvent.setup();
    const activeMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "match-checkin-1",
      transportNeedId: "need-chk-1",
      transportOfferId: "offer-chk-1",
      status: "Accepted",
      canDecide: false,
      canCancel: true,
      canConfirmAttendance: true,
      canCheckIn: true,
      driverCheckIn: { status: "None", delayMinutes: null, updatedAtUtc: null },
      passengerCheckIn: { status: "None", delayMinutes: null, updatedAtUtc: null },
    };

    const afterOnTheWay: TransportMatchModel = {
      ...activeMatch,
      passengerCheckIn: {
        status: "OnTheWay",
        delayMinutes: null,
        updatedAtUtc: "2026-12-13T16:00:00Z",
      },
    };

    const afterRunningLate: TransportMatchModel = {
      ...activeMatch,
      passengerCheckIn: {
        status: "RunningLate",
        delayMinutes: null,
        updatedAtUtc: "2026-12-13T16:05:00Z",
      },
    };

    const afterRunningLate15: TransportMatchModel = {
      ...activeMatch,
      passengerCheckIn: {
        status: "RunningLate",
        delayMinutes: 15,
        updatedAtUtc: "2026-12-13T16:06:00Z",
      },
    };

    vi.spyOn(TransportService, "getForNeed").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([activeMatch]),
    });

    const checkInSpy = vi
      .spyOn(TransportService, "checkIn")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: afterOnTheWay })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: afterRunningLate })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: afterRunningLate15 });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-chk-1"
          routeLabel="Tallinn → Tartu"
          isOwner={true}
          defaultCount={1}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    const onTheWayChip = await screen.findByRole("button", { name: /^Olen teel$/i });
    await user.click(onTheWayChip);

    await waitFor(() => {
      expect(checkInSpy).toHaveBeenNthCalledWith(
        1,
        "match-checkin-1",
        { status: "OnTheWay", delayMinutes: null },
        "jwt-passenger"
      );
    });

    await user.click(screen.getByRole("button", { name: /^Hilinen$/i }));
    await waitFor(() => {
      expect(checkInSpy).toHaveBeenNthCalledWith(
        2,
        "match-checkin-1",
        { status: "RunningLate", delayMinutes: null },
        "jwt-passenger"
      );
    });

    act(() => {
      mockRealtime.emitRideCheckIn({
        transportId: "match-checkin-1",
        transportNeedId: "need-chk-1",
        transportOfferId: "offer-chk-1",
        participantRole: "Driver",
        actorUserId: "user-drv",
        status: "ArrivedAtPickup",
        delayMinutes: null,
        updatedAtUtc: "2026-12-13T16:06:00Z",
      });
    });

    expect(await screen.findByText(/Juht: Pealevõtmiskohas/i)).toBeInTheDocument();

    await user.click(await screen.findByRole("button", { name: /^\+15 min$/i }));
    await waitFor(() => {
      expect(checkInSpy).toHaveBeenNthCalledWith(
        3,
        "match-checkin-1",
        { status: "RunningLate", delayMinutes: 15 },
        "jwt-passenger"
      );
    });

    vi.spyOn(TransportService, "getForNeed").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: paged([
        {
          ...afterRunningLate15,
          status: "Completed",
          canConfirmAttendance: false,
          canCheckIn: false,
        },
      ]),
    });

    act(() => {
      mockRealtime.emitMatchStatus({
        transportId: "match-checkin-1",
        transportNeedId: "need-chk-1",
        transportOfferId: "offer-chk-1",
        status: "Completed",
        occurredAtUtc: "2026-12-13T17:00:00Z",
      });
    });

    await waitFor(() => {
      expect(screen.queryByRole("button", { name: /^Olen teel$/i })).not.toBeInTheDocument();
      expect(screen.queryByRole("button", { name: /^Pealevõtmiskohas$/i })).not.toBeInTheDocument();
    });
  });

  it("displays localized schedule conflict error when accept fails with 409 schedule_conflict", async () => {
    const user = userEvent.setup();
    const ownerViewMatch: TransportMatchModel = {
      ...submittedMatch,
      canDecide: true,
    };
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([ownerViewMatch]),
    });
    vi.spyOn(TransportService, "accept").mockResolvedValue({
      ok: false,
      statusCode: 409,
      errorCode: "schedule_conflict",
      messages: ["You already have an accepted ride overlapping this departure time."],
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Kinnita$/i }));

    expect(
      await screen.findByText(/ühel osapoolel on sellel väljumisajal juba teine kinnitatud sõit/i)
    ).toBeInTheDocument();
  });

  it("displays localized Instant Book ScheduleConflict fallback notice when passenger has overlapping ride", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([submittedMatch]) });
    vi.spyOn(TransportService, "requestForOffer").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        ...submittedMatch,
        status: "Submitted",
        instantBookFallback: true,
        instantBookFallbackReason: "ScheduleConflict",
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          instantBookEnabled={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Kiirbroneeri$/i }));
    await user.click(screen.getByRole("button", { name: /^Broneeri kohe$/i }));

    expect(
      await screen.findByText(/sul on sellel väljumisajal juba teine kinnitatud sõit/i)
    ).toBeInTheDocument();
  });

  it("renders response deadline badge on Submitted matches from decisionCutoffAtUtc without hardcoded cutoff math", async () => {
    const ownerPendingMatch: TransportMatchModel = {
      ...submittedMatch,
      id: "match-deadline-1",
      status: "Submitted",
      canDecide: true,
      decisionCutoffAtUtc: "2099-12-20T09:00:00Z",
    };

    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([ownerPendingMatch]),
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-owner"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/Vasta hiljemalt/i)).toBeInTheDocument();
    unmount();

    // Submitter view shows expiry deadline badge as well
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([{ ...ownerPendingMatch, canDecide: false }]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          defaultCount={3}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/Aegub/i)).toBeInTheDocument();
  });

  it("allows non-owner without active match to join and leave waitlist on a full offer", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([]),
    });
    const joinSpy = vi.spyOn(TransportService, "joinOfferWaitlist").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "wl-1",
        transportOfferId: "offer-1",
        userId: "user-2",
        requestedSeats: 1,
        createdAt: "2026-12-15T12:00:00Z",
      },
    });
    const leaveSpy = vi.spyOn(TransportService, "leaveOfferWaitlist").mockResolvedValue({
      ok: true,
      statusCode: 204,
      data: undefined,
    });
    const onMatchesChanged = vi.fn();

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          isExpired={false}
          defaultCount={2}
          remainingSeats={0}
          defaultPrice={15}
          isOnWaitlist={false}
          jwt="jwt-passenger"
          onMatchesChanged={onMatchesChanged}
        />
      </MemoryRouter>
    );

    const joinBtn = await screen.findByTestId("offer-waitlist-toggle");
    expect(joinBtn).toHaveTextContent(/Teavita mind, kui koht vabaneb/i);

    await user.click(joinBtn);
    await waitFor(() =>
      expect(joinSpy).toHaveBeenCalledWith("offer-1", "jwt-passenger", { requestedSeats: 1 })
    );
    expect(onMatchesChanged).toHaveBeenCalled();
    expect(await screen.findByTestId("offer-waitlist-toggle")).toHaveTextContent(
      /Lahku ootenimekirjast/i
    );

    await user.click(screen.getByTestId("offer-waitlist-toggle"));
    await waitFor(() => expect(leaveSpy).toHaveBeenCalledWith("offer-1", "jwt-passenger"));
    expect(await screen.findByTestId("offer-waitlist-toggle")).toHaveTextContent(
      /Teavita mind, kui koht vabaneb/i
    );
  });

  it("hides waitlist toggle when non-owner already has an active match and shows waitlist demand count to owner", async () => {
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([submittedMatch]),
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          isExpired={false}
          defaultCount={2}
          remainingSeats={0}
          defaultPrice={15}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await screen.findByText(/Sinu esitatud soov/i);
    expect(screen.queryByTestId("offer-waitlist-toggle")).not.toBeInTheDocument();
    unmount();

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={true}
          isExpired={false}
          defaultCount={2}
          remainingSeats={0}
          waitlistCount={3}
          defaultPrice={15}
          jwt="jwt-owner"
        />
      </MemoryRouter>
    );

    const demandChip = await screen.findByTestId("offer-waitlist-demand");
    expect(demandChip).toHaveTextContent(/3 inimest ootenimekirjas/i);
  });

  it("allows linking an existing active ride offer or falling back to a one-off counter-offer", async () => {
    vi.spyOn(TransportService, "getForNeed")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([]) })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: paged([submittedMatch]) });

    vi.spyOn(TransportService, "getMyActiveOffers").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([
        {
          id: "offer-full",
          startLocationCity: "Tallinn",
          destinationLocationCity: "Pärnu",
          personSeatCount: 3,
          remainingSeatCount: 1,
          price: 10,
          acceptedPaymentMethods: ["Cash"],
          isTransportNeed: false,
          startAt: "2026-12-20T10:00:00Z",
          createdAt: "2026-12-16T10:00:00Z",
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
        {
          id: "offer-eligible",
          startLocationCity: "Tallinn",
          destinationLocationCity: "Tartu",
          personSeatCount: 4,
          remainingSeatCount: 3,
          price: 12,
          acceptedPaymentMethods: ["Cash", "BankTransfer"],
          isTransportNeed: false,
          startAt: "2026-12-21T09:00:00Z",
          createdAt: "2026-12-16T10:00:00Z",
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
      ]),
    });

    const offerSpy = vi
      .spyOn(TransportService, "offerForNeed")
      .mockResolvedValue({ ok: true, statusCode: 201, data: submittedMatch });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-1"
          isOwner={false}
          defaultCount={2}
          defaultPrice={15}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    fireEvent.click(await screen.findByRole("button", { name: /^Tee pakkumine$/i }));

    // Auto-selects the first eligible active offer and hides inline vehicle/price fields
    expect(screen.getByText(/12 €.*3 vaba kohta alles/i)).toBeInTheDocument();
    expect(screen.queryByLabelText(/Registrinumber/i)).not.toBeInTheDocument();

    // Open dropdown to verify under-capacity offer is disabled and one-off fallback is available
    const offerSelect = screen.getByRole("combobox", { name: /Kasutatav sõidupakkumine/i });
    fireEvent.mouseDown(offerSelect);
    const listbox = await screen.findByRole("listbox");
    const underCapacityOption = within(listbox).getByRole("option", {
      name: /Tallinn → Pärnu.*pole piisavalt kohti/i,
    });
    expect(underCapacityOption).toHaveAttribute("aria-disabled", "true");

    // Switch to one-off counter-offer -> vehicle/seat/price inputs reappear
    fireEvent.click(within(listbox).getByRole("option", { name: /Loo ühekordne vastupakkumine/i }));
    const plateInput = await screen.findByLabelText(/Registrinumber/i);
    expect(plateInput).toBeInTheDocument();

    // Enter invalid one-off values (overlong plate + cleared numeric fields -> NaN)
    fireEvent.change(plateInput, { target: { value: "X".repeat(40) } });
    fireEvent.change(screen.getByLabelText(/Vabade kohtade arv/i), { target: { value: "" } });
    fireEvent.change(screen.getByLabelText(/Hind/i), { target: { value: "" } });

    // Switch back to the eligible existing offer and submit — stale hidden values must not block submission
    fireEvent.mouseDown(screen.getByRole("combobox", { name: /Kasutatav sõidupakkumine/i }));
    const listbox2 = await screen.findByRole("listbox");
    fireEvent.click(
      within(listbox2).getByRole("option", { name: /Tallinn → Tartu.*3 vaba kohta/i })
    );
    expect(screen.queryByLabelText(/Registrinumber/i)).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: /^Saada pakkumine$/i }));
    await waitFor(() => {
      expect(offerSpy).toHaveBeenCalledWith(
        "need-1",
        { existingOfferId: "offer-eligible" },
        "jwt-driver"
      );
    });
  }, 30000);

  it("renders passenger identity, profile link, contact details, reliability, and stop manifest on the offer page for a linked existing-offer match", async () => {
    const linkedMatch: TransportMatchModel = {
      id: "match-linked-524",
      transportNeedId: "need-524",
      transportOfferId: "offer-524",
      submitterUserId: "passenger-524",
      status: "Accepted",
      createdAt: "2026-12-16T10:00:00Z",
      personCount: 2,
      availableSeatCount: 3,
      price: 14,
      acceptedPaymentMethods: ["Cash"],
      contactUnlocked: true,
      priorCompletedRidesWithViewer: 2,
      matchedPickupStop: {
        orderIndex: -1,
        city: "Tallinn",
        address: "Viru 1",
        isRouteOrigin: true,
        isRouteDestination: false,
      },
      matchedDropoffStop: {
        stopId: "stop-paide",
        orderIndex: 0,
        city: "Paide",
        address: "Keskväljak 5",
        estimatedOffsetMinutes: 60,
        isRouteOrigin: false,
        isRouteDestination: false,
      },
      submitter: {
        firstName: "Liis",
        lastName: "Reisija",
        email: "liis.reisija@rideshare.ee",
        phoneNumber: "+372 5240 0001",
        contactUnlocked: true,
        emailConfirmed: true,
        reviewCount: 4,
        averageRating: 4.8,
        driverReviewCount: 0,
        passengerReviewCount: 4,
        passengerAverageRating: 4.8,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 5,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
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
    };

    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([linkedMatch]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-524"
          adOwnerUserId="driver-524"
          adOwnerName="Mati Autojuht"
          isOwner={true}
          defaultCount={3}
          remainingSeats={1}
          defaultPrice={14}
          startLocation={{
            id: "loc-start-524",
            country: "Estonia",
            city: "Tallinn",
            address: "Viru 1",
          }}
          destinationLocation={{
            id: "loc-dest-524",
            country: "Estonia",
            city: "Tartu",
            address: "Raekoja 1",
          }}
          stopLocations={[
            {
              id: "stop-paide",
              orderIndex: 0,
              city: "Paide",
              address: "Keskväljak 5",
              estimatedOffsetMinutes: 60,
            },
          ]}
          jwt="jwt-driver"
        />
      </MemoryRouter>
    );

    const passengerLink = await screen.findByRole("link", { name: "Liis Reisija" });
    expect(passengerLink).toHaveAttribute("href", "/users/passenger-524");
    expect(screen.getByRole("link", { name: "liis.reisija@rideshare.ee" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "+372 5240 0001" })).toBeInTheDocument();

    // Stop-by-stop passenger manifest shows the passenger boarding at Tallinn and alighting at Paide
    expect(screen.getByText(/\+2 peale: Liis Reisija \(2\)/i)).toBeInTheDocument();
    expect(screen.getByText(/-2 maha: Liis Reisija \(2\)/i)).toBeInTheDocument();

    // Driver identity must not appear as the passenger on their own offer listing
    expect(screen.queryByText(/Mati Autojuht/i)).not.toBeInTheDocument();
  });
});
