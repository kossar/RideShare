import { render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { setAppLanguage } from "../../i18n";
import CancelMatchDialog from "./CancelMatchDialog";

describe("CancelMatchDialog", () => {
  afterEach(async () => {
    await setAppLanguage("et");
  });

  it("shows late-cancellation restriction warning for Accepted matches within 24 hours in Estonian and English", async () => {
    const startAtSoon = new Date(Date.now() + 2 * 60 * 60 * 1000).toISOString();

    const { rerender } = render(
      <CancelMatchDialog
        open
        matchStatus="Accepted"
        startAt={startAtSoon}
        onClose={vi.fn()}
        onConfirm={vi.fn()}
      />
    );

    expect(
      await screen.findByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)
    ).toBeInTheDocument();
    expect(screen.getByText(/Korduvad hilised tühistamised/i)).toBeInTheDocument();
    expect(screen.getByText(/ajutise piirangu/i)).toBeInTheDocument();

    await setAppLanguage("en");
    rerender(
      <CancelMatchDialog
        open
        matchStatus="Accepted"
        startAt={startAtSoon}
        onClose={vi.fn()}
        onConfirm={vi.fn()}
      />
    );

    expect(await screen.findByText(/Departure is less than 24 hours away/i)).toBeInTheDocument();
    expect(
      screen.getByText(/Repeated late cancellations.*temporary restriction/i)
    ).toBeInTheDocument();
  });

  it("hides late-cancellation warning when departure is >=24 hours away or match is Submitted", () => {
    const startAtLater = new Date(Date.now() + 30 * 60 * 60 * 1000).toISOString();
    const { rerender } = render(
      <CancelMatchDialog
        open
        matchStatus="Accepted"
        startAt={startAtLater}
        onClose={vi.fn()}
        onConfirm={vi.fn()}
      />
    );

    expect(screen.queryByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)).not.toBeInTheDocument();

    const startAtSoon = new Date(Date.now() + 2 * 60 * 60 * 1000).toISOString();
    rerender(
      <CancelMatchDialog
        open
        matchStatus="Submitted"
        startAt={startAtSoon}
        onClose={vi.fn()}
        onConfirm={vi.fn()}
      />
    );

    expect(screen.queryByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)).not.toBeInTheDocument();
  });
});
