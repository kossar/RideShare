import ReplayIcon from "@mui/icons-material/Replay";
import ShareIcon from "@mui/icons-material/Share";
import SwapHorizIcon from "@mui/icons-material/SwapHoriz";
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  CardHeader,
  Chip,
  CircularProgress,
  Container,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Skeleton,
  Stack,
} from "@mui/material";
import { useCallback, useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import type {
  CreateUpdateLocationModel,
  TransportAdListModel,
  TransportNeedModel,
  TransportOfferModel,
  UpdateTransportNeedRequest,
  UpdateTransportOfferRequest,
} from "../../api/types";
import AdDetailView from "../../components/ads/AdDetailView";
import AdEditForm, { toDateTimeLocalValue } from "../../components/ads/AdEditForm";
import CloneRideDialog, { type CloneRideTarget } from "../../components/ads/CloneRideDialog";
import { isDepartureWithin24Hours } from "../../components/ads/CancelMatchDialog";
import DeleteListingDialog from "../../components/ads/DeleteListingDialog";
import OppositeSideSuggestionsCard from "../../components/ads/OppositeSideSuggestionsCard";
import Errors from "../../components/Errors";
import BlockUserDialog from "../../components/moderation/BlockUserDialog";
import ReportDialog from "../../components/moderation/ReportDialog";
import { CTransportNeeds, CTransportOffers } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { useSnackbar } from "../../context/SnackbarContext";
import { toStopLocationPayloads } from "../../helpers/adWizardHelpers";
import { getUserIdFromToken } from "../../helpers/authStorage";
import {
  computeOfferEditSeatFloor,
  getOrderedBookedStopIds,
  validateBookedStopsIntegrity,
} from "../../helpers/multiStopHelpers";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import type { EditAdFormValues } from "../../validation/schemas";

export type AdDetailType = "need" | "offer";

export interface AdDetailProps {
  type: AdDetailType;
}

function hasMaterialChanges(
  ad: TransportNeedModel | TransportOfferModel,
  values: EditAdFormValues,
  isNeed: boolean
): boolean {
  const trimOrEmpty = (v?: string | null) => v?.trim() ?? "";
  if (toDateTimeLocalValue(ad.startAt) !== values.startAt) {
    return true;
  }

  if (
    trimOrEmpty(values.startCountry) !== trimOrEmpty(ad.startLocation?.country) ||
    trimOrEmpty(values.startProvince) !== trimOrEmpty(ad.startLocation?.province) ||
    trimOrEmpty(values.startCity) !== trimOrEmpty(ad.startLocation?.city) ||
    trimOrEmpty(values.startAddress) !== trimOrEmpty(ad.startLocation?.address) ||
    trimOrEmpty(values.startDescription) !== trimOrEmpty(ad.startLocation?.description) ||
    (values.startLatitude ?? null) !== (ad.startLocation?.latitude ?? null) ||
    (values.startLongitude ?? null) !== (ad.startLocation?.longitude ?? null)
  ) {
    return true;
  }

  if (
    trimOrEmpty(values.destCountry) !== trimOrEmpty(ad.destinationLocation?.country) ||
    trimOrEmpty(values.destProvince) !== trimOrEmpty(ad.destinationLocation?.province) ||
    trimOrEmpty(values.destCity) !== trimOrEmpty(ad.destinationLocation?.city) ||
    trimOrEmpty(values.destAddress) !== trimOrEmpty(ad.destinationLocation?.address) ||
    trimOrEmpty(values.destDescription) !== trimOrEmpty(ad.destinationLocation?.description) ||
    (values.destLatitude ?? null) !== (ad.destinationLocation?.latitude ?? null) ||
    (values.destLongitude ?? null) !== (ad.destinationLocation?.longitude ?? null)
  ) {
    return true;
  }

  if (Number(values.price) !== Number(ad.price ?? 0)) {
    return true;
  }

  if (isNeed) {
    return Number(values.count) !== Number((ad as TransportNeedModel).personCount ?? 0);
  }

  const offer = ad as TransportOfferModel;
  const existingStops = [...(offer.stopLocations ?? [])].sort(
    (a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0)
  );
  const incomingStops = values.stopLocations ?? [];
  const stopsChanged =
    existingStops.length !== incomingStops.length ||
    existingStops.some((e, idx) => {
      const inc = incomingStops[idx];
      return (
        trimOrEmpty(inc.city) !== trimOrEmpty(e.city) ||
        trimOrEmpty(inc.address) !== trimOrEmpty(e.address) ||
        (inc.latitude ?? null) !== (e.latitude ?? null) ||
        (inc.longitude ?? null) !== (e.longitude ?? null) ||
        (inc.estimatedOffsetMinutes ?? null) !== (e.estimatedOffsetMinutes ?? null) ||
        (inc.priceFromStart ?? null) !== (e.priceFromStart ?? null)
      );
    });

  return (
    stopsChanged ||
    Number(values.count) !== Number(offer.availableSeatCount ?? 0) ||
    trimOrEmpty(values.vehicleMake) !== trimOrEmpty(offer.vehicle?.make) ||
    trimOrEmpty(values.vehicleModel) !== trimOrEmpty(offer.vehicle?.model) ||
    trimOrEmpty(values.vehicleColor) !== trimOrEmpty(offer.vehicle?.color) ||
    trimOrEmpty(values.vehicleNumber) !== trimOrEmpty(offer.vehicle?.number)
  );
}

const AdDetail = ({ type }: AdDetailProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { id } = useParams<{ id: string }>();
  const [searchParams] = useSearchParams();
  const autoEditRequested = searchParams.get("edit") === "1";
  const autoEditHandledRef = useRef(false);
  const appState = useContext(AppContext);
  const { showSnackbar } = useSnackbar();
  const navigate = useNavigate();

  const isNeed = type === "need";
  const endpoint = isNeed ? CTransportNeeds : CTransportOffers;
  const listPath = isNeed ? "/transportneeds" : "/transportoffers";

  const [ad, setAd] = useState<TransportNeedModel | TransportOfferModel | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [isEditing, setIsEditing] = useState(false);
  const [actionErrors, setActionErrors] = useState<string[]>([]);
  const [deleteDialogOpen, setDeleteDialogOpen] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [pendingEditPayload, setPendingEditPayload] = useState<
    UpdateTransportNeedRequest | UpdateTransportOfferRequest | null
  >(null);
  const [savingConfirmedEdit, setSavingConfirmedEdit] = useState(false);
  const [liveActiveMatchCount, setLiveActiveMatchCount] = useState<number | null>(null);
  const [reportDialogOpen, setReportDialogOpen] = useState(false);
  const [reportSuccess, setReportSuccess] = useState(false);
  const [blockDialogOpen, setBlockDialogOpen] = useState(false);
  const [blockSuccess, setBlockSuccess] = useState(false);
  const [blockUpcomingAcceptedWarning, setBlockUpcomingAcceptedWarning] = useState(false);
  const [suggestions, setSuggestions] = useState<TransportAdListModel[]>([]);
  const [suggestionsTotalCount, setSuggestionsTotalCount] = useState(0);
  const [cloneTarget, setCloneTarget] = useState<CloneRideTarget | null>(null);
  const requestIdRef = useRef(0);
  const loadControllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef(appState.auth.token);
  tokenRef.current = appState.auth.token;
  const currentUserId = getUserIdFromToken(appState.auth.token);

  const loadAd = useCallback(
    async (options?: { silent?: boolean }) => {
      const token = tokenRef.current;
      if (!id || getUserIdFromToken(token) !== currentUserId) {
        setLoading(false);
        return;
      }

      loadControllerRef.current?.abort();
      const controller = new AbortController();
      loadControllerRef.current = controller;

      const reqId = ++requestIdRef.current;
      if (!options?.silent) {
        setLoading(true);
      }
      setLoadError(null);
      const result = await BaseService.get<TransportNeedModel | TransportOfferModel>(
        endpoint,
        id,
        token,
        controller.signal
      );
      if (reqId !== requestIdRef.current || controller.signal.aborted || result.aborted) {
        return;
      }
      if (result.ok && result.data) {
        setAd(result.data);
        if (autoEditRequested && result.data.isOwner && !autoEditHandledRef.current) {
          autoEditHandledRef.current = true;
          setIsEditing(true);
        }
      } else {
        setLoadError(result.messages?.filter(Boolean).join(" ") || "");
      }
      setLoading(false);
    },
    [autoEditRequested, currentUserId, endpoint, id]
  );

  useEffect(() => {
    autoEditHandledRef.current = false;
    setIsEditing(false);
    setActionErrors([]);
    setPendingEditPayload(null);
    setLiveActiveMatchCount(null);
    setSuggestions([]);
    setSuggestionsTotalCount(0);
    void loadAd();
    return () => {
      requestIdRef.current += 1;
      loadControllerRef.current?.abort();
    };
  }, [loadAd]);

  useEffect(() => {
    const token = appState.auth.token;
    const adId = ad?.id;
    const isAdPublic = ad?.isAd !== false;
    const expired = Boolean(
      ad?.startAt &&
      !Number.isNaN(new Date(ad.startAt).getTime()) &&
      new Date(ad.startAt).getTime() <= Date.now()
    );
    if (!token || !adId || !isAdPublic || expired) {
      setSuggestions([]);
      setSuggestionsTotalCount(0);
      return;
    }

    const controller = new AbortController();
    const loadSuggestions = async () => {
      const res = await TransportService.getSuggestions(
        isNeed ? "Need" : "Offer",
        adId,
        token,
        1,
        5,
        controller.signal
      );
      if (controller.signal.aborted || res?.aborted) {
        return;
      }
      if (res?.ok && res.data) {
        setSuggestions(res.data.items);
        setSuggestionsTotalCount(res.data.totalCount);
      }
    };

    void loadSuggestions();
    return () => {
      controller.abort();
    };
  }, [ad?.id, ad?.isAd, ad?.startAt, appState.auth.token, isNeed]);

  const submitEditPayload = async (
    payload: UpdateTransportNeedRequest | UpdateTransportOfferRequest
  ) => {
    const token = tokenRef.current;
    if (!id || !token) return;

    const result = await BaseService.put(endpoint, id, payload, token);
    if (result.ok) {
      setIsEditing(false);
      showSnackbar(t("ads.detail.updatedSuccess"), "success");
      await loadAd();
    } else {
      setActionErrors(result.messages ?? [t("ads.detail.updateFailed")]);
    }
  };

  const onSaveEdit = async (values: EditAdFormValues) => {
    const token = tokenRef.current;
    if (!id || !token || !ad) return;

    setActionErrors([]);

    const parsedDate = new Date(values.startAt);
    if (Number.isNaN(parsedDate.getTime())) {
      setActionErrors([t("ads.detail.invalidStartAt")]);
      return;
    }
    if (parsedDate.getTime() <= Date.now()) {
      setActionErrors([t("ads.detail.startAtMustBeFuture")]);
      return;
    }

    if (!isNeed) {
      const offerAd = ad as TransportOfferModel;
      const { minEditableSeats } = computeOfferEditSeatFloor(offerAd);
      if (!Number.isInteger(values.count) || values.count < minEditableSeats) {
        setActionErrors([
          t("validation.availableSeatsOccupiedMin", {
            count: minEditableSeats,
            min: minEditableSeats,
          }),
        ]);
        return;
      }

      const orderedBookedIds = getOrderedBookedStopIds(offerAd);
      if (orderedBookedIds.length > 0) {
        const stopViolation = validateBookedStopsIntegrity(
          values.stopLocations ?? [],
          orderedBookedIds
        );
        if (stopViolation === "removed") {
          setActionErrors([t("validation.bookedStopsRemoved")]);
          return;
        }
        if (stopViolation === "reordered") {
          setActionErrors([t("validation.bookedStopsReordered")]);
          return;
        }
      }
    }

    const selectedStartLocationId = values.startLocationId?.trim() || null;
    const selectedDestLocationId = values.destLocationId?.trim() || null;
    const selectedVehicleId = values.vehicleId?.trim() || null;

    const startLocation: CreateUpdateLocationModel | undefined = selectedStartLocationId
      ? undefined
      : {
          id: ad.startLocation?.id,
          country: values.startCountry.trim(),
          province: values.startProvince?.trim() || null,
          city: values.startCity.trim(),
          address: values.startAddress.trim(),
          description: values.startDescription?.trim() || null,
          latitude: values.startLatitude ?? null,
          longitude: values.startLongitude ?? null,
        };

    const destinationLocation: CreateUpdateLocationModel | undefined = selectedDestLocationId
      ? undefined
      : {
          id: ad.destinationLocation?.id,
          country: values.destCountry.trim(),
          province: values.destProvince?.trim() || null,
          city: values.destCity.trim(),
          address: values.destAddress.trim(),
          description: values.destDescription?.trim() || null,
          latitude: values.destLatitude ?? null,
          longitude: values.destLongitude ?? null,
        };

    const payload: UpdateTransportNeedRequest | UpdateTransportOfferRequest = isNeed
      ? ({
          id: ad.id,
          startLocationId: selectedStartLocationId,
          destinationLocationId: selectedDestLocationId,
          startLocation,
          destinationLocation,
          personCount: values.count,
          price: values.price,
          description: values.description?.trim() || null,
          startAt: parsedDate.toISOString(),
          luggageSize: values.luggageSize ?? null,
          petsAllowed: values.petsAllowed ?? null,
          smokingAllowed: values.smokingAllowed ?? null,
          flexiblePickup: values.flexiblePickup ?? null,
        } satisfies UpdateTransportNeedRequest)
      : ({
          id: ad.id,
          startLocationId: selectedStartLocationId,
          destinationLocationId: selectedDestLocationId,
          vehicleId: selectedVehicleId,
          startLocation,
          destinationLocation,
          stopLocations: toStopLocationPayloads(values.stopLocations ?? []),
          vehicle: selectedVehicleId
            ? undefined
            : {
                id: (ad as TransportOfferModel).vehicle?.id,
                make: values.vehicleMake?.trim() || null,
                model: values.vehicleModel?.trim() || null,
                color: values.vehicleColor?.trim() || null,
                defaultSeatCount: (ad as TransportOfferModel).vehicle?.defaultSeatCount ?? null,
                number: values.vehicleNumber?.trim() ?? "",
              },
          availableSeatCount: values.count,
          price: values.price,
          acceptedPaymentMethods: values.acceptedPaymentMethods ?? [],
          paymentInstructions: values.paymentInstructions?.trim() || null,
          description: values.description?.trim() || null,
          startAt: parsedDate.toISOString(),
          luggageSize: values.luggageSize ?? null,
          petsAllowed: values.petsAllowed ?? null,
          smokingAllowed: values.smokingAllowed ?? null,
          flexiblePickup: values.flexiblePickup ?? null,
          instantBookEnabled: Boolean(values.instantBookEnabled),
          instantBookVerifiedOnly: Boolean(
            values.instantBookEnabled && values.instantBookVerifiedOnly
          ),
          instantBookExcludeRecentNoShows: Boolean(
            values.instantBookEnabled && values.instantBookExcludeRecentNoShows
          ),
          instantBookMinRating: values.instantBookEnabled
            ? (values.instantBookMinRating ?? null)
            : null,
        } satisfies UpdateTransportOfferRequest);

    if (affectedUpcomingMatchCount > 0 && hasMaterialChanges(ad, values, isNeed)) {
      setPendingEditPayload(payload);
      return;
    }

    await submitEditPayload(payload);
  };

  const handleConfirmEdit = async () => {
    if (!pendingEditPayload) return;
    const payload = pendingEditPayload;
    setSavingConfirmedEdit(true);
    setActionErrors([]);
    await submitEditPayload(payload);
    setSavingConfirmedEdit(false);
    setPendingEditPayload(null);
  };

  const handleConfirmDelete = async (reason?: string) => {
    const token = tokenRef.current;
    if (!id || !token) return;

    setDeleting(true);
    setActionErrors([]);
    const result = reason
      ? await BaseService.delete(endpoint, id, token, undefined, { reason })
      : await BaseService.delete(endpoint, id, token);
    setDeleting(false);
    setDeleteDialogOpen(false);

    if (result.ok) {
      showSnackbar(t("ads.detail.deletedSuccess"), "success");
      navigate(listPath);
    } else {
      setActionErrors(result.messages ?? [t("ads.detail.deleteFailed")]);
    }
  };

  const handleStartEdit = () => {
    setActionErrors([]);
    setIsEditing(true);
  };

  const handleOpenClone = (reverseRoute: boolean) => {
    if (!ad?.id) return;
    setCloneTarget({
      adId: ad.id,
      adType: isNeed ? "Need" : "Offer",
      originCity: ad.startLocation?.city ?? "",
      destinationCity: ad.destinationLocation?.city ?? "",
      reverseRoute,
      hasStops: !isNeed && ((ad as TransportOfferModel).stopLocations?.length ?? 0) > 0,
    });
  };

  const handleCopyLink = async () => {
    if (!id) return;
    const base = (import.meta.env.BASE_URL || "/").replace(/\/$/, "");
    const listingPath = `${base}${listPath}/${id}`;
    const shareUrl =
      typeof window !== "undefined"
        ? new URL(listingPath, window.location.origin).toString()
        : listingPath;

    let copied = false;
    try {
      if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(shareUrl);
        copied = true;
      }
    } catch {
      copied = false;
    }

    if (!copied && typeof document !== "undefined") {
      const textarea = document.createElement("textarea");
      textarea.value = shareUrl;
      textarea.setAttribute("readonly", "");
      textarea.style.position = "fixed";
      textarea.style.opacity = "0";
      document.body.appendChild(textarea);
      textarea.select();
      try {
        copied = document.execCommand("copy");
      } catch {
        copied = false;
      } finally {
        document.body.removeChild(textarea);
      }
    }

    if (copied) {
      showSnackbar(t("ads.detail.linkCopied"), "success");
    } else {
      showSnackbar(t("ads.detail.copyLinkFailed"), "error");
    }
  };

  const count = ad
    ? isNeed
      ? ((ad as TransportNeedModel).personCount ?? 0)
      : ((ad as TransportOfferModel).availableSeatCount ?? 0)
    : 0;
  const offerLegRemainingCounts =
    !isNeed && ad ? (ad as TransportOfferModel).legRemainingSeatCounts : undefined;
  const remainingSeatCount =
    !isNeed && ad && typeof (ad as TransportOfferModel).remainingSeatCount === "number"
      ? offerLegRemainingCounts && offerLegRemainingCounts.length > 0
        ? Math.max(...offerLegRemainingCounts)
        : (ad as TransportOfferModel).remainingSeatCount
      : undefined;
  const isFull = typeof remainingSeatCount === "number" && remainingSeatCount <= 0;
  const countLabel = t("common.seat", { count });
  const isExpired = Boolean(
    ad?.startAt &&
    !Number.isNaN(new Date(ad.startAt).getTime()) &&
    new Date(ad.startAt).getTime() <= Date.now()
  );
  const activeMatchCount = liveActiveMatchCount ?? ad?.activeMatchCount ?? 0;
  const affectedUpcomingMatchCount = !isExpired ? activeMatchCount : 0;

  return (
    <Container maxWidth="md" sx={{ my: 4 }}>
      <Box
        sx={{
          mb: 2,
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          gap: 1,
          flexWrap: "wrap",
        }}
      >
        <Button variant="text" onClick={() => navigate(listPath)}>
          &larr; {t("ads.detail.backToList")}
        </Button>
        {ad ? (
          <Button
            variant="outlined"
            size="small"
            startIcon={<ShareIcon fontSize="small" />}
            onClick={() => void handleCopyLink()}
          >
            {t("ads.detail.copyLink")}
          </Button>
        ) : null}
      </Box>

      {loading ? (
        <Card>
          <CardContent>
            <Stack spacing={2}>
              <Skeleton variant="text" height={40} width="60%" />
              <Skeleton variant="rectangular" height={120} />
              <Skeleton variant="rectangular" height={100} />
            </Stack>
          </CardContent>
        </Card>
      ) : loadError !== null || !ad ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void loadAd()}>
              {t("common.retry")}
            </Button>
          }
        >
          {loadError !== null ? loadError || t("ads.detail.loadFailed") : t("ads.detail.notFound")}
        </Alert>
      ) : (
        <Card>
          <CardHeader
            sx={{
              bgcolor: isNeed ? "primary.main" : "info.main",
              color: isNeed ? "primary.contrastText" : "info.contrastText",
            }}
            title={
              isNeed
                ? t("ads.detail.needHeading", { count, unit: countLabel })
                : t("ads.detail.offerHeading", { count, unit: countLabel })
            }
            titleTypographyProps={{ component: "h1", variant: "h5" }}
            subheader={
              ad.createdAt
                ? t("ads.card.createdAt", { date: ToTextHelper.dateToText(ad.createdAt, lang) })
                : undefined
            }
            subheaderTypographyProps={{ color: "inherit" }}
            action={
              <Stack direction="row" spacing={1} sx={{ mt: 1, mr: 1 }}>
                {isFull ? <Chip label={t("ads.card.full")} size="small" color="error" /> : null}
                {isExpired ? (
                  <Chip label={t("ads.detail.expired")} size="small" color="warning" />
                ) : null}
                {ad.isOwner ? (
                  <Chip
                    label={t("ads.detail.yourAd")}
                    size="small"
                    sx={{ bgcolor: "background.paper", color: "text.primary" }}
                  />
                ) : null}
              </Stack>
            }
          />

          <CardContent>
            {ad.isOwner && isExpired ? (
              <Alert
                severity="warning"
                sx={{ mb: 2 }}
                action={
                  !isEditing ? (
                    <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                      <Button
                        color="inherit"
                        size="small"
                        startIcon={<ReplayIcon fontSize="small" />}
                        onClick={() => handleOpenClone(false)}
                      >
                        {t("repeatRide.rideAgain")}
                      </Button>
                      <Button
                        color="inherit"
                        size="small"
                        startIcon={<SwapHorizIcon fontSize="small" />}
                        onClick={() => handleOpenClone(true)}
                      >
                        {t("repeatRide.postReturnTrip")}
                      </Button>
                    </Stack>
                  ) : undefined
                }
              >
                {t("ads.detail.expiredOwnerHint")}
              </Alert>
            ) : null}

            {actionErrors.length > 0 ? <Errors messages={actionErrors} /> : null}

            {isEditing ? (
              <AdEditForm
                ad={ad}
                isNeed={isNeed}
                onSave={onSaveEdit}
                onCancel={() => {
                  setIsEditing(false);
                  setActionErrors([]);
                }}
              />
            ) : (
              <AdDetailView
                ad={ad}
                type={type}
                count={count}
                isExpired={isExpired}
                jwt={appState.auth.token}
                deleting={deleting}
                reportSuccess={reportSuccess}
                blockSuccess={blockSuccess}
                blockUpcomingAcceptedWarning={blockUpcomingAcceptedWarning}
                onStartEdit={handleStartEdit}
                onRequestDelete={() => setDeleteDialogOpen(true)}
                onRideAgain={() => handleOpenClone(false)}
                onPostReturnTrip={() => handleOpenClone(true)}
                onOpenReport={() => setReportDialogOpen(true)}
                onOpenBlock={() => setBlockDialogOpen(true)}
                onDismissReportSuccess={() => setReportSuccess(false)}
                onDismissBlockSuccess={() => {
                  setBlockSuccess(false);
                  setBlockUpcomingAcceptedWarning(false);
                }}
                onMatchesChanged={() => void loadAd({ silent: true })}
                onActiveMatchCountChange={setLiveActiveMatchCount}
              />
            )}
          </CardContent>
        </Card>
      )}

      {ad && !loading && !loadError && suggestionsTotalCount > 0 ? (
        <OppositeSideSuggestionsCard
          sourceAdType={isNeed ? "Need" : "Offer"}
          items={suggestions}
          totalCount={suggestionsTotalCount}
          originCity={ad.startLocation?.city}
          destinationCity={ad.destinationLocation?.city}
        />
      ) : null}

      <CloneRideDialog
        target={cloneTarget}
        jwt={appState.auth.token}
        onClose={() => setCloneTarget(null)}
      />

      <DeleteListingDialog
        open={deleteDialogOpen}
        busy={deleting}
        titleId="delete-ad-dialog-title"
        title={t("ads.detail.deleteDialogTitle")}
        description={t("ads.detail.deleteDialogDescription")}
        affectedMatchCount={affectedUpcomingMatchCount}
        affectedMatchesWarning={
          affectedUpcomingMatchCount > 0
            ? t("ads.detail.deleteAffectedMatchesWarning", { count: affectedUpcomingMatchCount })
            : undefined
        }
        zeroMatchCountText={t("ads.detail.affectedMatchesCount", { count: 0 })}
        showLateCancelWarning={
          affectedUpcomingMatchCount > 0 && isDepartureWithin24Hours(ad?.startAt)
        }
        lateCancelWarningBody={t("ads.detail.lateDeleteWarningBody")}
        reasonPlaceholder={t("ads.detail.deleteReasonPlaceholder")}
        onClose={() => setDeleteDialogOpen(false)}
        onConfirm={handleConfirmDelete}
      />

      <Dialog
        open={Boolean(pendingEditPayload)}
        onClose={() => (savingConfirmedEdit ? undefined : setPendingEditPayload(null))}
        aria-labelledby="edit-ad-dialog-title"
      >
        <DialogTitle id="edit-ad-dialog-title">{t("ads.detail.editDialogTitle")}</DialogTitle>
        <DialogContent>
          <DialogContentText>{t("ads.detail.editDialogDescription")}</DialogContentText>
          <Alert severity="warning" sx={{ mt: 2 }}>
            {t("ads.detail.editAffectedMatchesWarning", { count: affectedUpcomingMatchCount })}
          </Alert>
          {!isNeed ? (
            <Alert severity="info" sx={{ mt: 1.5 }}>
              {t("ads.detail.editAgreedFareNote")}
            </Alert>
          ) : null}
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setPendingEditPayload(null)} disabled={savingConfirmedEdit}>
            {t("common.cancel")}
          </Button>
          <Button
            onClick={() => void handleConfirmEdit()}
            color="primary"
            variant="contained"
            disabled={savingConfirmedEdit}
            startIcon={savingConfirmedEdit ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("common.saveChanges")}
          </Button>
        </DialogActions>
      </Dialog>

      {ad && !ad.isOwner && appState.auth.token ? (
        <>
          <ReportDialog
            open={reportDialogOpen}
            targetAdId={ad.id!}
            targetAdType={type === "need" ? "Need" : "Offer"}
            jwt={appState.auth.token}
            onClose={() => setReportDialogOpen(false)}
            onSubmitted={() => setReportSuccess(true)}
          />
          <BlockUserDialog
            open={blockDialogOpen}
            targetUserId={ad.userId ?? null}
            targetUserName={
              ad.poster ? [ad.poster.firstName, ad.poster.lastName].filter(Boolean).join(" ") : null
            }
            jwt={appState.auth.token}
            onClose={() => setBlockDialogOpen(false)}
            onBlocked={(blocked) => {
              setBlockSuccess(true);
              setBlockUpcomingAcceptedWarning(Boolean(blocked?.hasUpcomingAcceptedRide));
            }}
          />
        </>
      ) : null}
    </Container>
  );
};

export default AdDetail;
