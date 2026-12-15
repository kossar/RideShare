import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, vi } from "vitest";
import { AppContextProvider } from "../context/AppContext";
import TransportNeedCreateEdit from "../containers/transport-needs/TransportNeedCreateEdit";
import TransportOfferCreateEdit from "../containers/transport-offers/TransportOfferCreateEdit";
import { CreateInitialObjects } from "../helpers/CreateInitialObjects";
import { setAppLanguage } from "../i18n";
import { BaseService } from "../services/BaseService";
import type { TransportNeedDraft, TransportOfferDraft } from "../types/adWizardTypes";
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
        instantBookExcludeRecentNoShows: true,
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

  it("keeps personCount and price empty instead of coercing cleared values to 0 in TransportNeedMainCreateEdit", async () => {
    const user = userEvent.setup();
    const initialNeed: TransportNeedDraft = {
      ...CreateInitialObjects.initTransportNeed(),
      personCount: 2,
      price: 15,
      startAt: new Date(Date.now() + 86_400_000),
    };
    const onDraftChange = vi.fn();
    let latestNeed = initialNeed;

    function ControlledNeedHarness() {
      const [need, setNeed] = useState<TransportNeedDraft>(initialNeed);
      return (
        <TransportNeedMainCreateEdit
          transportNeed={need}
          setTransportNeed={(next) => {
            latestNeed = next;
            onDraftChange(next);
            setNeed(next);
          }}
          errors={transportNeedValidation(need)}
        />
      );
    }

    render(<ControlledNeedHarness />);

    const personCountInput = screen.getByRole("spinbutton", {
      name: /Inimeste arv/i,
    }) as HTMLInputElement;
    const priceInput = screen.getByRole("spinbutton", { name: /^Hind$/i }) as HTMLInputElement;

    await user.clear(personCountInput);
    expect(personCountInput.value).toBe("");
    expect(onDraftChange).toHaveBeenLastCalledWith(
      expect.objectContaining({ personCount: undefined })
    );
    const clearedErrors = transportNeedValidation(latestNeed);
    expect(clearedErrors.personCountError).toBe(true);
    expect(clearedErrors.personCountErrorText).toBe("Inimeste arv on kohustuslik");

    await user.type(personCountInput, "3");
    expect(personCountInput.value).toBe("3");
    expect(onDraftChange).toHaveBeenLastCalledWith(expect.objectContaining({ personCount: 3 }));

    await user.clear(priceInput);
    expect(priceInput.value).toBe("");
    expect(onDraftChange).toHaveBeenLastCalledWith(expect.objectContaining({ price: undefined }));
    const clearedPriceErrors = transportNeedValidation(latestNeed);
    expect(clearedPriceErrors.anyError).toBe(false);
    expect(clearedPriceErrors.priceError).toBeFalsy();

    await user.type(priceInput, "0");
    expect(priceInput.value).toBe("0");
    expect(onDraftChange).toHaveBeenLastCalledWith(expect.objectContaining({ price: 0 }));
  });

  it("keeps availableSeatCount and price empty instead of coercing cleared values to 0 in TransportOfferMainCreateEdit", async () => {
    const user = userEvent.setup();
    const initialOffer: TransportOfferDraft = {
      ...CreateInitialObjects.initTransportOffer(),
      availableSeatCount: 4,
      price: 20,
      startAt: new Date(Date.now() + 86_400_000),
    };
    const onDraftChange = vi.fn();
    let latestOffer = initialOffer;

    function ControlledOfferHarness() {
      const [offer, setOffer] = useState<TransportOfferDraft>(initialOffer);
      return (
        <TransportOfferMainCreateEdit
          transportOffer={offer}
          setTransportOffer={(next) => {
            latestOffer = next;
            onDraftChange(next);
            setOffer(next);
          }}
          errors={transportOfferValidation(offer)}
        />
      );
    }

    render(<ControlledOfferHarness />);

    const seatCountInput = screen.getByRole("spinbutton", {
      name: /Vabu kohti/i,
    }) as HTMLInputElement;
    const priceInput = screen.getByRole("spinbutton", { name: /^Hind$/i }) as HTMLInputElement;

    await user.clear(seatCountInput);
    expect(seatCountInput.value).toBe("");
    expect(onDraftChange).toHaveBeenLastCalledWith(
      expect.objectContaining({ availableSeatCount: undefined })
    );
    const clearedErrors = transportOfferValidation(latestOffer);
    expect(clearedErrors.availableSeatCountError).toBe(true);
    expect(clearedErrors.availableSeatCountErrorText).toBe("Kohtade arv on kohustuslik");

    await user.type(seatCountInput, "3");
    expect(seatCountInput.value).toBe("3");
    expect(onDraftChange).toHaveBeenLastCalledWith(
      expect.objectContaining({ availableSeatCount: 3 })
    );

    await user.clear(priceInput);
    expect(priceInput.value).toBe("");
    expect(onDraftChange).toHaveBeenLastCalledWith(expect.objectContaining({ price: undefined }));
    const clearedPriceErrors = transportOfferValidation(latestOffer);
    expect(clearedPriceErrors.anyError).toBe(false);
    expect(clearedPriceErrors.priceError).toBeFalsy();

    await user.type(priceInput, "0");
    expect(priceInput.value).toBe("0");
    expect(onDraftChange).toHaveBeenLastCalledWith(expect.objectContaining({ price: 0 }));
  });
});

describe("Wizard identical start and destination validation", () => {
  afterEach(async () => {
    cleanup();
    vi.restoreAllMocks();
    await setAppLanguage("et");
  });

  it("blocks advancing past destination step in TransportOfferCreateEdit with localized et and en messages", async () => {
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(await screen.findByLabelText(/^Linn/i), "Tallinn");
    await user.type(screen.getByLabelText(/^Aadress/i), "Viru 1");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 2: Enter matching destination (with different case/whitespace)
    await user.type(await screen.findByLabelText(/^Linn/i), " tallinn ");
    await user.type(screen.getByLabelText(/^Aadress/i), " viru 1 ");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    expect(await screen.findByText("Sihtkoht peab erinema alguskohast")).toBeInTheDocument();
    // Still on destination step (vehicle field not rendered)
    expect(screen.queryByLabelText(/Reg number/i)).not.toBeInTheDocument();

    // Verify English localization as well
    await act(async () => {
      await setAppLanguage("en");
    });
    expect(
      await screen.findByText("Destination location must be different from the start location")
    ).toBeInTheDocument();

    // Changing address clears the error and allows advancing
    const addressInput = screen.getByLabelText(/^Address/i);
    await user.clear(addressInput);
    await user.type(addressInput, "Narva mnt 5");
    expect(
      screen.queryByText("Destination location must be different from the start location")
    ).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Next/i }));
    expect(await screen.findByLabelText(/License plate/i)).toBeInTheDocument();
  });

  it("blocks advancing past destination step in TransportNeedCreateEdit when saved location IDs match", async () => {
    vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.startsWith("Locations")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              { id: "loc-1", country: "Eesti", city: "Tallinn", address: "Viru 1" },
              { id: "loc-2", country: "Eesti", city: "Tartu", address: "Raekoja 1" },
            ],
            page: 1,
            pageSize: 50,
            totalCount: 2,
            totalPages: 1,
          },
        };
      }
      return {
        ok: true,
        statusCode: 200,
        data: { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 },
      };
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportNeedCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByDisplayValue("Tallinn");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 2: Pick the exact same saved location chip as start ("Tallinn, Viru 1")
    await user.click(await screen.findByRole("button", { name: "Tallinn, Viru 1" }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    expect(await screen.findByText("Sihtkoht peab erinema alguskohast")).toBeInTheDocument();
    expect(screen.queryByLabelText(/Inimeste arv/i)).not.toBeInTheDocument();

    // Pick Tartu instead and advance
    await user.click(screen.getByRole("button", { name: "Tartu, Raekoja 1" }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    expect(await screen.findByLabelText(/Inimeste arv/i)).toBeInTheDocument();
  });
});
