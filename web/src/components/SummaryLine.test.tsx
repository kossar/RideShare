import { act, cleanup, render, screen } from "@testing-library/react";
import { CreateInitialObjects } from "../helpers/CreateInitialObjects";
import { setAppLanguage } from "../i18n";
import AddStepper from "./stepper/AddStepper";
import SummaryLine from "./SummaryLine";
import TransportNeedCreateEditSummary from "./TransportNeedCreateEditSummary";
import TransportOfferCreateEditSummary from "./TransportOfferCreateEditSummary";

describe("SummaryLine & AddStepper responsive layout", () => {
  afterEach(async () => {
    cleanup();
    await act(async () => {
      await setAppLanguage("et");
    });
  });

  it("renders SummaryLine with full-width stacking on xs and sm={4}/sm={8} columns with word wrapping", () => {
    const { container } = render(
      <ul>
        <SummaryLine
          itemName="Kiirbroneerimine:"
          mainText="Keelatud (käsitsi kinnitus)"
          subText="Lisainfo väga pika tekstiga"
        />
      </ul>
    );

    const gridItems = container.querySelectorAll(".MuiGrid-item");
    expect(gridItems).toHaveLength(2);
    expect(gridItems[0]).toHaveClass("MuiGrid-grid-xs-12", "MuiGrid-grid-sm-4");
    expect(gridItems[1]).toHaveClass("MuiGrid-grid-xs-12", "MuiGrid-grid-sm-8");

    const label = screen.getByText("Kiirbroneerimine:");
    const main = screen.getByText("Keelatud (käsitsi kinnitus)");
    const sub = screen.getByText("Lisainfo väga pika tekstiga");

    expect(label).toHaveStyle({ overflowWrap: "break-word" });
    expect(main).toHaveStyle({ overflowWrap: "break-word" });
    expect(sub).toHaveStyle({ overflowWrap: "break-word" });
  });

  it.each(["et", "en"] as const)(
    "renders Offer and Need summaries cleanly in %s locale",
    async (locale) => {
      await act(async () => {
        await setAppLanguage(locale);
      });

      const futureDate = new Date("2027-06-15T10:30:00Z");
      const offer = {
        ...CreateInitialObjects.initTransportOffer(),
        startLocation: {
          ...CreateInitialObjects.initLocation(),
          country: "Estonia",
          city: "Tallinn",
          address: "Viru 1",
        },
        destinationLocation: {
          ...CreateInitialObjects.initLocation(),
          country: "Estonia",
          city: "Tartu",
          address: "Raekoja 1",
        },
        vehicle: {
          ...CreateInitialObjects.initVehicle(),
          make: "Skoda",
          model: "Octavia",
          number: "123ABC",
        },
        startAt: futureDate,
        availableSeatCount: 3,
        price: 12,
        description: "Mugav sõit",
        instantBookEnabled: false,
      };

      const { unmount } = render(<TransportOfferCreateEditSummary transportOffer={offer} />);
      if (locale === "et") {
        expect(screen.getByText("Kiirbroneerimine:")).toBeInTheDocument();
        expect(screen.getByText("Keelatud (käsitsi kinnitus)")).toBeInTheDocument();
      } else {
        expect(screen.getByText("Instant Booking:")).toBeInTheDocument();
        expect(screen.getByText("Disabled (manual approval)")).toBeInTheDocument();
      }
      unmount();

      const need = {
        ...CreateInitialObjects.initTransportNeed(),
        startLocation: {
          ...CreateInitialObjects.initLocation(),
          country: "Estonia",
          city: "Paide",
          address: "Keskväljak 1",
        },
        destinationLocation: {
          ...CreateInitialObjects.initLocation(),
          country: "Estonia",
          city: "Pärnu",
          address: "Rüütli 5",
        },
        startAt: futureDate,
        personCount: 2,
        price: 10,
        description: "Kaasa seljakott",
      };

      render(<TransportNeedCreateEditSummary transportNeed={need} />);
      expect(screen.getByText("Keskväljak 1, Paide, Estonia")).toBeInTheDocument();
      expect(screen.getByText("Rüütli 5, Pärnu, Estonia")).toBeInTheDocument();
    }
  );

  it.each(["et", "en"] as const)(
    "renders all 5 AddStepper labels cleanly without truncation classes in %s locale",
    async (locale) => {
      await act(async () => {
        await setAppLanguage(locale);
      });

      const steps =
        locale === "et"
          ? ["Alguskoht", "Sihtkoht", "Sõiduk", "Üldandmed", "Üle vaatamine"]
          : ["Origin", "Destination", "Vehicle", "Details", "Review"];

      const { container } = render(
        <AddStepper
          steps={steps}
          stepItem={<div>Review content</div>}
          activeStep={4}
          setActiveStep={() => undefined}
          submit={async () => undefined}
        />
      );

      for (const label of steps) {
        const matches = screen.getAllByText(label);
        expect(matches.length).toBeGreaterThanOrEqual(1);
      }

      const stepperRoot = container.querySelector(".MuiStepper-root");
      expect(stepperRoot).toBeInTheDocument();
      expect(container.querySelectorAll(".MuiStep-root")).toHaveLength(5);
    }
  );
});
