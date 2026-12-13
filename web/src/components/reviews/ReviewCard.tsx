import { Card, CardContent, Chip, Rating, Stack, Typography } from "@mui/material";
import type { ReactNode } from "react";
import { useTranslation } from "react-i18next";
import type { ReviewModel } from "../../api/types";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import type { SupportedLanguage } from "../../i18n";

export interface ReviewCardProps {
  review: ReviewModel;
  lang: SupportedLanguage;
  action?: ReactNode;
}

const ReviewCard = ({ review, lang, action }: ReviewCardProps) => {
  const { t } = useTranslation();

  return (
    <Card variant="outlined">
      <CardContent>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems={{ xs: "flex-start", sm: "center" }}
          spacing={1}
          sx={{ mb: review.comment ? 1 : 0 }}
        >
          <Stack direction="row" spacing={1.5} alignItems="center" flexWrap="wrap" useFlexGap>
            <Rating value={review.rating ?? 0} readOnly size="small" />
            <Typography variant="subtitle2" fontWeight={600}>
              {review.reviewerName || t("common.user")}
            </Typography>
            {review.revieweeRole ? (
              <Chip
                size="small"
                variant="outlined"
                label={
                  review.revieweeRole === "Driver"
                    ? t("reliability.roleDriver")
                    : t("reliability.rolePassenger")
                }
              />
            ) : null}
            {review.originCity && review.destinationCity ? (
              <Typography variant="caption" color="text.secondary">
                {review.originCity} → {review.destinationCity}
              </Typography>
            ) : null}
          </Stack>
          <Stack direction="row" spacing={1} alignItems="center">
            <Typography variant="caption" color="text.secondary">
              {review.createdAt ? ToTextHelper.dateToText(review.createdAt, lang) : ""}
            </Typography>
            {action}
          </Stack>
        </Stack>
        {review.comment ? (
          <Typography variant="body2" sx={{ whiteSpace: "pre-line" }}>
            {review.comment}
          </Typography>
        ) : null}
      </CardContent>
    </Card>
  );
};

export default ReviewCard;
