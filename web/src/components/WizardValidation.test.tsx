import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { vi } from "vitest";
import { CreateInitialObjects } from "../helpers/CreateInitialObjects";
import {
  locationValidation,
  transportNeedValidation,
  transportOfferValidation,
} from "../validation/schemas";
import AddStepper from "./stepper/AddStepper";
import TransportNeedMainCreateEdit from "./TransportNeedMainCreateEdit";
import TransportOfferMainCreateEdit from "./TransportOfferMainCreateEdit";

describe("Wizard Step 3 validation display & AddStepper double-submit guard", () => {
  it("allows empty default country in locationValidation while rejecting missing city/address or partial coordinates", () => {
    const validWithEmptyCountry = locationValidation({
      ...CreateInitialObjects.initLocation(),
      country: "",
      city: "Tallinn",
      address: "Viru 1",
    });
    expect(validWithEmptyCountry.anyError).toBe(false);
    expect(validWithEmptyCountry.countryError).toBeFalsy();

    const invalidCoords = locationValidation({
      ...CreateInitialObjects.initLocation(),
      country: "",
      city: "Tallinn",
      address: "Viru 1",
      latitude: 59.437,
      longitude: null,
    });
    expect(invalidCoords.anyError).toBe(true);
    expect(invalidCoords.coordinatesError).toBe(true);
  });

  it("renders Zod validation messages for personCount, price, and past startAt in TransportNeedMainCreateEdit", () => {
    const need = {
      ...CreateInitialObjects.initTransportNeed(),
      personCount: 0,
      price: -5,
      startAt: new Date(Date.now() - 3600_000),
    };
    const errors = transportNeedValidation(need);

    expect(errors.anyError).toBe(true);
    expect(errors.personCountError).toBe(true);
    expect(errors.priceError).toBe(true);
    expect(errors.startAtError).toBe(true);

    render(
      <TransportNeedMainCreateEdit
        transportNeed={need}
        setTransportNeed={vi.fn()}
        errors={errors}
      />
    );

    expect(screen.getByText(errors.personCountErrorText)).toBeInTheDocument();
    expect(screen.getByText(errors.priceErrorText!)).toBeInTheDocument();
    expect(screen.getByText(errors.startAtErrorText)).toBeInTheDocument();
  });

  it("renders Zod validation messages for availableSeatCount, price, and past startAt in TransportOfferMainCreateEdit", () => {
    const offer = {
      ...CreateInitialObjects.initTransportOffer(),
      availableSeatCount: 0,
      price: -1,
      startAt: new Date(Date.now() - 3600_000),
    };
    const errors = transportOfferValidation(offer);

    expect(errors.anyError).toBe(true);
    expect(errors.availableSeatCountError).toBe(true);
    expect(errors.priceError).toBe(true);
    expect(errors.startAtError).toBe(true);

    render(
      <TransportOfferMainCreateEdit
        transportOffer={offer}
        setTransportOffer={vi.fn()}
        errors={errors}
      />
    );

    expect(screen.getByText(errors.availableSeatCountErrorText)).toBeInTheDocument();
    expect(screen.getByText(errors.priceErrorText!)).toBeInTheDocument();
    expect(screen.getByText(errors.startAtErrorText)).toBeInTheDocument();
  });

  it("renders visible step labels and prevents double-submit in AddStepper", async () => {
    const user = userEvent.setup();
    let resolveSubmit!: () => void;
    const submitSpy = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          resolveSubmit = resolve;
        })
    );

    render(
      <AddStepper
        steps={["Alguskoht", "Kinnitus"]}
        stepItem={<div>Review Step</div>}
        activeStep={1}
        setActiveStep={vi.fn()}
        submit={submitSpy}
      />
    );

    expect(screen.getByText("Alguskoht")).toBeInTheDocument();
    expect(screen.getAllByText("Kinnitus").length).toBeGreaterThanOrEqual(2);

    const finishButton = screen.getByRole("button", { name: /Lõpeta ja salvesta/i });
    await user.click(finishButton);
    expect(finishButton).toBeDisabled();
    fireEvent.click(finishButton);
    expect(submitSpy).toHaveBeenCalledTimes(1);

    resolveSubmit();
    await waitFor(() => expect(finishButton).not.toBeDisabled());
  });

  it("allows toggling ride preferences in TransportNeedMainCreateEdit and TransportOfferMainCreateEdit", async () => {
    const user = userEvent.setup();
    const setNeed = vi.fn();
    const need = CreateInitialObjects.initTransportNeed();

    render(
      <TransportNeedMainCreateEdit
        transportNeed={need}
        setTransportNeed={setNeed}
        errors={{
          personCountError: false,
          personCountErrorText: "",
          startAtError: false,
          startAtErrorText: "",
          anyError: false,
        }}
      />
    );

    await user.click(screen.getByRole("button", { name: /Suur pagas/i }));
    expect(setNeed).toHaveBeenLastCalledWith(
      expect.objectContaining({
        luggageSize: "Large",
        petsAllowed: null,
        smokingAllowed: null,
        flexiblePickup: null,
      })
    );

    const setOffer = vi.fn();
    const offer = CreateInitialObjects.initTransportOffer();
    render(
      <TransportOfferMainCreateEdit
        transportOffer={offer}
        setTransportOffer={setOffer}
        errors={{
          availableSeatCountError: false,
          availableSeatCountErrorText: "",
          startAtError: false,
          startAtErrorText: "",
          anyError: false,
        }}
      />
    );

    await user.click(screen.getAllByRole("button", { name: /Suitsuvaba/i })[1]);
    expect(setOffer).toHaveBeenLastCalledWith(
      expect.objectContaining({
        smokingAllowed: false,
      })
    );
  });

  it("allows toggling Instant Booking and guardrails in TransportOfferMainCreateEdit", async () => {
    const user = userEvent.setup();
    let currentOffer = CreateInitialObjects.initTransportOffer();
    const setOffer = vi.fn((next) => {
      currentOffer = next;
    });

    const { rerender } = render(
      <TransportOfferMainCreateEdit
        transportOffer={currentOffer}
        setTransportOffer={setOffer}
        errors={{
          availableSeatCountError: false,
          availableSeatCountErrorText: "",
          startAtError: false,
          startAtErrorText: "",
          anyError: false,
        }}
      />
    );

    await user.click(screen.getByRole("switch", { name: /Luba kiirbroneerimine/i }));
    expect(setOffer).toHaveBeenLastCalledWith(
      expect.objectContaining({
        instantBookEnabled: true,
        instantBookVerifiedOnly: false,
        instantBookMinRating: null,
      })
    );

    rerender(
      <TransportOfferMainCreateEdit
        transportOffer={currentOffer}
        setTransportOffer={setOffer}
        errors={{
          availableSeatCountError: false,
          availableSeatCountErrorText: "",
          startAtError: false,
          startAtErrorText: "",
          anyError: false,
        }}
      />
    );

    await user.click(screen.getByRole("checkbox", { name: /Nõua kinnitatud e-posti/i }));
    expect(setOffer).toHaveBeenLastCalledWith(
      expect.objectContaining({
        instantBookEnabled: true,
        instantBookVerifiedOnly: true,
      })
    );

    await user.click(screen.getByRole("combobox", { name: /Reisija minimaalne hinne/i }));
    await user.click(await screen.findByRole("option", { name: "4.5+ tähte" }));
    expect(setOffer).toHaveBeenLastCalledWith(
      expect.objectContaining({
        instantBookEnabled: true,
        instantBookMinRating: 4.5,
      })
    );
  });
});
