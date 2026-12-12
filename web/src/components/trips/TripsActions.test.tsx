import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SnackbarProvider } from "../../context/SnackbarContext";
import i18n from "../../i18n";
import { TransportService } from "../../services/TransportService";
import AddToCalendarMenu from "./AddToCalendarMenu";
import TripShareDialog from "./TripShareDialog";

describe("AddToCalendarMenu and TripShareDialog", () => {
  afterEach(async () => {
    vi.restoreAllMocks();
    await act(async () => {
      await i18n.changeLanguage("et");
    });
  });

  it("opens calendar menu with Google, Apple, Outlook, and .ics download options", async () => {
    const user = userEvent.setup();
    const openSpy = vi.spyOn(window, "open").mockImplementation(() => null);
    const icsSpy = vi.spyOn(TransportService, "downloadCalendarIcs").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR\r\n",
    });

    const createObjectUrlSpy = vi
      .spyOn(URL, "createObjectURL")
      .mockReturnValue("blob:mock-calendar");
    const revokeObjectUrlSpy = vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
    const anchorClickSpy = vi
      .spyOn(HTMLAnchorElement.prototype, "click")
      .mockImplementation(() => {});

    await act(async () => {
      await i18n.changeLanguage("en");
    });
    render(
      <SnackbarProvider>
        <AddToCalendarMenu
          transportId="tr-1"
          originCity="Tallinn"
          originAddress="Viru 1"
          destinationCity="Tartu"
          destinationAddress="Raekoja 1"
          startAt="2026-12-20T10:00:00Z"
          estimatedMinutes={140}
          deepLinkPath="/transportoffers/offer-1"
          jwt="jwt-123"
        />
      </SnackbarProvider>
    );

    await user.click(screen.getByRole("button", { name: /Add to Calendar/i }));

    await user.click(screen.getByRole("menuitem", { name: /Google Calendar/i }));
    expect(openSpy).toHaveBeenCalledWith(
      expect.stringContaining("https://calendar.google.com/calendar/render"),
      "_blank",
      "noopener,noreferrer"
    );

    await user.click(screen.getByRole("button", { name: /Add to Calendar/i }));
    await user.click(screen.getByRole("menuitem", { name: /Outlook Calendar/i }));
    expect(openSpy).toHaveBeenCalledWith(
      expect.stringContaining("https://outlook.live.com/calendar/0/action/compose"),
      "_blank",
      "noopener,noreferrer"
    );

    await user.click(screen.getByRole("button", { name: /Add to Calendar/i }));
    await user.click(screen.getByRole("menuitem", { name: /Apple Calendar \(\.ics\)/i }));

    await waitFor(() => {
      expect(icsSpy).toHaveBeenCalledWith("tr-1", "jwt-123");
      expect(createObjectUrlSpy).toHaveBeenCalled();
      expect(anchorClickSpy).toHaveBeenCalled();
      expect(revokeObjectUrlSpy).toHaveBeenCalledWith("blob:mock-calendar");
    });
    expect(await screen.findByText(/Calendar event \(\.ics\) downloaded/i)).toBeInTheDocument();
  });

  it("creates, copies, revokes, and regenerates a trip safety share link", async () => {
    const user = userEvent.setup();
    const createSpy = vi
      .spyOn(TransportService, "createOrGetShareLink")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          token: "tok-active-1",
          sharePath: "/trip/tok-active-1",
          shareUrl: "https://rideshare.ee/trip/tok-active-1",
          expiresAtUtc: "2026-12-21T10:00:00Z",
          createdAtUtc: "2026-12-19T10:00:00Z",
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          token: "tok-active-2",
          sharePath: "/trip/tok-active-2",
          shareUrl: "https://rideshare.ee/trip/tok-active-2",
          expiresAtUtc: "2026-12-21T10:00:00Z",
          createdAtUtc: "2026-12-19T10:05:00Z",
        },
      });
    const revokeSpy = vi.spyOn(TransportService, "revokeShareLink").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const writeTextSpy = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", {
      value: { writeText: writeTextSpy },
      configurable: true,
    });

    render(
      <SnackbarProvider>
        <TripShareDialog
          open={true}
          transportId="tr-1"
          routeLabel="Tallinn → Tartu"
          jwt="jwt-123"
          onClose={vi.fn()}
        />
      </SnackbarProvider>
    );

    const input = await screen.findByRole("textbox", { name: /Sõidu turvalink/i });
    expect(input).toHaveValue(`${window.location.origin}/trip/tok-active-1`);
    expect(createSpy).toHaveBeenCalledWith("tr-1", "jwt-123");

    const copyButtons = screen.getAllByRole("button", { name: /^Kopeeri link$/i });
    await user.click(copyButtons[copyButtons.length - 1]);
    await waitFor(() => {
      expect(writeTextSpy).toHaveBeenCalledWith(`${window.location.origin}/trip/tok-active-1`);
    });

    await user.click(screen.getByRole("button", { name: /^Tühista link$/i }));
    await waitFor(() => {
      expect(revokeSpy).toHaveBeenCalledWith("tr-1", "jwt-123");
    });
    expect(
      await screen.findByText(/See turvalink on tühistatud ja seda ei saa enam avada/i)
    ).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Loo uus link$/i }));
    expect(await screen.findByRole("textbox", { name: /Sõidu turvalink/i })).toHaveValue(
      `${window.location.origin}/trip/tok-active-2`
    );

    expect(screen.getByRole("button", { name: /^Sulge$/i })).toBeInTheDocument();

    await act(async () => {
      await i18n.changeLanguage("en");
    });
    expect(screen.getByRole("button", { name: /^Close$/i })).toBeInTheDocument();
  });
});
