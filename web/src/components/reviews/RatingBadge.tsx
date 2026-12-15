import StarIcon from "@mui/icons-material/StarRounded";
import { Chip } from "@mui/material";
import { useTranslation } from "react-i18next";

export interface RatingBadgeProps {
  averageRating?: number | null;
  reviewCount?: number | null;
  showNoReviews?: boolean;
  prefix?: string;
  noReviewsLabel?: string;
}

const RatingBadge = ({
  averageRating,
  reviewCount,
  showNoReviews = false,
  prefix,
  noReviewsLabel,
}: RatingBadgeProps) => {
  const { t } = useTranslation();
  const count = reviewCount ?? 0;

  if (count <= 0 || averageRating == null) {
    if (!showNoReviews) {
      return null;
    }
    return (
      <Chip
        size="small"
        variant="outlined"
        label={noReviewsLabel ?? t("reviews.noReviewsYet")}
        sx={{ color: "text.secondary", borderColor: "divider" }}
      />
    );
  }

  const formatted = averageRating.toFixed(1);
  const label = prefix ? `${prefix}: ${formatted} (${count})` : `${formatted} (${count})`;
  const baseAria = t("reviews.badgeAria", { rating: formatted, count });
  return (
    <Chip
      size="small"
      variant="outlined"
      icon={<StarIcon fontSize="small" sx={{ color: "warning.main" }} />}
      label={label}
      aria-label={prefix ? `${prefix}: ${baseAria}` : baseAria}
      sx={{
        fontWeight: 600,
        borderColor: "divider",
        "& .MuiChip-icon": { color: "warning.main" },
      }}
    />
  );
};

export interface RoleRatingBadgeProps {
  reviewRole: "Driver" | "Passenger";
  overallReviewCount?: number | null;
  driverAverageRating?: number | null;
  driverReviewCount?: number | null;
  passengerAverageRating?: number | null;
  passengerReviewCount?: number | null;
  alwaysShow?: boolean;
}

export const RoleRatingBadge = ({
  reviewRole,
  overallReviewCount,
  driverAverageRating,
  driverReviewCount,
  passengerAverageRating,
  passengerReviewCount,
  alwaysShow = false,
}: RoleRatingBadgeProps) => {
  const { t } = useTranslation();
  const roleAverage = reviewRole === "Driver" ? driverAverageRating : passengerAverageRating;
  const roleCount = reviewRole === "Driver" ? driverReviewCount : passengerReviewCount;

  if (typeof roleCount !== "number") {
    return null;
  }

  const hasOverallOrRoleReviews = (overallReviewCount ?? 0) > 0 || roleCount > 0;
  if (!alwaysShow && !hasOverallOrRoleReviews) {
    return null;
  }

  const roleLabel = t(
    reviewRole === "Driver" ? "reliability.roleDriver" : "reliability.rolePassenger"
  );
  return (
    <RatingBadge
      averageRating={roleAverage}
      reviewCount={roleCount}
      prefix={roleLabel}
      noReviewsLabel={t("reviews.roleNoReviews", { role: roleLabel })}
      showNoReviews
    />
  );
};

export default RatingBadge;
