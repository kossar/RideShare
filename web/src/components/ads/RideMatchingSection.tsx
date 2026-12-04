import {
  Alert,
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
  Skeleton,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";
import type { TransportMatchModel } from "../../api/types";
import { TransportService } from "../../services/TransportService";
import Errors from "../Errors";

export interface RideMatchingSectionProps {
  type: "need" | "offer";
  adId: string;
  isOwner: boolean;
  defaultCount: number;
  defaultPrice: number;
  jwt: string;
}

function createOfferFormSchema(minSeats: number) {
  return z.object({
    vehicleMake: z.string().trim().max(128).optional(),
    vehicleModel: z.string().trim().max(128).optional(),
    vehicleNumber: z.string().trim().min(1, "Registrinumber on kohustuslik").max(32),
    availableSeatCount: z
      .number({ message: "Kohtade arv peab olema number" })
      .int()
      .min(minSeats, `Kohti peab olema vähemalt ${minSeats}`)
      .max(50),
    price: z.number({ message: "Hind peab olema number" }).min(0, "Hind ei saa olla negatiivne"),
    description: z.string().trim().max(512).optional(),
  });
}

function createRequestFormSchema(maxSeats: number) {
  return z.object({
    personCount: z
      .number({ message: "Inimeste arv peab olema number" })
      .int()
      .min(1, "Inimeste arv peab olema vähemalt 1")
      .max(Math.max(1, maxSeats), `Maksimaalselt ${Math.max(1, maxSeats)} kohta`),
    price: z.number({ message: "Hind peab olema number" }).min(0, "Hind ei saa olla negatiivne"),
    description: z.string().trim().max(512).optional(),
  });
}

type OfferFormValues = z.infer<ReturnType<typeof createOfferFormSchema>>;
type RequestFormValues = z.infer<ReturnType<typeof createRequestFormSchema>>;

function statusBadge(status?: string | null): {
  label: string;
  color: "default" | "info" | "success" | "error" | "warning";
} {
  switch (status) {
    case "Submitted":
      return { label: "Ootel", color: "info" };
    case "Accepted":
      return { label: "Kinnitatud", color: "success" };
    case "Denied":
      return { label: "Keeldutud", color: "error" };
    case "Cancelled":
      return { label: "Tühistatud", color: "warning" };
    case "Completed":
      return { label: "Lõpetatud", color: "default" };
    default:
      return { label: status ?? "-", color: "default" };
  }
}

const RideMatchingSection = ({
  type,
  adId,
  isOwner,
  defaultCount,
  defaultPrice,
  jwt,
}: RideMatchingSectionProps) => {
  const isNeed = type === "need";
  const [matches, setMatches] = useState<TransportMatchModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);
  const [actionMessage, setActionMessage] = useState<string | null>(null);
  const [showSubmitForm, setShowSubmitForm] = useState(false);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [cancelTargetId, setCancelTargetId] = useState<string | null>(null);
  const requestIdRef = useRef(0);

  const offerSchema = useMemo(
    () => createOfferFormSchema(Math.max(1, defaultCount)),
    [defaultCount]
  );
  const requestSchema = useMemo(
    () => createRequestFormSchema(Math.max(1, defaultCount)),
    [defaultCount]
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
      setLoadError(res.messages?.join(" ") ?? "Pakkumiste/soovide laadimine ebaõnnestus.");
    }
    setLoading(false);
  }, [adId, isNeed, jwt]);

  useEffect(() => {
    setShowSubmitForm(false);
    setCancelTargetId(null);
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
        vehicle: {
          make: values.vehicleMake?.trim() || null,
          model: values.vehicleModel?.trim() || null,
          number: values.vehicleNumber.trim(),
        },
        availableSeatCount: values.availableSeatCount,
        price: values.price,
        description: values.description?.trim() || null,
      },
      jwt
    );
    if (res.ok) {
      setShowSubmitForm(false);
      setActionMessage("Pakkumine on esitatud.");
      await loadMatches();
    } else {
      setActionErrors(res.messages ?? ["Pakkumise esitamine ebaõnnestus."]);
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
      setActionMessage("Sõidusoov on esitatud.");
      await loadMatches();
    } else {
      setActionErrors(res.messages ?? ["Sõidusoovi esitamine ebaõnnestus."]);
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
        action === "accept" ? "Broneering on kinnitatud." : "Broneeringust keelduti."
      );
      await loadMatches();
    } else {
      setActionErrors(res.messages ?? ["Tegevus ebaõnnestus."]);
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
      setActionMessage("Taotlus on tühistatud.");
      await loadMatches();
    } else {
      setActionErrors(res.messages ?? ["Tühistamine ebaõnnestus."]);
    }
  };

  return (
    <Box sx={{ mt: 3 }}>
      <Typography variant="h6" gutterBottom>
        {isOwner
          ? isNeed
            ? "Tehtud pakkumised"
            : "Esitatud soovid"
          : isNeed
            ? "Sõidupakkumine"
            : "Kohasoov"}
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
      ) : loadError ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void loadMatches()}>
              Proovi uuesti
            </Button>
          }
        >
          {loadError}
        </Alert>
      ) : isOwner ? (
        matches.length === 0 ? (
          <Typography variant="body2" color="text.secondary">
            {isNeed ? "Ühtegi pakkumist pole veel tehtud." : "Ühtegi soovi pole veel esitatud."}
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
                      <Typography variant="subtitle1" fontWeight={600}>
                        {match.submitter
                          ? `${match.submitter.firstName} ${match.submitter.lastName}`.trim()
                          : "Kasutaja"}
                      </Typography>
                      <Chip label={badge.label} color={badge.color} size="small" />
                    </Stack>

                    <Stack spacing={0.5} sx={{ mb: 1.5 }}>
                      {match.submitter?.email ? (
                        <Typography variant="body2">
                          <strong>E-mail:</strong>{" "}
                          <Link href={`mailto:${match.submitter.email}`}>
                            {match.submitter.email}
                          </Link>
                        </Typography>
                      ) : null}
                      {match.submitter?.phoneNumber ? (
                        <Typography variant="body2">
                          <strong>Telefon:</strong>{" "}
                          <Link href={`tel:${match.submitter.phoneNumber}`}>
                            {match.submitter.phoneNumber}
                          </Link>
                        </Typography>
                      ) : null}
                      <Typography variant="body2">
                        <strong>{isNeed ? "Vabu kohti:" : "Soovitud kohti:"}</strong>{" "}
                        {isNeed ? match.availableSeatCount : match.personCount} &bull;{" "}
                        <strong>Hind:</strong> {match.price ?? 0} €
                      </Typography>
                      {isNeed && match.vehicle ? (
                        <Typography variant="body2">
                          <strong>Sõiduk:</strong>{" "}
                          {[match.vehicle.make, match.vehicle.model].filter(Boolean).join(" ") ||
                            "Sõiduk"}{" "}
                          ({match.vehicle.number})
                        </Typography>
                      ) : null}
                      {match.description ? (
                        <Typography variant="body2" color="text.secondary">
                          {match.description}
                        </Typography>
                      ) : null}
                    </Stack>

                    <Stack direction="row" spacing={1.5}>
                      {match.canDecide && match.id ? (
                        <>
                          <Button
                            size="small"
                            variant="contained"
                            color="success"
                            disabled={isBusy}
                            onClick={() => void handleDecision(match.id!, "accept")}
                          >
                            Kinnita
                          </Button>
                          <Button
                            size="small"
                            variant="outlined"
                            color="error"
                            disabled={isBusy}
                            onClick={() => void handleDecision(match.id!, "decline")}
                          >
                            Keeldu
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
                          Tühista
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
                {isNeed ? "Sinu tehtud pakkumine" : "Sinu esitatud soov"}
              </Typography>
              <Chip
                label={statusBadge(activeUserMatch.status).label}
                color={statusBadge(activeUserMatch.status).color}
                size="small"
              />
            </Stack>
            <Typography variant="body2" sx={{ mb: 1.5 }}>
              <strong>{isNeed ? "Kohti:" : "Inimesi:"}</strong>{" "}
              {isNeed ? activeUserMatch.availableSeatCount : activeUserMatch.personCount} &bull;{" "}
              <strong>Hind:</strong> {activeUserMatch.price ?? 0} €
            </Typography>
            {activeUserMatch.canCancel && activeUserMatch.id ? (
              <Button
                variant="outlined"
                color="error"
                size="small"
                disabled={busyId === activeUserMatch.id}
                onClick={() => setCancelTargetId(activeUserMatch.id!)}
              >
                Tühista
              </Button>
            ) : null}
          </CardContent>
        </Card>
      ) : !showSubmitForm ? (
        <Button variant="contained" onClick={() => setShowSubmitForm(true)}>
          {isNeed ? "Tee pakkumine" : "Esita soov"}
        </Button>
      ) : isNeed ? (
        <Box
          component="form"
          noValidate
          onSubmit={offerForm.handleSubmit(handleSubmitOffer)}
          sx={{ "& .MuiTextField-root": { my: 1 } }}
        >
          <Grid container spacing={2}>
            <Grid item xs={12} sm={4}>
              <TextField
                label="Sõiduki mark"
                fullWidth
                size="small"
                error={Boolean(offerForm.formState.errors.vehicleMake)}
                helperText={offerForm.formState.errors.vehicleMake?.message}
                {...offerForm.register("vehicleMake")}
              />
            </Grid>
            <Grid item xs={12} sm={4}>
              <TextField
                label="Sõiduki mudel"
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
                label="Registrinumber"
                fullWidth
                size="small"
                error={Boolean(offerForm.formState.errors.vehicleNumber)}
                helperText={offerForm.formState.errors.vehicleNumber?.message}
                {...offerForm.register("vehicleNumber")}
              />
            </Grid>
            <Grid item xs={12} sm={6}>
              <TextField
                required
                type="number"
                label="Vabade kohtade arv"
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
                label="Hind (€)"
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
                label="Lisainfo"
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
              Saada pakkumine
            </Button>
            <Button variant="outlined" onClick={() => setShowSubmitForm(false)}>
              Tühista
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
                label="Inimeste arv"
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
                label="Pakutav hind (€)"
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
                label="Lisainfo"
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
              Saada soov
            </Button>
            <Button variant="outlined" onClick={() => setShowSubmitForm(false)}>
              Tühista
            </Button>
          </Stack>
        </Box>
      )}

      <Dialog
        open={Boolean(cancelTargetId)}
        onClose={() => (busyId ? undefined : setCancelTargetId(null))}
        aria-labelledby="cancel-match-dialog-title"
      >
        <DialogTitle id="cancel-match-dialog-title">Kinnita tühistamine</DialogTitle>
        <DialogContent>
          <DialogContentText>
            Kas oled kindel, et soovid selle taotluse tühistada?
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setCancelTargetId(null)} disabled={Boolean(busyId)}>
            Tagasi
          </Button>
          <Button
            color="error"
            variant="contained"
            disabled={Boolean(busyId)}
            onClick={() => void handleConfirmCancel()}
          >
            Tühista taotlus
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  );
};

export default RideMatchingSection;
