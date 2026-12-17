import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { NotificationModel } from "../api/types";
import Login from "../containers/identity/Login";
import { AppContextProvider } from "../context/AppContext";
import { AppThemeProvider, THEME_STORAGE_KEY } from "../context/ThemeContext";
import { notifyUnreadMessagesChanged } from "../helpers/chatEvents";
import { LANGUAGE_STORAGE_KEY, setAppLanguage } from "../i18n";
import { NotificationService } from "../services/NotificationService";
import { RealtimeService } from "../services/RealtimeService";
import { TransportService } from "../services/TransportService";
import ResponsiveAppBar from "./ResponsiveAppBar";

function renderAppBar() {
  return render(
    <MemoryRouter>
      <AppContextProvider
        value={{
          auth: { firstname: "", lastname: "", token: null },
          setState: vi.fn(),
        }}
      >
        <AppThemeProvider>
          <ResponsiveAppBar />
        </AppThemeProvider>
      </AppContextProvider>
    </MemoryRouter>
  );
}

describe("ResponsiveAppBar language switcher", () => {
  afterEach(async () => {
    cleanup();
    window.localStorage.removeItem(LANGUAGE_STORAGE_KEY);
    window.localStorage.removeItem(THEME_STORAGE_KEY);
    await setAppLanguage("et");
  });

  it("switches UI copy between ET and EN without page reload and persists preference", async () => {
    await setAppLanguage("et");
    renderAppBar();

    expect(screen.getAllByText("Avaleht").length).toBeGreaterThan(0);
    expect(screen.getAllByText("Soovid").length).toBeGreaterThan(0);
    expect(screen.getAllByText("KKK").length).toBeGreaterThan(0);

    const enButton = screen.getByRole("button", { name: "Lülitu inglise keelele" });
    const etButton = screen.getByRole("button", { name: "Lülitu eesti keelele" });
    expect(etButton).toHaveAttribute("aria-pressed", "true");
    expect(enButton).toHaveAttribute("aria-pressed", "false");

    fireEvent.click(enButton);

    await waitFor(() => {
      expect(screen.getAllByText("Home").length).toBeGreaterThan(0);
      expect(screen.getAllByText("Ride requests").length).toBeGreaterThan(0);
      expect(screen.getAllByText("FAQ").length).toBeGreaterThan(0);
    });

    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe("en");
    expect(enButton).toHaveAttribute("aria-pressed", "true");
    expect(etButton).toHaveAttribute("aria-pressed", "false");

    fireEvent.click(etButton);

    await waitFor(() => {
      expect(screen.getAllByText("Avaleht").length).toBeGreaterThan(0);
    });
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe("et");
  });

  it("switches UI copy to Ukrainian (UK) and Russian (RU) and persists preference", async () => {
    await setAppLanguage("et");
    renderAppBar();

    const ukButton = screen.getByRole("button", { name: "Lülitu ukraina keelele" });
    fireEvent.click(ukButton);

    await waitFor(() => {
      expect(screen.getAllByText("Головна").length).toBeGreaterThan(0);
      expect(screen.getAllByText("Запити поїздок").length).toBeGreaterThan(0);
    });
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe("uk");
    expect(ukButton).toHaveAttribute("aria-pressed", "true");

    const ruButton = screen.getByRole("button", { name: "Перемкнути на російську" });
    fireEvent.click(ruButton);

    await waitFor(() => {
      expect(screen.getAllByText("Главная").length).toBeGreaterThan(0);
      expect(screen.getAllByText("Запросы поездок").length).toBeGreaterThan(0);
    });
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe("ru");
    expect(ruButton).toHaveAttribute("aria-pressed", "true");
  });

  it("updates active form validation errors live when switching languages", async () => {
    await setAppLanguage("et");
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { firstname: "", lastname: "", token: null },
            setState: vi.fn(),
          }}
        >
          <ResponsiveAppBar />
          <Login />
        </AppContextProvider>
      </MemoryRouter>
    );

    const submitBtn = screen.getByRole("button", { name: "Logi sisse" });
    fireEvent.click(submitBtn);

    await waitFor(() => {
      expect(screen.getByText("E-mail on kohustuslik")).toBeInTheDocument();
      expect(screen.getByText("Parool on kohustuslik")).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole("button", { name: "Lülitu inglise keelele" }));

    await waitFor(() => {
      expect(screen.getByText("Email is required")).toBeInTheDocument();
      expect(screen.getByText("Password is required")).toBeInTheDocument();
    });
  });

  it("toggles Light and Dark theme from the header button", async () => {
    window.localStorage.setItem(THEME_STORAGE_KEY, "light");
    await setAppLanguage("et");
    renderAppBar();

    const darkToggle = screen.getByRole("button", { name: "Lülitu tumedale režiimile" });
    fireEvent.click(darkToggle);

    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBe("dark");
    expect(screen.getByRole("button", { name: "Lülitu heledale režiimile" })).toBeInTheDocument();
  });

  it("displays Messages nav link with live unread badge that updates via SignalR and read events", async () => {
    await setAppLanguage("et");

    let notificationHandler: ((n: NotificationModel) => void) | null = null;
    vi.spyOn(NotificationService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        unreadCount: 0,
        page: 1,
        pageSize: 30,
        totalCount: 0,
        totalPages: 0,
        hasMore: false,
      },
    });
    vi.spyOn(RealtimeService, "getStatus").mockReturnValue("connected");
    vi.spyOn(RealtimeService, "onStatusChange").mockImplementation((cb) => {
      cb("connected");
      return () => {};
    });
    vi.spyOn(RealtimeService, "onReconnected").mockReturnValue(() => {});
    vi.spyOn(RealtimeService, "subscribeNotifications").mockImplementation((_jwt, cb) => {
      notificationHandler = cb;
      return () => {};
    });

    const getConversationsSpy = vi
      .spyOn(TransportService, "getConversations")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [],
          page: 1,
          pageSize: 1,
          totalCount: 0,
          totalPages: 0,
          hasMore: false,
          totalUnreadCount: 2,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [],
          page: 1,
          pageSize: 1,
          totalCount: 0,
          totalPages: 0,
          hasMore: false,
          totalUnreadCount: 3,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [],
          page: 1,
          pageSize: 1,
          totalCount: 0,
          totalPages: 0,
          hasMore: false,
          totalUnreadCount: 0,
        },
      });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { firstname: "Mari", lastname: "Mets", token: "fake-jwt" },
            setState: vi.fn(),
          }}
        >
          <AppThemeProvider>
            <ResponsiveAppBar />
          </AppThemeProvider>
        </AppContextProvider>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(
        screen.getAllByRole("link", { name: /Sõnumid \(2 lugemata\)/i }).length
      ).toBeGreaterThan(0);
    });

    act(() => {
      notificationHandler?.({
        id: "n-live-msg",
        type: "ChatMessageReceived",
        title: "Uus sõnum",
        body: "Tere",
        linkUrl: "/transportoffers/o-1?openChat=tr-1",
        relatedTransportId: "tr-1",
        isRead: false,
        readAt: null,
        createdAt: "2026-12-10T10:00:00Z",
      });
    });

    await waitFor(() => {
      expect(
        screen.getAllByRole("link", { name: /Sõnumid \(3 lugemata\)/i }).length
      ).toBeGreaterThan(0);
    });

    act(() => {
      notifyUnreadMessagesChanged();
    });

    await waitFor(() => {
      expect(getConversationsSpy).toHaveBeenCalledTimes(3);
      expect(
        screen.queryByRole("link", { name: /Sõnumid \(3 lugemata\)/i })
      ).not.toBeInTheDocument();
    });

    vi.restoreAllMocks();
  });

  it("sets minWidth: 0 and overflow: hidden on the brand flex link for narrow mobile truncation", async () => {
    await setAppLanguage("et");
    renderAppBar();

    const brandText = screen.getAllByText("Tahan Küüti")[0];
    const brandLink = brandText.closest("a");
    expect(brandLink).not.toBeNull();

    const linkStyles = window.getComputedStyle(brandLink!);
    expect(["0", "0px"]).toContain(linkStyles.minWidth);
    expect(linkStyles.overflow).toBe("hidden");

    const textStyles = window.getComputedStyle(brandText);
    expect(["0", "0px"]).toContain(textStyles.minWidth);
    expect(textStyles.textOverflow).toBe("ellipsis");
    expect(textStyles.whiteSpace).toBe("nowrap");
  });
});
