import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { vi } from "vitest";
import type { TransportMatchModel } from "../../api/types";
import { TransportService } from "../../services/TransportService";
import RideMatchingSection from "./RideMatchingSection";

const submittedMatch: TransportMatchModel = {
  id: "match-1",
  transportNeedId: "need-1",
  transportOfferId: "offer-1",
  submitterUserId: "user-2",
  status: "Submitted",
  personCount: 2,
  availableSeatCount: 3,
  price: 15,
  description: "Sobib hästi",
  submitter: {
    firstName: "Kati",
    lastName: "Kask",
    email: "kati@rideshare.ee",
    phoneNumber: "+372 5551 2345",
  },
  canDecide: false,
  canCancel: true,
};

describe("RideMatchingSection", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("allows non-owner to submit a seat request and cancel it", async () => {
    const user = userEvent.setup();
    const getSpy = vi
      .spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: [] })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: [submittedMatch] })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: [{ ...submittedMatch, status: "Cancelled", canCancel: false }],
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
      <RideMatchingSection
        type="offer"
        adId="offer-1"
        isOwner={false}
        defaultCount={3}
        defaultPrice={15}
        jwt="jwt-passenger"
      />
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
    const ownerViewMatch: TransportMatchModel = { ...submittedMatch, canDecide: true };

    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: [ownerViewMatch] })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: [{ ...ownerViewMatch, status: "Accepted", canDecide: false }],
      });
    const acceptSpy = vi.spyOn(TransportService, "accept").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...ownerViewMatch, status: "Accepted", canDecide: false },
    });

    render(
      <RideMatchingSection
        type="offer"
        adId="offer-1"
        isOwner={true}
        defaultCount={3}
        defaultPrice={15}
        jwt="jwt-driver"
      />
    );

    expect(await screen.findByText(/Kati Kask/i)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Kinnita$/i }));

    await waitFor(() => {
      expect(acceptSpy).toHaveBeenCalledWith("match-1", "jwt-driver");
    });
    expect(await screen.findByText(/Broneering on kinnitatud/i)).toBeInTheDocument();
  });

  it("allows driver to submit an offer on a need and owner to decline it", async () => {
    const user = userEvent.setup();

    vi.spyOn(TransportService, "getForNeed")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: [] })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: [submittedMatch] });
    const offerSpy = vi
      .spyOn(TransportService, "offerForNeed")
      .mockResolvedValue({ ok: true, statusCode: 201, data: submittedMatch });

    const { unmount } = render(
      <RideMatchingSection
        type="need"
        adId="need-1"
        isOwner={false}
        defaultCount={2}
        defaultPrice={15}
        jwt="jwt-driver"
      />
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

    // Owner declines incoming offer
    vi.spyOn(TransportService, "getForNeed")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: [{ ...submittedMatch, canDecide: true }],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: [{ ...submittedMatch, status: "Denied", canDecide: false, canCancel: false }],
      });
    const declineSpy = vi.spyOn(TransportService, "decline").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...submittedMatch, status: "Denied", canDecide: false, canCancel: false },
    });

    render(
      <RideMatchingSection
        type="need"
        adId="need-1"
        isOwner={true}
        defaultCount={2}
        defaultPrice={15}
        jwt="jwt-passenger"
      />
    );

    await user.click(await screen.findByRole("button", { name: /^Keeldu$/i }));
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
      data: [],
    });

    const { unmount } = render(
      <RideMatchingSection
        type="offer"
        adId="offer-1"
        isOwner={false}
        defaultCount={3}
        remainingSeats={0}
        defaultPrice={15}
        jwt="jwt-passenger"
      />
    );

    expect(await screen.findByText(/See sõidupakkumine on hetkel täis/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov$/i })).not.toBeInTheDocument();
    unmount();

    const onMatchesChanged = vi.fn();
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    render(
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
    );

    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));
    const personCountInput = screen.getByLabelText(/Inimeste arv/i);
    await user.clear(personCountInput);
    await user.type(personCountInput, "2");
    await user.click(screen.getByRole("button", { name: /^Saada soov$/i }));

    expect(await screen.findByText(/Maksimaalselt 1 kohta/i)).toBeInTheDocument();
    expect(onMatchesChanged).not.toHaveBeenCalled();
  });
});
