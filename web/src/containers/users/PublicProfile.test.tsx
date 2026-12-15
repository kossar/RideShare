import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import type { PublicUserProfileModel } from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { EMPTY_AUTH } from "../../helpers/authStorage";
import { setAppLanguage } from "../../i18n";
import { ModerationService } from "../../services/ModerationService";
import { UserService } from "../../services/UserService";
import type { IAuth } from "../../types/IAuth";
import PublicProfile from "./PublicProfile";

const sampleProfile: PublicUserProfileModel = {
  id: "user-42",
  firstName: "Marten",
  memberSince: "2025-11-15T10:00:00Z",
  emailConfirmed: true,
  completedRidesCount: 7,
  priorCompletedRidesWithViewer: 0,
  driverCompletedRidesCount: 5,
  passengerCompletedRidesCount: 2,
  acceptedCancellationCount: 1,
  lateCancellationCount: 0,
  reliableCompletionRatePercent: 87.5,
  medianResponseMinutes: 14,
  noShowCount: 0,
  averageRating: 4.8,
  reviewCount: 2,
  driverAverageRating: 5.0,
  driverReviewCount: 1,
  passengerAverageRating: 4.0,
  passengerReviewCount: 1,
  recentReviews: {
    items: [
      {
        id: "rev-1",
        transportId: "tr-1",
        reviewerId: "user-1",
        reviewerName: "Liis Lepp",
        revieweeId: "user-42",
        revieweeRole: "Driver",
        originCity: "Tallinn",
        destinationCity: "Tartu",
        rating: 5,
        comment: "Väga täpne ja sõbralik juht.",
        isPublished: true,
        publishedAt: "2026-12-01T14:30:00Z",
        createdAt: "2026-12-01T14:30:00Z",
      },
      {
        id: "rev-2",
        transportId: "tr-2",
        reviewerId: "user-2",
        reviewerName: "Rasmus Rand",
        revieweeId: "user-42",
        revieweeRole: "Passenger",
        originCity: "Pärnu",
        destinationCity: "Tallinn",
        rating: 4,
        comment: null,
        isPublished: true,
        publishedAt: "2026-11-20T09:00:00Z",
        createdAt: "2026-11-20T09:00:00Z",
      },
    ],
    page: 1,
    pageSize: 10,
    totalCount: 2,
    totalPages: 1,
    hasMore: false,
  },
};

function renderPublicProfile(
  initialEntry = "/users/user-42",
  auth: IAuth = { token: "jwt-123", firstname: "Mari", lastname: "Tamm" }
) {
  return render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <AppContextProvider
        value={{
          auth,
          setState: vi.fn(),
        }}
      >
        <Routes>
          <Route path="/users/:id" element={<PublicProfile />} />
        </Routes>
      </AppContextProvider>
    </MemoryRouter>
  );
}

describe("PublicProfile page", () => {
  afterEach(async () => {
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("renders non-PII trust stats, reliability scorecard, review role/route context, and verified badge in ET and EN", async () => {
    const spy = vi.spyOn(UserService, "getPublicProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: sampleProfile,
    });

    renderPublicProfile();

    expect(await screen.findByRole("heading", { name: "Marten" })).toBeInTheDocument();
    expect(spy).toHaveBeenCalledWith("user-42", "jwt-123", 1, 10, expect.any(AbortSignal));

    expect(screen.getByText(/4\.8 \(2\)/)).toBeInTheDocument();
    expect(screen.getByText("Juhina: 5.0 (1)")).toBeInTheDocument();
    expect(screen.getByText("Reisijana: 4.0 (1)")).toBeInTheDocument();
    expect(screen.getByText(/E-mail kinnitatud/i)).toBeInTheDocument();
    expect(screen.queryByText(/mitteilmum/i)).not.toBeInTheDocument();
    expect(screen.getByText("15.11.2025")).toBeInTheDocument();
    expect(screen.getByText("7")).toBeInTheDocument();
    expect(screen.getByText("5 juhina · 2 reisijana")).toBeInTheDocument();
    expect(screen.getByText("87.5%")).toBeInTheDocument();
    expect(screen.getByText("~14 min")).toBeInTheDocument();
    expect(screen.getByText("Juhina")).toBeInTheDocument();
    expect(screen.getByText("Tallinn → Tartu")).toBeInTheDocument();
    expect(screen.getByText("Reisijana")).toBeInTheDocument();
    expect(screen.getByText("Pärnu → Tallinn")).toBeInTheDocument();
    expect(screen.getByText(/Hinnangud \(2\)/i)).toBeInTheDocument();
    expect(screen.getByText("Liis Lepp")).toBeInTheDocument();
    expect(screen.getByText("Väga täpne ja sõbralik juht.")).toBeInTheDocument();
    expect(screen.getByText("Rasmus Rand")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /mailto:/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /tel:/i })).not.toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("5 as driver · 2 as passenger")).toBeInTheDocument();
    expect(screen.getByText("As driver: 5.0 (1)")).toBeInTheDocument();
    expect(screen.getByText("As passenger: 4.0 (1)")).toBeInTheDocument();
    expect(screen.getByText("As driver")).toBeInTheDocument();
    expect(screen.getByText("As passenger")).toBeInTheDocument();
  });

  it("shows empty reviews state when user has no reviews", async () => {
    vi.spyOn(UserService, "getPublicProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...sampleProfile,
        averageRating: null,
        reviewCount: 0,
        driverAverageRating: null,
        driverReviewCount: 0,
        passengerAverageRating: null,
        passengerReviewCount: 0,
        recentReviews: {
          items: [],
          page: 1,
          pageSize: 10,
          totalCount: 0,
          totalPages: 0,
          hasMore: false,
        },
      },
    });

    renderPublicProfile();

    expect(await screen.findByRole("heading", { name: "Marten" })).toBeInTheDocument();
    expect(screen.getByText(/Hinnanguid pole veel/i)).toBeInTheDocument();
    expect(
      screen.getByText(/Sellel kasutajal pole veel kirjalikke hinnanguid\./i)
    ).toBeInTheDocument();
  });

  it("paginates reviews across pages", async () => {
    const user = userEvent.setup();
    const spy = vi
      .spyOn(UserService, "getPublicProfile")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          ...sampleProfile,
          recentReviews: {
            items: [sampleProfile.recentReviews!.items![0]],
            page: 1,
            pageSize: 10,
            totalCount: 2,
            totalPages: 2,
            hasMore: true,
          },
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          ...sampleProfile,
          recentReviews: {
            items: [sampleProfile.recentReviews!.items![1]],
            page: 2,
            pageSize: 10,
            totalCount: 2,
            totalPages: 2,
            hasMore: false,
          },
        },
      });

    renderPublicProfile();

    expect(await screen.findByText("Väga täpne ja sõbralik juht.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Go to page 2/i }));

    await waitFor(() => {
      expect(spy).toHaveBeenLastCalledWith("user-42", "jwt-123", 2, 10, expect.any(AbortSignal));
    });
    expect(await screen.findByText("Rasmus Rand")).toBeInTheDocument();
  });

  it("shows not-found alert on 404 and retryable error alert on server failure", async () => {
    const user = userEvent.setup();
    vi.spyOn(UserService, "getPublicProfile")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 404,
        messages: ["User not found."],
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Server error"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: sampleProfile,
      });

    const { unmount } = renderPublicProfile("/users/deleted-user");
    expect(await screen.findByText(/Kasutaja profiili ei leitud\./i)).toBeInTheDocument();
    unmount();

    renderPublicProfile();
    expect(await screen.findByText("Server error")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByRole("heading", { name: "Marten" })).toBeInTheDocument();
  });

  it("displays no-show reliability badge and late cancellation breakdown when present", async () => {
    vi.spyOn(UserService, "getPublicProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...sampleProfile,
        noShowCount: 2,
        acceptedCancellationCount: 3,
        lateCancellationCount: 2,
        reliableCompletionRatePercent: null,
        medianResponseMinutes: null,
      },
    });

    renderPublicProfile();

    expect(await screen.findByText("2 mitteilmumist")).toBeInTheDocument();
    expect(screen.getByText("Uus (<3 sõitu)")).toBeInTheDocument();
    expect(screen.getByText("Vastused puuduvad")).toBeInTheDocument();
    expect(screen.getByText("3 (2 hilist)")).toBeInTheDocument();
  });

  it("allows reporting a review on PublicProfile via ReportDialog with targetReviewId", async () => {
    const user = userEvent.setup();
    vi.spyOn(UserService, "getPublicProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: sampleProfile,
    });
    const reportSpy = vi.spyOn(ModerationService, "createReport").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rep-rev-1",
        reporterId: "user-99",
        reporterName: "Mari Tamm",
        targetReviewId: "rev-1",
        targetReviewIsDeleted: false,
        category: "Harassment",
        reason: "Solvav kättemaksu-arvustus",
        isDisputed: false,
        status: "Open",
        createdAt: "2026-12-12T10:00:00Z",
      },
    });

    renderPublicProfile();

    const reportButtons = await screen.findAllByRole("button", { name: /^Teata arvustusest$/i });
    await user.click(reportButtons[0]);

    await user.click(await screen.findByRole("combobox", { name: /Kategooria/i }));
    await user.click(screen.getByRole("option", { name: /Ahistamine/i }));
    await user.type(
      screen.getByPlaceholderText(/Selgita probleemi/i),
      "Solvav kättemaksu-arvustus"
    );
    await user.click(screen.getByRole("button", { name: /^Saada teade$/i }));

    await waitFor(() => {
      expect(reportSpy).toHaveBeenCalledWith(
        {
          targetReviewId: "rev-1",
          category: "Harassment",
          reason: "Solvav kättemaksu-arvustus",
        },
        "jwt-123"
      );
    });
    expect(
      await screen.findByText(/Sinu teade on administraatoritele edastatud/i)
    ).toBeInTheDocument();
  });

  it("renders public profile for anonymous visitors without requiring login and hides report buttons", async () => {
    const anonProfile: PublicUserProfileModel = {
      ...sampleProfile,
      recentReviews: {
        ...sampleProfile.recentReviews!,
        items: [
          {
            ...sampleProfile.recentReviews!.items![0],
            reviewerName: "Liis",
          },
        ],
      },
    };
    const spy = vi.spyOn(UserService, "getPublicProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: anonProfile,
    });

    renderPublicProfile("/users/user-42", EMPTY_AUTH);

    expect(await screen.findByRole("heading", { name: "Marten" })).toBeInTheDocument();
    expect(spy).toHaveBeenCalledWith("user-42", null, 1, 10, expect.any(AbortSignal));
    expect(screen.getByText("Liis")).toBeInTheDocument();
    expect(screen.queryByText("Liis Lepp")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Teata arvustusest$/i })).not.toBeInTheDocument();
  });

  it("filters reviews by All / As Driver / As Passenger and resets pagination to page 1 on filter change", async () => {
    const user = userEvent.setup();
    const driverOnlyReview = sampleProfile.recentReviews!.items![0];
    const passengerOnlyReview = sampleProfile.recentReviews!.items![1];

    const spy = vi
      .spyOn(UserService, "getPublicProfile")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          ...sampleProfile,
          recentReviews: {
            items: [driverOnlyReview],
            page: 1,
            pageSize: 10,
            totalCount: 2,
            totalPages: 2,
            hasMore: true,
          },
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          ...sampleProfile,
          recentReviews: {
            items: [passengerOnlyReview],
            page: 2,
            pageSize: 10,
            totalCount: 2,
            totalPages: 2,
            hasMore: false,
          },
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          ...sampleProfile,
          recentReviews: {
            items: [driverOnlyReview],
            page: 1,
            pageSize: 10,
            totalCount: 1,
            totalPages: 1,
            hasMore: false,
          },
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          ...sampleProfile,
          driverAverageRating: 5.0,
          driverReviewCount: 1,
          passengerAverageRating: null,
          passengerReviewCount: 0,
          recentReviews: {
            items: [],
            page: 1,
            pageSize: 10,
            totalCount: 0,
            totalPages: 0,
            hasMore: false,
          },
        },
      });

    renderPublicProfile();

    expect(await screen.findByText("Väga täpne ja sõbralik juht.")).toBeInTheDocument();

    // Advance to page 2 first
    await user.click(screen.getByRole("button", { name: /Go to page 2/i }));
    await waitFor(() => {
      expect(spy).toHaveBeenLastCalledWith("user-42", "jwt-123", 2, 10, expect.any(AbortSignal));
    });
    expect(await screen.findByText("Rasmus Rand")).toBeInTheDocument();

    // Switch to "As driver" -> must reset page to 1 and pass "Driver"
    await user.click(screen.getByRole("button", { name: /Juhina \(1\)/i }));
    await waitFor(() => {
      expect(spy).toHaveBeenLastCalledWith(
        "user-42",
        "jwt-123",
        1,
        10,
        expect.any(AbortSignal),
        "Driver"
      );
    });
    expect(await screen.findByText("Väga täpne ja sõbralik juht.")).toBeInTheDocument();
    expect(screen.queryByText("Rasmus Rand")).not.toBeInTheDocument();

    // Switch to "As passenger" -> shows empty-for-role message when 0 passenger reviews
    await user.click(screen.getByRole("button", { name: /Reisijana \(1\)/i }));
    await waitFor(() => {
      expect(spy).toHaveBeenLastCalledWith(
        "user-42",
        "jwt-123",
        1,
        10,
        expect.any(AbortSignal),
        "Passenger"
      );
    });
    expect(
      await screen.findByText(/Selles rollis pole veel kirjalikke hinnanguid\./i)
    ).toBeInTheDocument();
  });

  it("renders traveler bio, vibe chips, and spoken languages even with zero reviews in ET and EN", async () => {
    const zeroReviewProfile: PublicUserProfileModel = {
      ...sampleProfile,
      reviewCount: 0,
      driverReviewCount: 0,
      passengerReviewCount: 0,
      averageRating: null,
      driverAverageRating: null,
      passengerAverageRating: null,
      bio: "Täpne Tallinn–Tartu sõitja, kohvipeatused sobivad.",
      chattiness: "Moderate",
      musicPreference: "OpenToRequests",
      spokenLanguages: ["et", "en", "fi"],
      recentReviews: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 0,
        totalPages: 0,
        hasMore: false,
      },
    };

    vi.spyOn(UserService, "getPublicProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: zeroReviewProfile,
    });

    renderPublicProfile();

    expect(
      await screen.findByText("Täpne Tallinn–Tartu sõitja, kohvipeatused sobivad.")
    ).toBeInTheDocument();
    expect(screen.getByText("Mõõdukas vestlus")).toBeInTheDocument();
    expect(screen.getByText("Avatud soovidele")).toBeInTheDocument();
    expect(screen.getByTestId("public-profile-traveler-section")).toBeInTheDocument();
    expect(
      screen.getByText(/Sellel kasutajal pole veel kirjalikke hinnanguid/i)
    ).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });

    expect(screen.getByText("About this traveler")).toBeInTheDocument();
    expect(screen.getByText("Easygoing chat")).toBeInTheDocument();
    expect(screen.getByText("Open to requests")).toBeInTheDocument();
  });
});
