import BoltRoundedIcon from "@mui/icons-material/BoltRounded";
import { Chip, type ChipProps } from "@mui/material";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";

export interface InstantBookBadgeProps {
  size?: ChipProps["size"];
  variant?: ChipProps["variant"];
  color?: ChipProps["color"];
}

export function formatInstantBookGuardrailsSummary(
  verifiedOnly: boolean,
  minRating: number | null | undefined,
  t: TFunction,
  excludeRecentNoShows = false
): string {
  const parts: string[] = [];
  if (verifiedOnly) {
    parts.push(t("ads.instantBook.verifiedOnlyLabel"));
  }
  if (excludeRecentNoShows) {
    parts.push(t("ads.instantBook.excludeRecentNoShowsShort"));
  }
  if (typeof minRating === "number" && Number.isFinite(minRating)) {
    parts.push(t("ads.instantBook.minRatingShort", { rating: minRating }));
  }
  return parts.join(" · ");
}

export function resolveInstantBookIneligibleMessage(
  reason: string | null | undefined,
  minRating: number | null | undefined,
  t: TFunction
): string {
  const hasMinRating = typeof minRating === "number" && Number.isFinite(minRating);
  switch (reason) {
    case "EmailNotVerified":
      return t("ads.instantBook.ineligibleEmailNotVerified");
    case "MinRatingNotMet":
      return hasMinRating
        ? t("ads.instantBook.ineligibleMinRatingNotMet", { rating: minRating })
        : t("ads.instantBook.ineligibleMinRatingGeneric");
    case "EmailNotVerifiedAndMinRatingNotMet":
      return hasMinRating
        ? t("ads.instantBook.ineligibleBoth", { rating: minRating })
        : t("ads.instantBook.ineligibleGeneric");
    case "ReliabilityGuardrailNotMet":
      return t("ads.instantBook.ineligibleReliabilityGuardrail");
    default:
      return t("ads.instantBook.ineligibleGeneric");
  }
}

const InstantBookBadge = ({
  size = "small",
  variant = "filled",
  color = "success",
}: InstantBookBadgeProps) => {
  const { t } = useTranslation();

  return (
    <Chip
      icon={<BoltRoundedIcon fontSize="small" />}
      label={t("ads.instantBook.badge")}
      size={size}
      color={color}
      variant={variant}
    />
  );
};

export default InstantBookBadge;
