import { StarRounded as StarIcon } from "@mui/icons-material";
import { Chip } from "@mui/material";
import { useTranslation } from "react-i18next";

export interface RatingBadgeProps {
  averageRating?: number | null;
  reviewCount?: number | null;
  showNoReviews?: boolean;
}

const RatingBadge = ({ averageRating, reviewCount, showNoReviews = false }: RatingBadgeProps) => {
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
        label={t("reviews.noReviewsYet")}
        sx={{ color: "text.secondary", borderColor: "divider" }}
      />
    );
  }

  const formatted = averageRating.toFixed(1);
  return (
    <Chip
      size="small"
      variant="outlined"
      icon={<StarIcon fontSize="small" sx={{ color: "warning.main" }} />}
      label={`${formatted} (${count})`}
      aria-label={t("reviews.badgeAria", { rating: formatted, count })}
      sx={{
        fontWeight: 600,
        borderColor: "divider",
        "& .MuiChip-icon": { color: "warning.main" },
      }}
    />
  );
};

export default RatingBadge;
