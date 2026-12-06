import { ChatBubbleOutline as ChatIcon } from "@mui/icons-material";
import {
  Alert,
  Badge,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Grid,
  Link,
  MenuItem,
  Skeleton,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";
import { z } from "zod";
import type { TransportMatchModel, VehicleModel } from "../../api/types";
import { CVehicles } from "../../configuration";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import RideChatDrawer from "../chat/RideChatDrawer";
import Errors from "../Errors";
import RatingBadge from "../reviews/RatingBadge";

export interface RideMatchingSectionProps {
  type: "need" | "offer";
  adId: string;
  isOwner: boolean;
  defaultCount: number;
  defaultPrice: number;
  jwt: string;
}

function createOfferFormSchema(minSeats: number, t: TFunction, usingSavedVehicle: boolean) {
  return z.object({
    vehicleMake: z.string().trim().max(128).optional(),
    vehicleModel: z.string().trim().max(128).optional(),
    vehicleNumber: usingSavedVehicle
      ? z.string().trim().max(32).optional()
      : z.string().trim().min(1, t("validation.vehicleNumberRequired")).max(32),
    availableSeatCount: z
      .number({ message: t("validation.seatCountNumber") })
      .int()
      .min(minSeats, t("validation.seatCountMin", { min: minSeats }))
      .max(50),
    price: z
      .number({ message: t("validation.priceNumber") })
      .min(0, t("validation.priceNonNegative")),
    description: z.string().trim().max(512).optional(),
  });
}

function createRequestFormSchema(maxSeats: number, t: TFunction) {
  const safeMax = Math.max(1, maxSeats);
  return z.object({
    personCount: z
      .number({ message: t("validation.personCountNumber") })
      .int()
      .min(1, t("validation.personCountMin"))
      .max(safeMax, t("validation.personCountMax", { max: safeMax })),
    price: z
      .number({ message: t("validation.priceNumber") })
      .min(0, t("validation.priceNonNegative")),
    description: z.string().trim().max(512).optional(),
  });
}

type OfferFormValues = z.infer<ReturnType<typeof createOfferFormSchema>>;
type RequestFormValues = z.infer<ReturnType<typeof createRequestFormSchema>>;

const RideMatchingSection = ({
  type,
  adId,
  isOwner,
  defaultCount,
  defaultPrice,
  jwt,
}: RideMatchingSectionProps) => {
  const { t, i18n } = useTranslation();
  const isNeed = type === "need";
  const [matches, setMatches] = useState<TransportMatchModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);
  const [actionMessage, setActionMessage] = useState<string | null>(null);
  const [showSubmitForm, setShowSubmitForm] = useState(false);
  const [savedVehicles, setSavedVehicles] = useState<VehicleModel[]>([]);
  const [selectedVehicleId, setSelectedVehicleId] = useState("");
  const [busyId, setBusyId] = useState<string | null>(null);
  const [cancelTargetId, setCancelTargetId] = useState<string | null>(null);
  const [chatTarget, setChatTarget] = useState<{
    transportId: string;
    counterpartName?: string | null;
    readOnly: boolean;
  } | null>(null);
  const requestIdRef = useRef(0);

  const handleChatRead = useCallback((transportId: string) => {
    setMatches((prev) =>
      prev.map((m) => (m.id === transportId ? { ...m, unreadMessageCount: 0 } : m))
    );
  }, []);

  const statusBadge = (
    status?: string | null
  ): {
    label: string;
    color: "default" | "info" | "success" | "error" | "warning";
  } => {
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
  };

  const offerSchema = useMemo(
    () => createOfferFormSchema(Math.max(1, defaultCount), t, Boolean(selectedVehicleId)),
    [defaultCount, selectedVehicleId, t]
  );
  const requestSchema = useMemo(
    () => createRequestFormSchema(Math.max(1, defaultCount), t),
    [defaultCount, t]
  );

  const offerForm = useForm<OfferFormValues>({
    resolver: zodResolver(offerSchema),
    defaultValues: {
      vehicleMake: "",
      vehicleModel: "",
      vehicleNumber: "",
      availableSeatCount: Math.max(1, defaultCount),
      price: defaultPrice,
      description: "",
    },
  });

  const requestForm = useForm<RequestFormValues>({
    resolver: zodResolver(requestSchema),
    defaultValues: {
      personCount: 1,
      price: defaultPrice,
      description: "",
    },
  });

  const offerErrorsRef = useRef(offerForm.formState.errors);
  offerErrorsRef.current = offerForm.formState.errors;
  const requestErrorsRef = useRef(requestForm.formState.errors);
  requestErrorsRef.current = requestForm.formState.errors;

  useEffect(() => {
    const offerFields = Object.keys(offerErrorsRef.current) as Array<keyof OfferFormValues>;
    if (offerFields.length > 0) {
      void offerForm.trigger(offerFields);
    }
    const requestFields = Object.keys(requestErrorsRef.current) as Array<keyof RequestFormValues>;
    if (requestFields.length > 0) {
      void requestForm.trigger(requestFields);
    }
  }, [i18n.language, offerForm, requestForm]);

  const loadMatches = useCallback(async () => {
    const reqId = ++requestIdRef.current;
    setLoading(true);
    setLoadError(null);

    const res = isNeed
      ? await TransportService.getForNeed(adId, jwt)
      : await TransportService.getForOffer(adId, jwt);

    if (reqId !== requestIdRef.current) return;

    if (res.ok && res.data) {
      setMatches(res.data);
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [adId, isNeed, jwt]);

  useEffect(() => {
    setShowSubmitForm(false);
    setCancelTargetId(null);
    setChatTarget(null);
    setActionErrors([]);
    setActionMessage(null);
    offerForm.reset({
      vehicleMake: "",
      vehicleModel: "",
      vehicleNumber: "",
      availableSeatCount: Math.max(1, defaultCount),
      price: defaultPrice,
      description: "",
    });
    requestForm.reset({
      personCount: 1,
      price: defaultPrice,
      description: "",
    });
    void loadMatches();
  }, [defaultCount, defaultPrice, loadMatches, offerForm, requestForm]);

  useEffect(() => {
    if (!isNeed || isOwner || !jwt) {
      setSavedVehicles([]);
      setSelectedVehicleId("");
      return;
    }
    const controller = new AbortController();
    const loadSavedVehicles = async () => {
      const res = await BaseService.getPaged<VehicleModel>(
        `${CVehicles}?page=1&pageSize=50`,
        jwt,
        controller.signal
      );
      if (controller.signal.aborted || res.aborted) {
        return;
      }
      if (res.ok && res.data && res.data.items.length > 0) {
        setSavedVehicles(res.data.items);
        const firstId = res.data.items[0].id ?? "";
        setSelectedVehicleId((prev) => prev || firstId);
      } else {
        setSavedVehicles([]);
        setSelectedVehicleId("");
      }
    };
    void loadSavedVehicles();
    return () => {
      controller.abort();
    };
  }, [isNeed, isOwner, jwt]);

  const activeUserMatch = useMemo(
    () => matches.find((m) => m.status === "Submitted" || m.status === "Accepted"),
    [matches]
  );

  const handleSubmitOffer = async (values: OfferFormValues) => {
    setActionErrors([]);
    setActionMessage(null);
    const res = await TransportService.offerForNeed(
      adId,
      {
        ...(selectedVehicleId
          ? { vehicleId: selectedVehicleId }
          : {
              vehicle: {
                make: values.vehicleMake?.trim() || null,
                model: values.vehicleModel?.trim() || null,
                number: (values.vehicleNumber ?? "").trim(),
              },
            }),
        availableSeatCount: values.availableSeatCount,
        price: values.price,
        description: values.description?.trim() || null,
      },
      jwt
    );
    if (res.ok) {
      setShowSubmitForm(false);
      setActionMessage(t("matching.offerSubmitted"));
      await loadMatches();
    } else {
      setActionErrors(res.messages ?? [t("matching.offerSubmitFailed")]);
    }
  };

  const handleSubmitRequest = async (values: RequestFormValues) => {
    setActionErrors([]);
    setActionMessage(null);
    const res = await TransportService.requestForOffer(
      adId,
      {
        personCount: values.personCount,
        price: values.price,
        description: values.description?.trim() || null,
      },
      jwt
    );
    if (res.ok) {
      setShowSubmitForm(false);
      setActionMessage(t("matching.requestSubmitted"));
      await loadMatches();
    } else {
      setActionErrors(res.messages ?? [t("matching.requestSubmitFailed")]);
    }
  };

  const handleDecision = async (matchId: string, action: "accept" | "decline") => {
    setBusyId(matchId);
    setActionErrors([]);
    setActionMessage(null);
    const res =
      action === "accept"
        ? await TransportService.accept(matchId, jwt)
        : await TransportService.decline(matchId, jwt);
    setBusyId(null);

    if (res.ok) {
      setActionMessage(
        action === "accept" ? t("matching.bookingAccepted") : t("matching.bookingDeclined")
      );
      await loadMatches();
    } else {
      setActionErrors(res.messages ?? [t("matching.actionFailed")]);
    }
  };

  const handleConfirmCancel = async () => {
    if (!cancelTargetId) return;
    setBusyId(cancelTargetId);
    setActionErrors([]);
    setActionMessage(null);
    const res = await TransportService.cancel(cancelTargetId, jwt);
    setBusyId(null);
    setCancelTargetId(null);

    if (res.ok) {
      setActionMessage(t("matching.requestCancelled"));
      await loadMatches();
    } else {
      setActionErrors(res.messages ?? [t("matching.cancelFailed")]);
    }
  };

  return (
    <Box sx={{ mt: 3 }}>
      <Typography variant="h6" gutterBottom>
        {isOwner
          ? isNeed
            ? t("matching.ownerOffersHeading")
            : t("matching.ownerRequestsHeading")
          : isNeed
            ? t("matching.nonOwnerOfferHeading")
            : t("matching.nonOwnerRequestHeading")}
      </Typography>

      {actionMessage ? (
        <Alert severity="success" sx={{ mb: 2 }}>
          {actionMessage}
        </Alert>
      ) : null}

      {actionErrors.length > 0 ? <Errors messages={actionErrors} /> : null}

      {loading ? (
        <Stack spacing={1.5}>
          <Skeleton variant="rectangular" height={72} />
        </Stack>
      ) : loadError !== null ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void loadMatches()}>
              {t("common.retry")}
            </Button>
          }
        >
          {loadError || t("matching.loadFailed")}
        </Alert>
      ) : isOwner ? (
        matches.length === 0 ? (
          <Typography variant="body2" color="text.secondary">
            {isNeed ? t("matching.noOffersYet") : t("matching.noRequestsYet")}
          </Typography>
        ) : (
          <Stack spacing={2}>
            {matches.map((match) => {
              const badge = statusBadge(match.status);
              const isBusy = busyId === match.id;
              return (
                <Card key={match.id} variant="outlined">
                  <CardContent>
                    <Stack
                      direction={{ xs: "column", sm: "row" }}
                      justifyContent="space-between"
                      alignItems={{ xs: "flex-start", sm: "center" }}
                      spacing={1}
                      sx={{ mb: 1 }}
                    >
                      <Stack
                        direction="row"
                        spacing={1}
                        alignItems="center"
                        flexWrap="wrap"
                        useFlexGap
                      >
                        <Typography variant="subtitle1" fontWeight={600}>
                          {match.submitter
                            ? `${match.submitter.firstName} ${match.submitter.lastName}`.trim()
                            : t("common.user")}
                        </Typography>
                        {match.submitter ? (
                          <RatingBadge
                            averageRating={match.submitter.averageRating}
                            reviewCount={match.submitter.reviewCount}
                          />
                        ) : null}
                      </Stack>
                      <Chip label={badge.label} color={badge.color} size="small" />
                    </Stack>

                    <Stack spacing={0.5} sx={{ mb: 1.5 }}>
                      {match.submitter?.email ? (
                        <Typography variant="body2">
                          <strong>{t("auth.email")}:</strong>{" "}
                          <Link href={`mailto:${match.submitter.email}`}>
                            {match.submitter.email}
                          </Link>
                        </Typography>
                      ) : null}
                      {match.submitter?.phoneNumber ? (
                        <Typography variant="body2">
                          <strong>{t("auth.phone")}:</strong>{" "}
                          <Link href={`tel:${match.submitter.phoneNumber}`}>
                            {match.submitter.phoneNumber}
                          </Link>
                        </Typography>
                      ) : null}
                      <Typography variant="body2">
                        <strong>
                          {isNeed
                            ? t("matching.availableSeatsLabel")
                            : t("matching.requestedSeatsLabel")}
                        </strong>{" "}
                        {isNeed ? match.availableSeatCount : match.personCount} &bull;{" "}
                        <strong>{t("ads.fields.price")}:</strong> {match.price ?? 0} €
                      </Typography>
                      {isNeed && match.vehicle ? (
                        <Typography variant="body2">
                          <strong>{t("ads.fields.vehicle")}:</strong>{" "}
                          {[match.vehicle.make, match.vehicle.model].filter(Boolean).join(" ") ||
                            t("common.vehicle")}{" "}
                          ({match.vehicle.number})
                        </Typography>
                      ) : null}
                      {match.description ? (
                        <Typography variant="body2" color="text.secondary">
                          {match.description}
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
                              setChatTarget({
                                transportId: match.id!,
                                counterpartName: match.submitter
                                  ? `${match.submitter.firstName} ${match.submitter.lastName}`.trim()
                                  : null,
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
                            onClick={() => void handleDecision(match.id!, "accept")}
                          >
                            {t("matching.accept")}
                          </Button>
                          <Button
                            size="small"
                            variant="outlined"
                            color="error"
                            disabled={isBusy}
                            onClick={() => void handleDecision(match.id!, "decline")}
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
                          onClick={() => setCancelTargetId(match.id!)}
                        >
                          {t("common.cancel")}
                        </Button>
                      ) : null}
                    </Stack>
                  </CardContent>
                </Card>
              );
            })}
          </Stack>
        )
      ) : activeUserMatch ? (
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
              <Chip
                label={statusBadge(activeUserMatch.status).label}
                color={statusBadge(activeUserMatch.status).color}
                size="small"
              />
            </Stack>
            <Typography variant="body2" sx={{ mb: 1.5 }}>
              <strong>{isNeed ? t("matching.seatsLabel") : t("matching.peopleLabel")}</strong>{" "}
              {isNeed ? activeUserMatch.availableSeatCount : activeUserMatch.personCount} &bull;{" "}
              <strong>{t("ads.fields.price")}:</strong> {activeUserMatch.price ?? 0} €
            </Typography>
            <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
              {activeUserMatch.id ? (
                <Badge
                  badgeContent={activeUserMatch.unreadMessageCount ?? 0}
                  color="error"
                  max={99}
                >
                  <Button
                    variant="outlined"
                    size="small"
                    startIcon={<ChatIcon fontSize="small" />}
                    aria-label={
                      (activeUserMatch.unreadMessageCount ?? 0) > 0
                        ? `${t("chat.openChat")} (${t("chat.unreadAria", { count: activeUserMatch.unreadMessageCount })})`
                        : undefined
                    }
                    onClick={() =>
                      setChatTarget({
                        transportId: activeUserMatch.id!,
                        counterpartName: null,
                        readOnly:
                          activeUserMatch.status === "Denied" ||
                          activeUserMatch.status === "Cancelled",
                      })
                    }
                  >
                    {t("chat.openChat")}
                  </Button>
                </Badge>
              ) : null}
              {activeUserMatch.canCancel && activeUserMatch.id ? (
                <Button
                  variant="outlined"
                  color="error"
                  size="small"
                  disabled={busyId === activeUserMatch.id}
                  onClick={() => setCancelTargetId(activeUserMatch.id!)}
                >
                  {t("common.cancel")}
                </Button>
              ) : null}
            </Stack>
          </CardContent>
        </Card>
      ) : !showSubmitForm ? (
        <Button variant="contained" onClick={() => setShowSubmitForm(true)}>
          {isNeed ? t("matching.makeOffer") : t("matching.submitRequest")}
        </Button>
      ) : isNeed ? (
        <Box
          component="form"
          noValidate
          onSubmit={offerForm.handleSubmit(handleSubmitOffer)}
          sx={{ "& .MuiTextField-root": { my: 1 } }}
        >
          <Grid container spacing={2}>
            {savedVehicles.length > 0 ? (
              <Grid item xs={12}>
                <TextField
                  select
                  label={t("wizard.selectSavedVehicle")}
                  value={selectedVehicleId}
                  onChange={(e) => {
                    setSelectedVehicleId(e.target.value);
                    offerForm.clearErrors(["vehicleMake", "vehicleModel", "vehicleNumber"]);
                  }}
                  fullWidth
                  size="small"
                >
                  <MenuItem value="">{t("wizard.enterNewVehicle")}</MenuItem>
                  {savedVehicles.map((v) => {
                    const label =
                      [v.make, v.model].filter(Boolean).join(" ") || t("common.vehicle");
                    return (
                      <MenuItem key={v.id} value={v.id ?? ""}>
                        {v.number ? `${label} (${v.number})` : label}
                      </MenuItem>
                    );
                  })}
                </TextField>
              </Grid>
            ) : null}

            {!selectedVehicleId ? (
              <>
                <Grid item xs={12} sm={4}>
                  <TextField
                    label={t("ads.fields.vehicleMake")}
                    fullWidth
                    size="small"
                    error={Boolean(offerForm.formState.errors.vehicleMake)}
                    helperText={offerForm.formState.errors.vehicleMake?.message}
                    {...offerForm.register("vehicleMake")}
                  />
                </Grid>
                <Grid item xs={12} sm={4}>
                  <TextField
                    label={t("ads.fields.vehicleModel")}
                    fullWidth
                    size="small"
                    error={Boolean(offerForm.formState.errors.vehicleModel)}
                    helperText={offerForm.formState.errors.vehicleModel?.message}
                    {...offerForm.register("vehicleModel")}
                  />
                </Grid>
                <Grid item xs={12} sm={4}>
                  <TextField
                    required
                    label={t("ads.fields.vehicleNumber")}
                    fullWidth
                    size="small"
                    error={Boolean(offerForm.formState.errors.vehicleNumber)}
                    helperText={offerForm.formState.errors.vehicleNumber?.message}
                    {...offerForm.register("vehicleNumber")}
                  />
                </Grid>
              </>
            ) : null}
            <Grid item xs={12} sm={6}>
              <TextField
                required
                type="number"
                label={t("ads.fields.availableSeatCount")}
                fullWidth
                size="small"
                error={Boolean(offerForm.formState.errors.availableSeatCount)}
                helperText={offerForm.formState.errors.availableSeatCount?.message}
                {...offerForm.register("availableSeatCount", { valueAsNumber: true })}
              />
            </Grid>
            <Grid item xs={12} sm={6}>
              <TextField
                required
                type="number"
                label={t("ads.fields.priceEur")}
                inputProps={{ step: "0.01" }}
                fullWidth
                size="small"
                error={Boolean(offerForm.formState.errors.price)}
                helperText={offerForm.formState.errors.price?.message}
                {...offerForm.register("price", { valueAsNumber: true })}
              />
            </Grid>
            <Grid item xs={12}>
              <TextField
                label={t("ads.fields.additionalInfo")}
                fullWidth
                size="small"
                multiline
                rows={2}
                error={Boolean(offerForm.formState.errors.description)}
                helperText={offerForm.formState.errors.description?.message}
                {...offerForm.register("description")}
              />
            </Grid>
          </Grid>
          <Stack direction="row" spacing={1.5} sx={{ mt: 1.5 }}>
            <Button
              type="submit"
              variant="contained"
              disabled={offerForm.formState.isSubmitting}
              startIcon={
                offerForm.formState.isSubmitting ? (
                  <CircularProgress size={16} color="inherit" />
                ) : null
              }
            >
              {t("matching.sendOffer")}
            </Button>
            <Button variant="outlined" onClick={() => setShowSubmitForm(false)}>
              {t("common.cancel")}
            </Button>
          </Stack>
        </Box>
      ) : (
        <Box
          component="form"
          noValidate
          onSubmit={requestForm.handleSubmit(handleSubmitRequest)}
          sx={{ "& .MuiTextField-root": { my: 1 } }}
        >
          <Grid container spacing={2}>
            <Grid item xs={12} sm={6}>
              <TextField
                required
                type="number"
                label={t("ads.fields.personCount")}
                fullWidth
                size="small"
                error={Boolean(requestForm.formState.errors.personCount)}
                helperText={requestForm.formState.errors.personCount?.message}
                {...requestForm.register("personCount", { valueAsNumber: true })}
              />
            </Grid>
            <Grid item xs={12} sm={6}>
              <TextField
                required
                type="number"
                label={t("matching.offeredPriceEur")}
                inputProps={{ step: "0.01" }}
                fullWidth
                size="small"
                error={Boolean(requestForm.formState.errors.price)}
                helperText={requestForm.formState.errors.price?.message}
                {...requestForm.register("price", { valueAsNumber: true })}
              />
            </Grid>
            <Grid item xs={12}>
              <TextField
                label={t("ads.fields.additionalInfo")}
                fullWidth
                size="small"
                multiline
                rows={2}
                error={Boolean(requestForm.formState.errors.description)}
                helperText={requestForm.formState.errors.description?.message}
                {...requestForm.register("description")}
              />
            </Grid>
          </Grid>
          <Stack direction="row" spacing={1.5} sx={{ mt: 1.5 }}>
            <Button
              type="submit"
              variant="contained"
              disabled={requestForm.formState.isSubmitting}
              startIcon={
                requestForm.formState.isSubmitting ? (
                  <CircularProgress size={16} color="inherit" />
                ) : null
              }
            >
              {t("matching.sendRequest")}
            </Button>
            <Button variant="outlined" onClick={() => setShowSubmitForm(false)}>
              {t("common.cancel")}
            </Button>
          </Stack>
        </Box>
      )}

      <Dialog
        open={Boolean(cancelTargetId)}
        onClose={() => (busyId ? undefined : setCancelTargetId(null))}
        aria-labelledby="cancel-match-dialog-title"
      >
        <DialogTitle id="cancel-match-dialog-title">{t("matching.cancelDialogTitle")}</DialogTitle>
        <DialogContent>
          <DialogContentText>{t("matching.cancelDialogDescription")}</DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setCancelTargetId(null)} disabled={Boolean(busyId)}>
            {t("common.back")}
          </Button>
          <Button
            color="error"
            variant="contained"
            disabled={Boolean(busyId)}
            onClick={() => void handleConfirmCancel()}
          >
            {t("matching.cancelConfirm")}
          </Button>
        </DialogActions>
      </Dialog>

      <RideChatDrawer
        open={Boolean(chatTarget)}
        transportId={chatTarget?.transportId ?? null}
        counterpartName={chatTarget?.counterpartName}
        readOnly={chatTarget?.readOnly}
        jwt={jwt}
        onClose={() => setChatTarget(null)}
        onMessagesRead={handleChatRead}
      />
    </Box>
  );
};

export default RideMatchingSection;
