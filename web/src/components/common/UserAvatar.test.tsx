import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import type { TransportAdListModel, TransportOfferModel } from "../../api/types";
import AdDetailView from "../ads/AdDetailView";
import CardContainer from "../card/CardContainer";
import UserAvatar from "./UserAvatar";

describe("UserAvatar and ride avatars", () => {
  it("renders initials fallback when avatarUrl is null and switches to initials on image error", () => {
    const { rerender } = render(<UserAvatar firstName="Mari" lastName="Tamm" avatarUrl={null} />);
    expect(screen.getByText("MT")).toBeInTheDocument();
    expect(screen.queryByRole("img")).not.toBeInTheDocument();

    rerender(
      <UserAvatar firstName="Mari" lastName="Tamm" avatarUrl="/api/uploads/avatars/mari.webp" />
    );
    const img = screen.getByRole("img", { name: "Mari Tamm" });
    expect(img).toHaveAttribute("src", expect.stringContaining("/api/uploads/avatars/mari.webp"));

    fireEvent.error(img);
    expect(screen.getByText("MT")).toBeInTheDocument();
  });

  it("renders poster avatar image and initials fallback in CardContainer", () => {
    const baseAd: TransportAdListModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "offer-1",
      startLocationCity: "Tallinn",
      destinationLocationCity: "Tartu",
      personSeatCount: 3,
      remainingSeatCount: 2,
      price: 12,
      isTransportNeed: false,
      startAt: "2027-01-01T10:00:00Z",
      createdAt: "2026-12-01T10:00:00Z",
      userCanView: true,
      posterFirstName: "Jaan",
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
        <CardContainer transportAd={{ ...baseAd, posterAvatarUrl: null }} />
      </MemoryRouter>
    );
    expect(screen.getByText("J")).toBeInTheDocument();
    expect(screen.queryByRole("img")).not.toBeInTheDocument();

    rerender(
      <MemoryRouter>
        <CardContainer
          transportAd={{ ...baseAd, posterAvatarUrl: "/api/uploads/avatars/jaan.jpg" }}
        />
      </MemoryRouter>
    );
    expect(screen.getByRole("img", { name: "Jaan" })).toHaveAttribute(
      "src",
      expect.stringContaining("/api/uploads/avatars/jaan.jpg")
    );
  });

  it("renders poster avatar and initials fallback in AdDetailView", () => {
    const baseOffer: TransportOfferModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "offer-2",
      userId: "user-2",
      availableSeatCount: 3,
      remainingSeatCount: 3,
      price: 15,
      isAd: true,
      startAt: "2027-01-01T10:00:00Z",
      createdAt: "2026-12-01T10:00:00Z",
      isOwner: false,
      priorCompletedRidesWithViewer: 0,
      contactUnlocked: false,
      activeMatchCount: 0,
      isOnWaitlist: false,
      waitlistCount: 0,
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
      startLocation: { id: "l1", country: "Estonia", city: "Tallinn" },
      destinationLocation: { id: "l2", country: "Estonia", city: "Pärnu" },
      poster: {
        firstName: "Kati",
        lastName: "Kask",
        avatarUrl: "/api/uploads/avatars/kati.png",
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
    };

    render(
      <MemoryRouter>
        <AdDetailView
          ad={baseOffer}
          type="offer"
          count={3}
          isExpired={false}
          deleting={false}
          reportSuccess={false}
          blockSuccess={false}
          onStartEdit={() => {}}
          onRequestDelete={() => {}}
          onOpenReport={() => {}}
          onOpenBlock={() => {}}
          onDismissReportSuccess={() => {}}
          onDismissBlockSuccess={() => {}}
        />
      </MemoryRouter>
    );

    expect(screen.getByRole("img", { name: "Kati Kask" })).toHaveAttribute(
      "src",
      expect.stringContaining("/api/uploads/avatars/kati.png")
    );
  });
});
