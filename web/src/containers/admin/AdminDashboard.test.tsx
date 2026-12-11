import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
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

  it("submits a listing report via ReportDialog", async () => {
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
        reason: "Sobimatu kuulutus",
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

    await user.type(screen.getByPlaceholderText(/Selgita probleemi/i), "Sobimatu kuulutus");
    await user.click(screen.getByRole("button", { name: /Saada teade/i }));

    await waitFor(() => {
      expect(ModerationService.createReport).toHaveBeenCalledWith(
        { targetAdId: "ad-1", targetAdType: "Need", reason: "Sobimatu kuulutus" },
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
            reason: "Spam listing",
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
        reason: "Spam listing",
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
});
