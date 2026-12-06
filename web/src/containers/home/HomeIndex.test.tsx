import { render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import HomeIndex from "./HomeIndex";

function mockMatchMedia(matches: boolean) {
  Object.defineProperty(window, "matchMedia", {
    writable: true,
    value: vi.fn().mockImplementation((query: string) => ({
      matches,
      media: query,
      onchange: null,
      addListener: vi.fn(),
      removeListener: vi.fn(),
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
      dispatchEvent: vi.fn(),
    })),
  });
}

describe("HomeIndex responsive sidebar & request cancellation", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("does not mount UpcomingRidesSidebar or fetch schedule on mobile/tablet (< lg) viewports", async () => {
    mockMatchMedia(false);
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    const scheduleSpy = vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Hetkel aktiivseid kuulutusi ei ole/i)).toBeInTheDocument();
    expect(screen.queryByText(/Järgmised sõidud/i)).not.toBeInTheDocument();
    expect(scheduleSpy).not.toHaveBeenCalled();
  });

  it("mounts UpcomingRidesSidebar and fetches schedule on desktop (>= lg) viewports", async () => {
    mockMatchMedia(true);
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    const scheduleSpy = vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Järgmised sõidud/i)).toBeInTheDocument();
    await waitFor(() => expect(scheduleSpy).toHaveBeenCalledTimes(1));
  });
});
