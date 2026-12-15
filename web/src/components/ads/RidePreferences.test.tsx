import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import type { TransportAdListModel } from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import CardContainer from "../card/CardContainer";
import RidePreferenceChips from "./RidePreferenceChips";
import RidePreferencesFields from "./RidePreferencesFields";

describe("RidePreferencesFields, RidePreferenceChips, and CardContainer", () => {
  it("toggles and clears structured preferences in RidePreferencesFields", async () => {
    const user = userEvent.setup();
    const handleChange = vi.fn();

    const { rerender } = render(
      <RidePreferencesFields
        value={{
          luggageSize: null,
          petsAllowed: null,
          smokingAllowed: null,
          flexiblePickup: null,
        }}
        onChange={handleChange}
      />
    );

    await user.click(screen.getByRole("button", { name: /Keskmine pagas/i }));
    expect(handleChange).toHaveBeenLastCalledWith({
      luggageSize: "Medium",
      petsAllowed: null,
      smokingAllowed: null,
      flexiblePickup: null,
    });

    rerender(
      <RidePreferencesFields
        value={{
          luggageSize: "Medium",
          petsAllowed: null,
          smokingAllowed: null,
          flexiblePickup: null,
        }}
        onChange={handleChange}
      />
    );

    // Clicking selected chip again clears it back to null
    await user.click(screen.getByRole("button", { name: /Keskmine pagas/i }));
    expect(handleChange).toHaveBeenLastCalledWith({
      luggageSize: null,
      petsAllowed: null,
      smokingAllowed: null,
      flexiblePickup: null,
    });

    await user.click(screen.getByRole("button", { name: /Lemmikloomad lubatud/i }));
    expect(handleChange).toHaveBeenLastCalledWith({
      luggageSize: "Medium",
      petsAllowed: true,
      smokingAllowed: null,
      flexiblePickup: null,
    });

    await user.click(screen.getByRole("button", { name: /Suitsuvaba/i }));
    expect(handleChange).toHaveBeenLastCalledWith({
      luggageSize: "Medium",
      petsAllowed: null,
      smokingAllowed: false,
      flexiblePickup: null,
    });

    await user.click(screen.getByRole("button", { name: /Paindlik pealevõtmine/i }));
    expect(handleChange).toHaveBeenLastCalledWith({
      luggageSize: "Medium",
      petsAllowed: null,
      smokingAllowed: null,
      flexiblePickup: true,
    });
  });

  it("renders chips only for specified preferences and nothing for legacy null ads", () => {
    const { container, rerender } = render(
      <RidePreferenceChips
        preferences={{
          luggageSize: null,
          petsAllowed: null,
          smokingAllowed: null,
          flexiblePickup: null,
        }}
      />
    );
    expect(container).toBeEmptyDOMElement();

    rerender(
      <RidePreferenceChips
        preferences={{
          luggageSize: "Large",
          petsAllowed: false,
          smokingAllowed: false,
          flexiblePickup: true,
        }}
      />
    );
    expect(screen.getByText(/Suur pagas/i)).toBeInTheDocument();
    expect(screen.getByText(/Lemmikloomadeta/i)).toBeInTheDocument();
    expect(screen.getByText(/Suitsuvaba/i)).toBeInTheDocument();
    expect(screen.getByText(/Paindlik pealevõtmine/i)).toBeInTheDocument();
  });

  it("displays structured preference chips on CardContainer and works seamlessly without them", () => {
    const legacyAd: TransportAdListModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "ad-legacy",
      startLocationCity: "Tallinn",
      destinationLocationCity: "Tartu",
      personSeatCount: 2,
      price: 12,
      isTransportNeed: false,
      startAt: "2026-12-20T10:00:00Z",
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
        <AppContextProvider
          value={{ auth: { token: "jwt", firstname: "A", lastname: "B" }, setState: vi.fn() }}
        >
          <CardContainer transportAd={legacyAd} />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(screen.getByText("Tallinn")).toBeInTheDocument();
    expect(screen.queryByText(/Suitsuvaba/i)).not.toBeInTheDocument();

    rerender(
      <MemoryRouter>
        <AppContextProvider
          value={{ auth: { token: "jwt", firstname: "A", lastname: "B" }, setState: vi.fn() }}
        >
          <CardContainer
            transportAd={{
              ...legacyAd,
              luggageSize: "Small",
              petsAllowed: true,
              smokingAllowed: false,
              flexiblePickup: false,
            }}
          />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(screen.getByText(/Väike pagas/i)).toBeInTheDocument();
    expect(screen.getByText(/Lemmikloomad lubatud/i)).toBeInTheDocument();
    expect(screen.getByText(/Suitsuvaba/i)).toBeInTheDocument();
    expect(screen.getByText(/Kindel pealevõtmine/i)).toBeInTheDocument();
  });
});
