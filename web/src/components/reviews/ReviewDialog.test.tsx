import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ReviewService } from "../../services/ReviewService";
import RatingBadge from "./RatingBadge";
import ReviewDialog from "./ReviewDialog";
import VerifiedEmailBadge from "./VerifiedEmailBadge";

vi.mock("../../services/ReviewService", () => ({
  ReviewService: {
    create: vi.fn(),
  },
}));

describe("RatingBadge & ReviewDialog", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("renders formatted average rating and review count, or hides when empty", () => {
    const { rerender } = render(<RatingBadge averageRating={4.75} reviewCount={12} />);
    expect(screen.getByText("4.8 (12)")).toBeInTheDocument();

    rerender(<RatingBadge averageRating={null} reviewCount={0} />);
    expect(screen.queryByText(/Hinnanguid pole veel/i)).not.toBeInTheDocument();

    rerender(<RatingBadge averageRating={null} reviewCount={0} showNoReviews />);
    expect(screen.getByText(/Hinnanguid pole veel/i)).toBeInTheDocument();
  });

  it("renders VerifiedEmailBadge only when verified is true", () => {
    const { rerender } = render(<VerifiedEmailBadge verified={false} />);
    expect(screen.queryByText(/E-mail kinnitatud/i)).not.toBeInTheDocument();

    rerender(<VerifiedEmailBadge verified />);
    expect(screen.getByText(/E-mail kinnitatud/i)).toBeInTheDocument();
  });

  it("submits rating and comment and invokes onSubmitted", async () => {
    const onClose = vi.fn();
    const onSubmitted = vi.fn();
    vi.mocked(ReviewService.create).mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rev-1",
        transportId: "tr-1",
        reviewerId: "user-1",
        reviewerName: "Mari Tamm",
        revieweeId: "user-2",
        rating: 5,
        comment: "Väga hea sõit!",
        isPublished: false,
        publishedAt: null,
        createdAt: "2026-12-08T00:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <ReviewDialog
        open
        transportId="tr-1"
        counterpartName="Rasmus Rand"
        routeLabel="Tallinn → Tartu"
        jwt="fake-jwt"
        onClose={onClose}
        onSubmitted={onSubmitted}
      />
    );

    expect(screen.getByText(/14-päevane hindamisaken/i)).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText(/Jaga oma kogemust/i), "Väga hea sõit!");
    await user.click(screen.getByRole("button", { name: /Saada hinnang/i }));

    await waitFor(() => {
      expect(ReviewService.create).toHaveBeenCalledWith(
        { transportId: "tr-1", rating: 5, comment: "Väga hea sõit!" },
        "fake-jwt"
      );
    });
    expect(onSubmitted).toHaveBeenCalledWith(
      "tr-1",
      expect.objectContaining({ id: "rev-1", isPublished: false })
    );
    expect(onClose).toHaveBeenCalled();
  });

  it("displays backend error when submission fails", async () => {
    vi.mocked(ReviewService.create).mockResolvedValue({
      ok: false,
      statusCode: 409,
      messages: ["You have already reviewed this ride."],
    });

    const user = userEvent.setup();
    render(
      <ReviewDialog
        open
        transportId="tr-1"
        jwt="fake-jwt"
        onClose={vi.fn()}
        onSubmitted={vi.fn()}
      />
    );

    await user.click(screen.getByRole("button", { name: /Saada hinnang/i }));
    expect(await screen.findByText("You have already reviewed this ride.")).toBeInTheDocument();
  });
});
