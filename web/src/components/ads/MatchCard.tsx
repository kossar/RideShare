import { ChatBubbleOutline as ChatIcon } from "@mui/icons-material";
import {
  Alert,
  Badge,
  Button,
  Card,
  CardContent,
  Chip,
  Link,
  Stack,
  Typography,
} from "@mui/material";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { TransportMatchModel } from "../../api/types";
import RatingBadge from "../reviews/RatingBadge";
import VerifiedEmailBadge from "../reviews/VerifiedEmailBadge";

export interface ChatTarget {
  transportId: string;
  counterpartUserId?: string | null;
  counterpartName?: string | null;
  readOnly: boolean;
}

export function getMatchStatusBadge(
  status: string | null | undefined,
  t: TFunction
): {
  label: string;
  color: "default" | "info" | "success" | "error" | "warning";
} {
  switch (status) {
    case "Submitted":
      return { label: t("common.status.submitted"), color: "info" };
    case "Accepted":
      return { label: t("common.status.accepted"), color: "success" };
    case "Denied":
      return { label: t("common.status.denied"), color: "error" };
    case "Cancelled":
      return { label: t("common.status.cancelled"), color: "warning" };
    case "Completed":
      return { label: t("common.status.completed"), color: "default" };
    default:
      return { label: status ?? "-", color: "default" };
  }
}

export interface MatchCardProps {
  match: TransportMatchModel;
  isNeed: boolean;
  isBusy: boolean;
  onOpenChat: (target: ChatTarget) => void;
  onDecision: (matchId: string, action: "accept" | "decline") => void;
  onRequestCancel: (matchId: string) => void;
}

export const MatchCard = ({
  match,
  isNeed,
  isBusy,
  onOpenChat,
  onDecision,
  onRequestCancel,
}: MatchCardProps) => {
  const { t } = useTranslation();
  const badge = getMatchStatusBadge(match.status, t);
  const submitterName = match.submitter
    ? `${match.submitter.firstName} ${match.submitter.lastName}`.trim()
    : null;
  const isContactUnlocked = Boolean(
    match.contactUnlocked ||
    match.submitter?.contactUnlocked ||
    match.status === "Accepted" ||
    match.status === "Completed"
  );

  return (
    <Card variant="outlined">
      <CardContent>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems={{ xs: "flex-start", sm: "center" }}
          spacing={1}
          sx={{ mb: 1 }}
        >
          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
            <Typography variant="subtitle1" fontWeight={600}>
              {match.submitterUserId && submitterName ? (
                <Link
                  component={RouterLink}
                  to={`/users/${match.submitterUserId}`}
                  underline="hover"
                >
                  {submitterName}
                </Link>
              ) : (
                submitterName || t("common.user")
              )}
            </Typography>
            {match.submitter ? (
              <>
                <RatingBadge
                  averageRating={match.submitter.averageRating}
                  reviewCount={match.submitter.reviewCount}
                />
                <VerifiedEmailBadge verified={match.submitter.emailConfirmed} />
              </>
            ) : null}
          </Stack>
          <Chip label={badge.label} color={badge.color} size="small" />
        </Stack>

        <Stack spacing={0.5} sx={{ mb: 1.5 }}>
          {isContactUnlocked && match.submitter?.email ? (
            <Typography variant="body2">
              <strong>{t("auth.email")}:</strong>{" "}
              <Link href={`mailto:${match.submitter.email}`}>{match.submitter.email}</Link>
            </Typography>
          ) : null}
          {isContactUnlocked && match.submitter?.phoneNumber ? (
            <Typography variant="body2">
              <strong>{t("auth.phone")}:</strong>{" "}
              <Link href={`tel:${match.submitter.phoneNumber}`}>{match.submitter.phoneNumber}</Link>
            </Typography>
          ) : null}
          <Typography variant="body2">
            <strong>
              {isNeed ? t("matching.availableSeatsLabel") : t("matching.requestedSeatsLabel")}
            </strong>{" "}
            {isNeed ? match.availableSeatCount : match.personCount} &bull;{" "}
            <strong>{t("ads.fields.price")}:</strong> {match.price ?? 0} €
          </Typography>
          {isNeed && match.vehicle ? (
            <Typography variant="body2">
              <strong>{t("ads.fields.vehicle")}:</strong>{" "}
              {[match.vehicle.make, match.vehicle.model].filter(Boolean).join(" ") ||
                t("common.vehicle")}
              {isContactUnlocked && match.vehicle.number ? ` (${match.vehicle.number})` : ""}
            </Typography>
          ) : null}
          {match.description ? (
            <Typography variant="body2" color="text.secondary">
              {match.description}
            </Typography>
          ) : null}
          {!isContactUnlocked && match.status === "Submitted" ? (
            <Alert severity="info" sx={{ mt: 0.5 }}>
              {t("matching.contactPrivacyNotice")}
            </Alert>
          ) : null}
          {match.status === "Cancelled" && match.cancellationReason ? (
            <Typography variant="body2" color="text.secondary">
              <strong>{t("matching.cancellationReasonLabel")}</strong> {match.cancellationReason}
            </Typography>
          ) : null}
        </Stack>

        <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
          {match.id ? (
            <Badge badgeContent={match.unreadMessageCount ?? 0} color="error" max={99}>
              <Button
                size="small"
                variant="outlined"
                startIcon={<ChatIcon fontSize="small" />}
                aria-label={
                  (match.unreadMessageCount ?? 0) > 0
                    ? `${t("chat.openChat")} (${t("chat.unreadAria", { count: match.unreadMessageCount })})`
                    : undefined
                }
                onClick={() =>
                  onOpenChat({
                    transportId: match.id!,
                    counterpartUserId: match.submitterUserId ?? null,
                    counterpartName: submitterName,
                    readOnly: match.status === "Denied" || match.status === "Cancelled",
                  })
                }
              >
                {t("chat.openChat")}
              </Button>
            </Badge>
          ) : null}
          {match.canDecide && match.id ? (
            <>
              <Button
                size="small"
                variant="contained"
                color="success"
                disabled={isBusy}
                onClick={() => onDecision(match.id!, "accept")}
              >
                {t("matching.accept")}
              </Button>
              <Button
                size="small"
                variant="outlined"
                color="error"
                disabled={isBusy}
                onClick={() => onDecision(match.id!, "decline")}
              >
                {t("matching.decline")}
              </Button>
            </>
          ) : null}
          {!match.canDecide && match.canCancel && match.id ? (
            <Button
              size="small"
              variant="outlined"
              color="warning"
              disabled={isBusy}
              onClick={() => onRequestCancel(match.id!)}
            >
              {t("common.cancel")}
            </Button>
          ) : null}
        </Stack>
      </CardContent>
    </Card>
  );
};

export interface ActiveUserMatchCardProps {
  match: TransportMatchModel;
  isNeed: boolean;
  isBusy: boolean;
  adOwnerUserId?: string;
  onOpenChat: (target: ChatTarget) => void;
  onRequestCancel: (matchId: string) => void;
}

export const ActiveUserMatchCard = ({
  match,
  isNeed,
  isBusy,
  adOwnerUserId,
  onOpenChat,
  onRequestCancel,
}: ActiveUserMatchCardProps) => {
  const { t } = useTranslation();
  const badge = getMatchStatusBadge(match.status, t);

  return (
    <Card variant="outlined">
      <CardContent>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems={{ xs: "flex-start", sm: "center" }}
          spacing={1}
          sx={{ mb: 1 }}
        >
          <Typography variant="subtitle1">
            {isNeed ? t("matching.yourOffer") : t("matching.yourRequest")}
          </Typography>
          <Chip label={badge.label} color={badge.color} size="small" />
        </Stack>
        <Typography variant="body2" sx={{ mb: 1.5 }}>
          <strong>{isNeed ? t("matching.seatsLabel") : t("matching.peopleLabel")}</strong>{" "}
          {isNeed ? match.availableSeatCount : match.personCount} &bull;{" "}
          <strong>{t("ads.fields.price")}:</strong> {match.price ?? 0} €
        </Typography>
        {!match.contactUnlocked && match.status === "Submitted" ? (
          <Alert severity="info" sx={{ mb: 1.5 }}>
            {t("matching.contactPrivacyNotice")}
          </Alert>
        ) : null}
        <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
          {match.id ? (
            <Badge badgeContent={match.unreadMessageCount ?? 0} color="error" max={99}>
              <Button
                variant="outlined"
                size="small"
                startIcon={<ChatIcon fontSize="small" />}
                aria-label={
                  (match.unreadMessageCount ?? 0) > 0
                    ? `${t("chat.openChat")} (${t("chat.unreadAria", { count: match.unreadMessageCount })})`
                    : undefined
                }
                onClick={() =>
                  onOpenChat({
                    transportId: match.id!,
                    counterpartUserId: adOwnerUserId ?? null,
                    counterpartName: null,
                    readOnly: match.status === "Denied" || match.status === "Cancelled",
                  })
                }
              >
                {t("chat.openChat")}
              </Button>
            </Badge>
          ) : null}
          {match.canCancel && match.id ? (
            <Button
              variant="outlined"
              color="error"
              size="small"
              disabled={isBusy}
              onClick={() => onRequestCancel(match.id!)}
            >
              {t("common.cancel")}
            </Button>
          ) : null}
        </Stack>
      </CardContent>
    </Card>
  );
};
