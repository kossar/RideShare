import { createEvent, fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import type { TransportAdListModel } from "../../api/types";
import CardContainer from "./CardContainer";

const baseAd: TransportAdListModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "offer-keyboard-1",
  startLocationCity: "Tallinn",
  destinationLocationCity: "Tartu",
  personSeatCount: 3,
  remainingSeatCount: 2,
  price: 12,
  isTransportNeed: false,
  startAt: "2027-05-01T10:00:00Z",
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

describe("CardContainer keyboard accessibility", () => {
  it("does not render selectable button semantics when onSelect is omitted", () => {
    render(
      <MemoryRouter>
        <CardContainer transportAd={baseAd} />
      </MemoryRouter>
    );

    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Vaata|View/i })).toBeInTheDocument();
  });

  it("renders accessible button semantics and aria-pressed state when onSelect is provided", () => {
    const onSelect = vi.fn();
    const { rerender } = render(
      <MemoryRouter>
        <CardContainer transportAd={baseAd} selected={false} onSelect={onSelect} />
      </MemoryRouter>
    );

    const cardButton = screen.getByRole("button", { name: /Tallinn.*Tartu.*12 €/i });
    expect(cardButton).toHaveAttribute("tabindex", "0");
    expect(cardButton).toHaveAttribute("aria-pressed", "false");

    rerender(
      <MemoryRouter>
        <CardContainer transportAd={baseAd} selected onSelect={onSelect} />
      </MemoryRouter>
    );

    expect(screen.getByRole("button", { name: /Tallinn.*Tartu.*12 €/i })).toHaveAttribute(
      "aria-pressed",
      "true"
    );
  });

  it("activates onSelect with Enter and Space while preventing Space from scrolling", async () => {
    const user = userEvent.setup();
    const onSelect = vi.fn();

    render(
      <MemoryRouter>
        <CardContainer transportAd={baseAd} selected={false} onSelect={onSelect} />
      </MemoryRouter>
    );

    const cardButton = screen.getByRole("button", { name: /Tallinn.*Tartu.*12 €/i });
    cardButton.focus();
    expect(cardButton).toHaveFocus();

    await user.keyboard("{Enter}");
    expect(onSelect).toHaveBeenCalledTimes(1);

    const spaceEvent = createEvent.keyDown(cardButton, { key: " " });
    fireEvent(cardButton, spaceEvent);
    expect(spaceEvent.defaultPrevented).toBe(true);
    expect(onSelect).toHaveBeenCalledTimes(2);
  });

  it("stops propagation when activating the View link by click or keyboard", async () => {
    const user = userEvent.setup();
    const onSelect = vi.fn();

    render(
      <MemoryRouter>
        <CardContainer transportAd={baseAd} selected={false} onSelect={onSelect} />
      </MemoryRouter>
    );

    const viewLink = screen.getByRole("link", { name: /Vaata|View/i });
    await user.click(viewLink);
    fireEvent.keyDown(viewLink, { key: "Enter" });
    fireEvent.keyDown(viewLink, { key: " " });

    expect(onSelect).not.toHaveBeenCalled();
  });
});
