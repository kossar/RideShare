import { act, cleanup, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import HomeSearchBar from "./HomeSearchBar";

const mockNavigate = vi.fn();
vi.mock("react-router-dom", async (importOriginal) => {
  const actual = await importOriginal<typeof import("react-router-dom")>();
  return {
    ...actual,
    useNavigate: () => mockNavigate,
  };
});

describe("HomeSearchBar identical origin/destination validation", () => {
  afterEach(async () => {
    cleanup();
    vi.restoreAllMocks();
    mockNavigate.mockReset();
    await setAppLanguage("et");
  });

  it("blocks search and shows localized feedback when origin and destination cities match", async () => {
    const user = userEvent.setup();

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <HomeSearchBar />
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText("Alguskoht"), "Tartu");
    await user.type(screen.getByLabelText("Sihtkoht"), " tartu ");
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    expect(mockNavigate).not.toHaveBeenCalled();
    expect(await screen.findByText("Alguskoht ja sihtkoht ei tohi olla samad")).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(
      await screen.findByText("Origin and destination cannot be the same")
    ).toBeInTheDocument();

    const destInput = screen.getByLabelText("Destination");
    await user.clear(destInput);
    await user.type(destInput, "Tallinn");
    expect(screen.queryByText("Origin and destination cannot be the same")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Search$/i }));
    expect(mockNavigate).toHaveBeenCalledWith(
      "/transportoffers?originCity=Tartu&destinationCity=Tallinn"
    );
  });

  it("blocks search when origin and destination coordinates are identical even via presets or suggestions", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getAll").mockResolvedValue({ ok: true, statusCode: 200, data: [] });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <HomeSearchBar />
        </AppContextProvider>
      </MemoryRouter>
    );

    const originPresetGroup = screen.getByRole("group", {
      name: /Alguskoht — Kiirvalik linnadest/i,
    });
    const destPresetGroup = screen.getByRole("group", {
      name: /Sihtkoht — Kiirvalik linnadest/i,
    });

    await user.click(within(originPresetGroup).getByRole("button", { name: "Pärnu" }));
    await user.click(within(destPresetGroup).getByRole("button", { name: "Pärnu" }));
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    expect(mockNavigate).not.toHaveBeenCalled();
    expect(await screen.findByText("Alguskoht ja sihtkoht ei tohi olla samad")).toBeInTheDocument();
  });

  it("serializes optional departure time-of-day windows and utcOffsetMinutes into search URL params", async () => {
    const user = userEvent.setup();

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <HomeSearchBar />
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText("Alguskoht"), "Tallinn");
    await user.type(screen.getByLabelText("Sihtkoht"), "Tartu");

    await user.click(screen.getByRole("button", { name: /Hommik/i }));
    await user.click(screen.getByRole("button", { name: /Öö/i }));
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    const expectedOffset = String(-new Date().getTimezoneOffset() || 0);
    expect(mockNavigate).toHaveBeenCalledWith(
      `/transportoffers?originCity=Tallinn&destinationCity=Tartu&departureWindows=Morning&departureWindows=Night&utcOffsetMinutes=${expectedOffset}`
    );

    // Toggling off clears departureWindows and omits utcOffsetMinutes
    mockNavigate.mockReset();
    await user.click(screen.getByRole("button", { name: /Hommik/i }));
    await user.click(screen.getByRole("button", { name: /Öö/i }));
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    expect(mockNavigate).toHaveBeenCalledWith(
      "/transportoffers?originCity=Tallinn&destinationCity=Tartu"
    );
  });
});
