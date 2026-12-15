import BoltRoundedIcon from "@mui/icons-material/BoltRounded";
import { Chip, type ChipProps } from "@mui/material";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";

export interface InstantBookBadgeProps {
  size?: ChipProps["size"];
  variant?: ChipProps["variant"];
}

export function formatInstantBookGuardrailsSummary(
  verifiedOnly: boolean,
  minRating: number | null | undefined,
  t: TFunction
): string {
  const parts: string[] = [];
  if (verifiedOnly) {
    parts.push(t("ads.instantBook.verifiedOnlyLabel"));
  }
  if (typeof minRating === "number" && Number.isFinite(minRating)) {
    parts.push(t("ads.instantBook.minRatingShort", { rating: minRating }));
  }
  return parts.join(" · ");
}

const InstantBookBadge = ({ size = "small", variant = "filled" }: InstantBookBadgeProps) => {
  const { t } = useTranslation();

  return (
    <Chip
      icon={<BoltRoundedIcon fontSize="small" />}
      label={t("ads.instantBook.badge")}
      size={size}
      color="success"
      variant={variant}
    />
  );
};

export default InstantBookBadge;
