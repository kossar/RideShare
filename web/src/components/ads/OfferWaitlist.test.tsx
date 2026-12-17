import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { TransportMatchModel } from "../../api/types";
import { TransportService } from "../../services/TransportService";
import RideMatchingSection from "./RideMatchingSection";

const emptyMatches = {
  items: [] as TransportMatchModel[],
  page: 1,
  pageSize: 20,
  totalCount: 0,
  totalPages: 1,
  hasMore: false,
};

describe("Multi-seat and segment-level offer waitlist", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it("allows selecting multiple seats when joining waitlist on a full offer and displays requested seats", async () => {
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: emptyMatches,
    });
    const joinSpy = vi.spyOn(TransportService, "joinOfferWaitlist").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "wl-2",
        transportOfferId: "offer-1",
        userId: "user-2",
        requestedSeats: 3,
        createdAt: "2026-12-16T12:00:00Z",
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-1"
          isOwner={false}
          isExpired={false}
          defaultCount={3}
          remainingSeats={0}
          defaultPrice={15}
          isOnWaitlist={false}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    const seatsCombo = await screen.findByRole("combobox", { name: /Vajalikud kohad/i });
    fireEvent.mouseDown(seatsCombo);
    const listbox = await screen.findByRole("listbox");
    expect(within(listbox).getAllByRole("option")).toHaveLength(3);
    fireEvent.click(within(listbox).getByRole("option", { name: /3 kohta/i }));

    fireEvent.click(screen.getByTestId("offer-waitlist-toggle"));
    await waitFor(() =>
      expect(joinSpy).toHaveBeenCalledWith("offer-1", "jwt-passenger", { requestedSeats: 3 })
    );
    expect(await screen.findByText(/Oled ootenimekirjas 3 koha jaoks/i)).toBeInTheDocument();
  });

  it("surfaces waitlist controls inside RequestForOfferForm when a multi-stop segment has 0 remaining seats", async () => {
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: emptyMatches,
    });
    const joinSpy = vi.spyOn(TransportService, "joinOfferWaitlist").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "wl-seg-1",
        transportOfferId: "offer-ms",
        userId: "user-2",
        requestedSeats: 2,
        createdAt: "2026-12-16T12:00:00Z",
      },
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-ms"
          isOwner={false}
          isExpired={false}
          defaultCount={3}
          remainingSeats={0}
          legRemainingSeatCounts={[0, 2]}
          startLocation={{ id: "loc-tallinn", country: "Estonia", city: "Tallinn" }}
          destinationLocation={{ id: "loc-tartu", country: "Estonia", city: "Tartu" }}
          stopLocations={[{ id: "stop-paide", orderIndex: 1, city: "Paide" }]}
          defaultPrice={15}
          isOnWaitlist={false}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    // Even though leg 1 still has 2 seats (isOfferFull=false), default Origin->Destination has 0 seats
    expect(await screen.findByTestId("offer-waitlist-toggle")).toBeInTheDocument();

    // Open the booking form -> waitlist controls appear inside the form for the 0-seat segment
    fireEvent.click(screen.getByRole("button", { name: /Esita soov/i }));
    const formPanel = await screen.findByTestId("form-waitlist-panel");
    const seatsCombo = within(formPanel).getByRole("combobox", { name: /Vajalikud kohad/i });
    fireEvent.mouseDown(seatsCombo);
    const listbox = await screen.findByRole("listbox");
    fireEvent.click(within(listbox).getByRole("option", { name: /2 kohta/i }));

    fireEvent.click(within(formPanel).getByTestId("offer-waitlist-toggle"));
    await waitFor(() =>
      expect(joinSpy).toHaveBeenCalledWith("offer-ms", "jwt-passenger", { requestedSeats: 2 })
    );
    expect(await screen.findByText(/Oled ootenimekirjas 2 koha jaoks/i)).toBeInTheDocument();
  });

  it("surfaces waitlist controls in RequestForOfferForm when desired seats exceed remaining seats and shows initial waitlistRequestedSeats", async () => {
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: emptyMatches,
    });
    const joinSpy = vi.spyOn(TransportService, "joinOfferWaitlist").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "wl-insuf-1",
        transportOfferId: "offer-insuf",
        userId: "user-2",
        requestedSeats: 2,
        createdAt: "2026-12-16T12:00:00Z",
      },
    });
    const leaveSpy = vi.spyOn(TransportService, "leaveOfferWaitlist").mockResolvedValue({
      ok: true,
      statusCode: 204,
      data: undefined,
    });

    const { unmount } = render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-insuf"
          isOwner={false}
          isExpired={false}
          defaultCount={3}
          remainingSeats={1}
          defaultPrice={15}
          isOnWaitlist={false}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    // 1 seat remains -> waitlist is not shown initially
    fireEvent.click(await screen.findByRole("button", { name: /Esita soov/i }));
    expect(screen.queryByTestId("form-waitlist-panel")).not.toBeInTheDocument();

    // Passenger enters 2 seats (> 1 remaining) -> waitlist controls appear defaulted to 2 seats
    const personCountInput = screen.getByLabelText(/Inimeste arv/i);
    fireEvent.change(personCountInput, { target: { value: "2" } });

    const formPanel = await screen.findByTestId("form-waitlist-panel");
    expect(
      within(formPanel).getByText(/Sinu valiku jaoks pole piisavalt vabu kohti \(vaba 1\)/i)
    ).toBeInTheDocument();
    fireEvent.click(within(formPanel).getByTestId("offer-waitlist-toggle"));
    await waitFor(() =>
      expect(joinSpy).toHaveBeenCalledWith("offer-insuf", "jwt-passenger", { requestedSeats: 2 })
    );
    expect(await screen.findByText(/Oled ootenimekirjas 2 koha jaoks/i)).toBeInTheDocument();

    unmount();

    // Reloading while already waitlisted for 2 seats on a partially-open offer shows status & leave button
    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-insuf"
          isOwner={false}
          isExpired={false}
          defaultCount={3}
          remainingSeats={1}
          defaultPrice={15}
          isOnWaitlist={true}
          waitlistRequestedSeats={2}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByText(/Oled ootenimekirjas 2 koha jaoks/i)).toBeInTheDocument();
    fireEvent.click(screen.getByTestId("offer-waitlist-toggle"));
    await waitFor(() => expect(leaveSpy).toHaveBeenCalledWith("offer-insuf", "jwt-passenger"));
  });
});
