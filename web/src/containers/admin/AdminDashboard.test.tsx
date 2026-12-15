import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ReportModel } from "../../api/types";
import ReportDialog from "../../components/moderation/ReportDialog";
import { AppContextProvider } from "../../context/AppContext";
import { ModerationService } from "../../services/ModerationService";
import AdminDashboard from "./AdminDashboard";

vi.mock("../../services/ModerationService", () => ({
  ModerationService: {
    createReport: vi.fn(),
    getReports: vi.fn(),
    resolveReport: vi.fn(),
    hideAd: vi.fn(),
    deleteReview: vi.fn(),
    clearNoShowCooldown: vi.fn(),
    getUsers: vi.fn(),
    lockUser: vi.fn(),
    unlockUser: vi.fn(),
    getFaqs: vi.fn(),
    createFaq: vi.fn(),
    updateFaq: vi.fn(),
    deleteFaq: vi.fn(),
  },
}));

function makeFakeJwt(payload: Record<string, unknown>): string {
  const header = window.btoa(JSON.stringify({ alg: "HS256", typ: "JWT" }));
  const body = window.btoa(JSON.stringify(payload));
  return `${header}.${body}.signature`;
}

describe("ReportDialog & AdminDashboard", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("submits a listing report with category via ReportDialog", async () => {
    const onClose = vi.fn();
    const onSubmitted = vi.fn();
    vi.mocked(ModerationService.createReport).mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rep-1",
        reporterId: "u-1",
        reporterName: "Kertu Kask",
        targetUserId: "u-bad",
        targetUserName: "Kurja Kasutaja",
        targetAdId: "ad-1",
        targetAdType: "Need",
        targetReviewIsDeleted: false,
        category: "SpamScam",
        reason: "Sobimatu kuulutus",
        isDisputed: false,
        status: "Open",
        createdAt: "2026-12-06T09:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <ReportDialog
        open
        targetAdId="ad-1"
        targetAdType="Need"
        jwt="user-jwt"
        onClose={onClose}
        onSubmitted={onSubmitted}
      />
    );

    await user.click(screen.getByRole("combobox", { name: /Kategooria/i }));
    await user.click(screen.getByRole("option", { name: /Rämpspost või pettus/i }));
    await user.type(screen.getByPlaceholderText(/Selgita probleemi/i), "Sobimatu kuulutus");
    await user.click(screen.getByRole("button", { name: /Saada teade/i }));

    await waitFor(() => {
      expect(ModerationService.createReport).toHaveBeenCalledWith(
        {
          targetAdId: "ad-1",
          targetAdType: "Need",
          category: "SpamScam",
          reason: "Sobimatu kuulutus",
        },
        "user-jwt"
      );
    });
    expect(onSubmitted).toHaveBeenCalled();
    expect(onClose).toHaveBeenCalled();
  });

  it("submits a user-only report without targetAdId via ReportDialog", async () => {
    const onClose = vi.fn();
    const onSubmitted = vi.fn();
    vi.mocked(ModerationService.createReport).mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rep-user-1",
        reporterId: "u-1",
        reporterName: "Kertu Kask",
        targetUserId: "u-bad",
        targetUserName: "Kurja Kasutaja",
        targetReviewIsDeleted: false,
        category: "Harassment",
        reason: "Korduv ahistamine",
        isDisputed: false,
        status: "Open",
        createdAt: "2026-12-06T09:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <ReportDialog
        open
        targetUserId="u-bad"
        targetUserName="Kurja Kasutaja"
        jwt="user-jwt"
        onClose={onClose}
        onSubmitted={onSubmitted}
      />
    );

    expect(screen.getByText(/Teata kasutajast Kurja Kasutaja/i)).toBeInTheDocument();
    await user.click(screen.getByRole("combobox", { name: /Kategooria/i }));
    await user.click(screen.getByRole("option", { name: /^Ahistamine$/i }));
    await user.type(screen.getByPlaceholderText(/Selgita probleemi/i), "Korduv ahistamine");
    await user.click(screen.getByRole("button", { name: /Saada teade/i }));

    await waitFor(() => {
      expect(ModerationService.createReport).toHaveBeenCalledWith(
        {
          targetUserId: "u-bad",
          category: "Harassment",
          reason: "Korduv ahistamine",
        },
        "user-jwt"
      );
    });
    expect(onSubmitted).toHaveBeenCalled();
    expect(onClose).toHaveBeenCalled();
  });

  it("blocks non-admin users on /admin with an access denied alert", () => {
    const userJwt = makeFakeJwt({ role: "User" });
    render(
      <AppContextProvider
        value={{
          auth: { token: userJwt, firstname: "Regular", lastname: "User" },
          setState: vi.fn(),
        }}
      >
        <MemoryRouter>
          <AdminDashboard />
        </MemoryRouter>
      </AppContextProvider>
    );

    expect(screen.getByText(/puuduvad administraatori õigused/i)).toBeInTheDocument();
  });

  it("allows Admin users to triage reports and lock users", async () => {
    const adminJwt = makeFakeJwt({
      "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "Admin",
    });

    vi.mocked(ModerationService.getReports).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "rep-1",
            reporterId: "u-1",
            reporterName: "Kertu Kask",
            targetUserId: "u-bad",
            targetUserName: "Kurja Kasutaja",
            targetAdId: "ad-bad",
            targetAdType: "Need",
            targetReviewIsDeleted: false,
            category: "SpamScam",
            reason: "Spam listing",
            isDisputed: false,
            status: "Open",
            createdAt: "2026-12-06T09:00:00Z",
          },
        ],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
      },
    });
    vi.mocked(ModerationService.resolveReport).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "rep-1",
        reporterId: "u-1",
        reporterName: "Kertu Kask",
        targetUserId: "u-bad",
        targetUserName: "Kurja Kasutaja",
        targetAdId: "ad-bad",
        targetAdType: "Need",
        targetReviewIsDeleted: false,
        category: "SpamScam",
        reason: "Spam listing",
        isDisputed: false,
        status: "Resolved",
        createdAt: "2026-12-06T09:00:00Z",
      },
    });
    vi.mocked(ModerationService.getUsers).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "u-bad",
            firstName: "Kurja",
            lastName: "Kasutaja",
            email: "bad@rideshare.ee",
            isLockedOut: false,
            isAdmin: false,
            noShowCount: 0,
            createdAt: "2026-12-01T09:00:00Z",
          },
        ],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
      },
    });
    vi.mocked(ModerationService.lockUser).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "u-bad",
        firstName: "Kurja",
        lastName: "Kasutaja",
        email: "bad@rideshare.ee",
        isLockedOut: true,
        isAdmin: false,
        noShowCount: 0,
        createdAt: "2026-12-01T09:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <AppContextProvider
        value={{
          auth: { token: adminJwt, firstname: "Admin", lastname: "Mod" },
          setState: vi.fn(),
        }}
      >
        <MemoryRouter>
          <AdminDashboard />
        </MemoryRouter>
      </AppContextProvider>
    );

    expect(await screen.findByText("Spam listing")).toBeInTheDocument();
    expect(screen.getAllByText(/Rämpspost või pettus/i).length).toBeGreaterThanOrEqual(2);
    await user.click(screen.getByRole("button", { name: /^Lahenda$/i }));

    await waitFor(() => {
      expect(ModerationService.resolveReport).toHaveBeenCalledWith(
        "rep-1",
        { status: "Resolved" },
        adminJwt
      );
    });

    await user.click(screen.getByRole("tab", { name: /Kasutajad/i }));
    expect(await screen.findByText("bad@rideshare.ee")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Blokeeri$/i }));

    await waitFor(() => {
      expect(ModerationService.lockUser).toHaveBeenCalledWith("u-bad", adminJwt);
    });
  });

  it("paginates reports and users, resets page on filter/search, and clamps when totalPages shrinks", async () => {
    const adminJwt = makeFakeJwt({
      "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "Admin",
    });

    const page1Report: ReportModel = {
      id: "rep-1",
      reporterId: "u-1",
      reporterName: "Kertu Kask",
      targetReviewIsDeleted: false,
      category: "Other",
      reason: "Page 1 report",
      isDisputed: false,
      status: "Open",
      createdAt: "2026-12-06T09:00:00Z",
    };
    const page2Report: ReportModel = {
      id: "rep-2",
      reporterId: "u-2",
      reporterName: "Mikk Mets",
      targetReviewIsDeleted: false,
      category: "Harassment",
      reason: "Page 2 report",
      isDisputed: false,
      status: "Open",
      createdAt: "2026-12-06T08:00:00Z",
    };

    vi.mocked(ModerationService.getReports).mockImplementation(async (_jwt, status, page = 1) => {
      if (status === "Resolved") {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [{ ...page2Report, status: "Resolved" }],
            page: 1,
            pageSize: 50,
            totalCount: 1,
            totalPages: 1,
            hasMore: false,
          },
        };
      }

      if (page === 2) {
        // First time on page 2 returns page2Report; after resolving rep-2, totalPages shrinks to 1
        const resolvedCalls = vi.mocked(ModerationService.resolveReport).mock.calls.length;
        if (resolvedCalls > 0) {
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: [],
              page: 2,
              pageSize: 50,
              totalCount: 1,
              totalPages: 1,
              hasMore: false,
            },
          };
        }
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [page2Report],
            page: 2,
            pageSize: 50,
            totalCount: 2,
            totalPages: 2,
            hasMore: false,
          },
        };
      }

      const resolvedCalls = vi.mocked(ModerationService.resolveReport).mock.calls.length;
      return {
        ok: true,
        statusCode: 200,
        data: {
          items: [page1Report],
          page: 1,
          pageSize: 50,
          totalCount: resolvedCalls > 0 ? 1 : 2,
          totalPages: resolvedCalls > 0 ? 1 : 2,
          hasMore: resolvedCalls === 0,
        },
      };
    });

    vi.mocked(ModerationService.resolveReport).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...page2Report, status: "Resolved" },
    });

    vi.mocked(ModerationService.getUsers).mockImplementation(async (_jwt, search, page = 1) => {
      if (search === "mari") {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "u-mari",
                firstName: "Mari",
                lastName: "Tamm",
                email: "mari@rideshare.ee",
                isLockedOut: false,
                isAdmin: false,
                noShowCount: 0,
                createdAt: "2026-12-01T09:00:00Z",
              },
            ],
            page: 1,
            pageSize: 50,
            totalCount: 1,
            totalPages: 1,
            hasMore: false,
          },
        };
      }

      if (page === 2) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "u-2",
                firstName: "Teine",
                lastName: "Kasutaja",
                email: "page2@rideshare.ee",
                isLockedOut: false,
                isAdmin: false,
                noShowCount: 0,
                createdAt: "2026-12-01T09:00:00Z",
              },
            ],
            page: 2,
            pageSize: 50,
            totalCount: 2,
            totalPages: 2,
            hasMore: false,
          },
        };
      }

      return {
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              id: "u-1",
              firstName: "Esimene",
              lastName: "Kasutaja",
              email: "page1@rideshare.ee",
              isLockedOut: false,
              isAdmin: false,
              noShowCount: 0,
              createdAt: "2026-12-01T09:00:00Z",
            },
          ],
          page: 1,
          pageSize: 50,
          totalCount: 2,
          totalPages: 2,
          hasMore: true,
        },
      };
    });

    const user = userEvent.setup();
    render(
      <AppContextProvider
        value={{
          auth: { token: adminJwt, firstname: "Admin", lastname: "Mod" },
          setState: vi.fn(),
        }}
      >
        <MemoryRouter>
          <AdminDashboard />
        </MemoryRouter>
      </AppContextProvider>
    );

    expect(await screen.findByText("Page 1 report")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Go to page 2" }));
    expect(await screen.findByText("Page 2 report")).toBeInTheDocument();
    expect(ModerationService.getReports).toHaveBeenCalledWith(adminJwt, "Open", 2);

    // Resolving last report on page 2 shrinks totalPages to 1 -> clamps back to page 1
    await user.click(screen.getByRole("button", { name: /^Lahenda$/i }));
    expect(await screen.findByText("Page 1 report")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Go to page 2" })).not.toBeInTheDocument();

    // Switching report filter chip resets reportsPage to 1
    await user.click(screen.getByRole("button", { name: /^Lahendatud$/i }));
    await waitFor(() => {
      expect(ModerationService.getReports).toHaveBeenCalledWith(adminJwt, "Resolved", 1);
    });

    // Users tab pagination and search page reset
    await user.click(screen.getByRole("tab", { name: /Kasutajad/i }));
    expect(await screen.findByText("page1@rideshare.ee")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Go to page 2" }));
    expect(await screen.findByText("page2@rideshare.ee")).toBeInTheDocument();
    expect(ModerationService.getUsers).toHaveBeenCalledWith(adminJwt, "", 2);

    await user.type(screen.getByPlaceholderText(/Otsi nime või e-posti järgi/i), "mari");
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));
    expect(await screen.findByText("mari@rideshare.ee")).toBeInTheDocument();
    expect(ModerationService.getUsers).toHaveBeenCalledWith(adminJwt, "mari", 1);
  });

  it("filters reports by category chip in AdminDashboard", async () => {
    const adminJwt = makeFakeJwt({
      "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "Admin",
    });

    vi.mocked(ModerationService.getReports).mockImplementation(
      async (_jwt, _status, _page, _pageSize, category) => {
        if (category === "Harassment") {
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: [
                {
                  id: "rep-h",
                  reporterId: "u-1",
                  reporterName: "Kertu Kask",
                  targetUserId: "u-bad",
                  targetUserName: "Kurja Kasutaja",
                  targetReviewIsDeleted: false,
                  category: "Harassment",
                  reason: "Harassment report",
                  isDisputed: false,
                  status: "Open",
                  createdAt: "2026-12-06T09:00:00Z",
                },
              ],
              page: 1,
              pageSize: 50,
              totalCount: 1,
              totalPages: 1,
              hasMore: false,
            },
          };
        }
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "rep-s",
                reporterId: "u-1",
                reporterName: "Kertu Kask",
                targetReviewIsDeleted: false,
                category: "SpamScam",
                reason: "All report",
                isDisputed: false,
                status: "Open",
                createdAt: "2026-12-06T09:00:00Z",
              },
            ],
            page: 1,
            pageSize: 50,
            totalCount: 1,
            totalPages: 1,
            hasMore: false,
          },
        };
      }
    );

    const user = userEvent.setup();
    render(
      <AppContextProvider
        value={{
          auth: { token: adminJwt, firstname: "Admin", lastname: "Mod" },
          setState: vi.fn(),
        }}
      >
        <MemoryRouter>
          <AdminDashboard />
        </MemoryRouter>
      </AppContextProvider>
    );

    expect(await screen.findByText("All report")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Ahistamine$/i }));

    expect(await screen.findByText("Harassment report")).toBeInTheDocument();
    expect(ModerationService.getReports).toHaveBeenCalledWith(
      adminJwt,
      "Open",
      1,
      50,
      "Harassment"
    );
  });

  it("supports disputed no-show badges, deleting reported reviews, and clearing user cooldowns in AdminDashboard", async () => {
    const adminJwt = makeFakeJwt({
      "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "Admin",
    });

    vi.mocked(ModerationService.getReports).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "rep-disp",
            reporterId: "u-1",
            reporterName: "Kertu Kask",
            targetUserId: "u-2",
            targetUserName: "Tõnis Tamm",
            transportId: "tr-1",
            targetReviewIsDeleted: false,
            category: "NoShow",
            reason: "No-show reported",
            isDisputed: true,
            disputeReason: "Driver was at pickup",
            disputedAt: "2026-12-12T08:00:00Z",
            status: "Open",
            createdAt: "2026-12-12T07:00:00Z",
          },
          {
            id: "rep-rev",
            reporterId: "u-2",
            reporterName: "Tõnis Tamm",
            targetUserId: "u-1",
            targetUserName: "Kertu Kask",
            targetReviewId: "rev-99",
            targetReviewRating: 1,
            targetReviewComment: "Unfair retaliatory comment",
            targetReviewIsDeleted: false,
            category: "Harassment",
            reason: "Retaliatory review",
            isDisputed: false,
            status: "Open",
            createdAt: "2026-12-12T09:00:00Z",
          },
        ],
        page: 1,
        pageSize: 50,
        totalCount: 2,
        totalPages: 1,
        hasMore: false,
      },
    });
    vi.mocked(ModerationService.deleteReview).mockResolvedValue({ ok: true, statusCode: 204 });
    vi.mocked(ModerationService.getUsers).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "u-2",
            firstName: "Tõnis",
            lastName: "Tamm",
            email: "tonis@rideshare.ee",
            isLockedOut: false,
            isAdmin: false,
            noShowCount: 2,
            noShowCooldownUntilUtc: "2099-01-01T12:00:00Z",
            createdAt: "2026-01-01T00:00:00Z",
          },
        ],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
      },
    });
    vi.mocked(ModerationService.clearNoShowCooldown).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "u-2",
        firstName: "Tõnis",
        lastName: "Tamm",
        email: "tonis@rideshare.ee",
        isLockedOut: false,
        isAdmin: false,
        noShowCount: 2,
        noShowCooldownUntilUtc: null,
        createdAt: "2026-01-01T00:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <AppContextProvider
        value={{
          auth: { token: adminJwt, firstname: "Admin", lastname: "Mod" },
          setState: vi.fn(),
        }}
      >
        <MemoryRouter>
          <AdminDashboard />
        </MemoryRouter>
      </AppContextProvider>
    );

    expect(await screen.findByText("Vaidlustatud")).toBeInTheDocument();
    expect(screen.getByText(/Driver was at pickup/i)).toBeInTheDocument();
    expect(screen.getByText(/Unfair retaliatory comment/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Kustuta arvustus$/i }));
    await waitFor(() => {
      expect(ModerationService.deleteReview).toHaveBeenCalledWith("rev-99", adminJwt);
    });

    await user.click(screen.getByRole("tab", { name: /Kasutajad/i }));
    expect(await screen.findByText(/Piirang kuni/i)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Eemalda piirang$/i }));
    await waitFor(() => {
      expect(ModerationService.clearNoShowCooldown).toHaveBeenCalledWith("u-2", adminJwt);
    });
  });
});
