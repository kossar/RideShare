import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { AxiosAdapter, AxiosError, AxiosHeaders } from "axios";
import { useEffect, useState } from "react";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../context/AppContext";
import FaqIndex from "../containers/faq/FaqIndex";
import HomeIndex from "../containers/home/HomeIndex";
import { BaseService } from "../services/BaseService";
import { TransportService } from "../services/TransportService";
import ServerStatusBanner from "./ServerStatusBanner";

describe("ServerStatusBanner & connectivity error deduplication", () => {
  const originalMatchMedia = window.matchMedia;

  afterEach(() => {
    BaseService.setConnectivityHandler(undefined);
    Object.defineProperty(window, "matchMedia", {
      writable: true,
      configurable: true,
      value: originalMatchMedia,
    });
    vi.restoreAllMocks();
  });

  it("renders a prominent alert banner when visible and invokes onRetry", async () => {
    const user = userEvent.setup();
    const onRetry = vi.fn();

    const { rerender } = render(<ServerStatusBanner visible={false} onRetry={onRetry} />);
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();

    rerender(<ServerStatusBanner visible={true} onRetry={onRetry} />);
    expect(screen.getByRole("alert")).toHaveTextContent(/Server ei ole kättesaadav/i);

    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(onRetry).toHaveBeenCalledTimes(1);
  });

  it("avoids duplicate server-unreachable alerts in HomeIndex and UpcomingRidesSidebar when global banner is active", async () => {
    Object.defineProperty(window, "matchMedia", {
      writable: true,
      configurable: true,
      value: vi.fn().mockImplementation((query: string) => ({
        matches: true,
        media: query,
        onchange: null,
        addListener: vi.fn(),
        removeListener: vi.fn(),
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
        dispatchEvent: vi.fn(),
      })),
    });

    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: false,
      statusCode: 0,
      messages: ["Server ei ole kättesaadav. Kontrolli oma ühendust ja proovi uuesti."],
    });
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: false,
      statusCode: 0,
      messages: ["Server ei ole kättesaadav. Kontrolli oma ühendust ja proovi uuesti."],
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
            serverUnreachable: true,
            connectivityRetryTick: 0,
          }}
        >
          <ServerStatusBanner visible={true} onRetry={vi.fn()} />
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Exactly one prominent global alert is shown; empty state is NOT falsely shown
    expect(await screen.findByText(/Järgmised sõidud/i)).toBeInTheDocument();
    expect(screen.getAllByRole("alert")).toHaveLength(1);
    expect(screen.queryByText(/Hetkel aktiivseid kuulutusi ei ole/i)).not.toBeInTheDocument();
  });

  it("deduplicates alerts in FaqIndex and recovers when Retry is clicked on the global banner", async () => {
    const user = userEvent.setup();
    let attempt = 0;

    vi.spyOn(BaseService, "getAll").mockImplementation(async () => {
      attempt += 1;
      if (attempt === 1) {
        return {
          ok: false,
          statusCode: 0,
          messages: ["Server ei ole kättesaadav. Kontrolli oma ühendust ja proovi uuesti."],
        };
      }
      return {
        ok: true,
        statusCode: 200,
        data: [
          {
            id: "faq-1",
            question: "Kuidas liituda?",
            answer: "Registreeru konto loomiseks.",
            sortOrder: 1,
            language: "et",
          },
        ],
      };
    });

    const Harness = () => {
      const [serverUnreachable, setServerUnreachable] = useState(true);
      const [connectivityRetryTick, setConnectivityRetryTick] = useState(0);

      const handleRetry = () => {
        setServerUnreachable(false);
        setConnectivityRetryTick((n) => n + 1);
      };

      return (
        <MemoryRouter>
          <AppContextProvider
            value={{
              auth: { token: null, firstname: "", lastname: "" },
              setState: vi.fn(),
              serverUnreachable,
              connectivityRetryTick,
            }}
          >
            <ServerStatusBanner visible={serverUnreachable} onRetry={handleRetry} />
            <FaqIndex />
          </AppContextProvider>
        </MemoryRouter>
      );
    };

    render(<Harness />);

    await waitFor(() => {
      expect(attempt).toBe(1);
    });
    // Only the single global banner alert is shown, and no false empty state
    expect(screen.getAllByRole("alert")).toHaveLength(1);
    expect(screen.queryByText(/Vastuseid ei leitud/i)).not.toBeInTheDocument();

    // Clicking Retry triggers re-fetch via connectivityRetryTick and renders recovered FAQ item
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByText("Kuidas liituda?")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  async function withHomeBannerHarness(adapter: AxiosAdapter, runAssertions: () => Promise<void>) {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;
    axiosInstance.defaults.adapter = adapter;

    const Harness = () => {
      const [serverUnreachable, setServerUnreachable] = useState(false);
      const [connectivityRetryTick, setConnectivityRetryTick] = useState(0);

      useEffect(() => {
        BaseService.setConnectivityHandler((unreachable) => {
          setServerUnreachable(unreachable);
        });
        return () => {
          BaseService.setConnectivityHandler(undefined);
        };
      }, []);

      return (
        <MemoryRouter>
          <AppContextProvider
            value={{
              auth: { token: null, firstname: "", lastname: "" },
              setState: vi.fn(),
              serverUnreachable,
              connectivityRetryTick,
            }}
          >
            <ServerStatusBanner
              visible={serverUnreachable}
              onRetry={() => setConnectivityRetryTick((n) => n + 1)}
            />
            <HomeIndex />
          </AppContextProvider>
        </MemoryRouter>
      );
    };

    try {
      render(<Harness />);
      await runAssertions();
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
    }
  }

  it("shows HomeIndex endpoint error alert with Retry and keeps ServerStatusBanner hidden on HTTP 500", async () => {
    const user = userEvent.setup();
    let attempt = 0;

    await withHomeBannerHarness(
      async (config) => {
        attempt += 1;
        if (attempt === 1) {
          throw new AxiosError("Internal Server Error", "ERR_BAD_RESPONSE", config, undefined, {
            status: 500,
            statusText: "Internal Server Error",
            headers: new AxiosHeaders(),
            config,
            data: { title: "Failed to load latest listings." },
          });
        }
        return {
          data: [],
          status: 200,
          statusText: "OK",
          headers: new AxiosHeaders(),
          config,
        };
      },
      async () => {
        const alert = await screen.findByRole("alert");
        expect(alert).toHaveTextContent("Failed to load latest listings.");
        expect(screen.queryByText(/Server ei ole kättesaadav/i)).not.toBeInTheDocument();
        expect(screen.getAllByRole("alert")).toHaveLength(1);

        await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
        expect(await screen.findByText(/Hetkel aktiivseid kuulutusi ei ole/i)).toBeInTheDocument();
        expect(screen.queryByRole("alert")).not.toBeInTheDocument();
        expect(attempt).toBe(2);
      }
    );
  });

  it("shows ServerStatusBanner and suppresses HomeIndex local alert when a network error occurs without response", async () => {
    await withHomeBannerHarness(
      async (config) => {
        throw new AxiosError("Network Error", "ERR_NETWORK", config);
      },
      async () => {
        const alert = await screen.findByRole("alert");
        expect(alert).toHaveTextContent(/Server ei ole kättesaadav/i);
        expect(screen.getAllByRole("alert")).toHaveLength(1);
      }
    );
  });
});
