import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import type { PublicUserProfileModel, TransportOfferModel } from "../../api/types";
import { setAppLanguage } from "../../i18n";
import { UserService } from "../../services/UserService";
import AdDetailView from "./AdDetailView";

const sampleOffer: TransportOfferModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "offer-trust-1",
  userId: "driver-42",
  createdAt: "2026-12-01T10:00:00Z",
  isOwner: false,
  priorCompletedRidesWithViewer: 0,
  contactUnlocked: false,
  remainingSeatCount: 2,
  activeMatchCount: 0,
  isOnWaitlist: false,
  waitlistCount: 0,
  availableSeatCount: 3,
  price: 14,
  isAd: true,
  startAt: "2027-05-11T10:30:00Z",
  instantBookEnabled: false,
  instantBookVerifiedOnly: false,
  instantBookExcludeRecentNoShows: false,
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
    averageRating: 4.8,
    reviewCount: 2,
    driverAverageRating: 5.0,
    driverReviewCount: 1,
    passengerAverageRating: 4.6,
    passengerReviewCount: 1,
    driverCompletedRidesCount: 5,
    passengerCompletedRidesCount: 1,
    acceptedCancellationCount: 0,
    lateCancellationCount: 0,
  },
};

const sampleTrustProfile: PublicUserProfileModel = {
  id: "driver-42",
  firstName: "Jaan",
  memberSince: "2025-11-15T10:00:00Z",
  emailConfirmed: true,
  completedRidesCount: 6,
  priorCompletedRidesWithViewer: 0,
  driverCompletedRidesCount: 5,
  passengerCompletedRidesCount: 1,
  acceptedCancellationCount: 0,
  lateCancellationCount: 0,
  reliableCompletionRatePercent: 100,
  medianResponseMinutes: 10,
  noShowCount: 1,
  averageRating: 4.8,
  reviewCount: 2,
  driverAverageRating: 5.0,
  driverReviewCount: 1,
  passengerAverageRating: 4.6,
  passengerReviewCount: 1,
  recentReviews: {
    items: [
      {
        id: "rev-1",
        transportId: "tr-1",
        reviewerId: "pas-1",
        reviewerName: "Liis",
        revieweeId: "driver-42",
        revieweeRole: "Driver",
        originCity: "Tallinn",
        destinationCity: "Tartu",
        rating: 5,
        comment: "Väga täpne ja turvaline sõit.",
        isPublished: true,
        publishedAt: "2026-12-01T12:00:00Z",
        createdAt: "2026-12-01T12:00:00Z",
      },
    ],
    page: 1,
    pageSize: 5,
    totalCount: 1,
    totalPages: 1,
    hasMore: false,
  },
};

function renderAdDetailView(jwt?: string | null) {
  return render(
    <MemoryRouter>
      <AdDetailView
        ad={sampleOffer}
        type="offer"
        count={3}
        isExpired={false}
        jwt={jwt}
        deleting={false}
        reportSuccess={false}
        blockSuccess={false}
        onStartEdit={vi.fn()}
        onRequestDelete={vi.fn()}
        onOpenReport={vi.fn()}
        onOpenBlock={vi.fn()}
        onDismissReportSuccess={vi.fn()}
        onDismissBlockSuccess={vi.fn()}
      />
    </MemoryRouter>
  );
}

describe("AdDetailView poster link and inline Trust & Reviews preview", () => {
  afterEach(async () => {
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("links poster name to /users/:id for anonymous visitors and expands inline trust & reviews preview", async () => {
    const user = userEvent.setup();
    const spy = vi.spyOn(UserService, "getPublicProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: sampleTrustProfile,
    });

    renderAdDetailView(null);

    const posterLink = screen.getByRole("link", { name: "Jaan" });
    expect(posterLink).toHaveAttribute("href", "/users/driver-42");
    expect(spy).not.toHaveBeenCalled();

    const toggleButton = screen.getByRole("button", { name: /Usaldus ja hinnangud/i });
    expect(toggleButton).toHaveAttribute("aria-expanded", "false");

    await user.click(toggleButton);

    await waitFor(() => {
      expect(spy).toHaveBeenCalledWith("driver-42", null, 1, 5, expect.any(AbortSignal));
    });

    expect(await screen.findByText("Väga täpne ja turvaline sõit.")).toBeInTheDocument();
    expect(screen.getByText("Tehtud sõite")).toBeInTheDocument();
    expect(screen.getByText("6")).toBeInTheDocument();
    expect(screen.getByText("Mitteilmumisi")).toBeInTheDocument();
    expect(screen.getByText("1")).toBeInTheDocument();
    expect(screen.getByText("Liige alates")).toBeInTheDocument();
    expect(screen.getByText("15.11.2025")).toBeInTheDocument();
    expect(screen.getByText("Liis")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Vaata kogu profiili/i })).toHaveAttribute(
      "href",
      "/users/driver-42"
    );

    // Collapsing and expanding again reuses cached preview without extra fetch
    await user.click(screen.getByRole("button", { name: /Peida usaldus ja hinnangud/i }));
    await user.click(screen.getByRole("button", { name: /Usaldus ja hinnangud/i }));
    expect(spy).toHaveBeenCalledTimes(1);
  });

  it("handles preview error with retry and empty reviews state in EN", async () => {
    await act(async () => {
      await setAppLanguage("en");
    });

    const user = userEvent.setup();
    const spy = vi
      .spyOn(UserService, "getPublicProfile")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Server error"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          ...sampleTrustProfile,
          noShowCount: 0,
          reviewCount: 0,
          recentReviews: {
            items: [],
            page: 1,
            pageSize: 5,
            totalCount: 0,
            totalPages: 0,
            hasMore: false,
          },
        },
      });

    renderAdDetailView(undefined);

    await user.click(screen.getByRole("button", { name: /Trust & reviews/i }));
    expect(await screen.findByText("Server error")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Try again/i }));
    expect(
      await screen.findByText(/This user has not received any written reviews yet\./i)
    ).toBeInTheDocument();
    expect(spy).toHaveBeenCalledTimes(2);
  });
});
