import { zodResolver } from "@hookform/resolvers/zod";
import SwapHorizIcon from "@mui/icons-material/SwapHoriz";
import {
  Alert,
  Box,
  Button,
  Checkbox,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  FormControlLabel,
  Stack,
  Switch,
  Typography,
} from "@mui/material";
import { AdapterDateFns } from "@mui/x-date-pickers/AdapterDateFnsV3";
import { DateTimePicker } from "@mui/x-date-pickers/DateTimePicker";
import { LocalizationProvider } from "@mui/x-date-pickers/LocalizationProvider";
import { enUS } from "date-fns/locale/en-US";
import { et } from "date-fns/locale/et";
import { useEffect, useMemo, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import { z } from "zod";
import { useSnackbar } from "../../context/SnackbarContext";
import { getDeparturePresetDate } from "../../helpers/adWizardHelpers";
import { normalizeLanguage } from "../../i18n";
import { isEmailVerificationRequiredError } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import EmailVerificationRequiredBanner from "../EmailVerificationRequiredBanner";
import DepartureTimePresets from "./DepartureTimePresets";

export interface CloneRideTarget {
  adId: string;
  adType: "Offer" | "Need";
  originCity: string;
  destinationCity: string;
  reverseRoute: boolean;
  hasStops?: boolean;
}

export interface CloneRideDialogProps {
  target: CloneRideTarget | null;
  jwt?: string | null;
  onClose: () => void;
  onCloned?: (createdId: string, adType: "Offer" | "Need") => void;
}

interface CloneRideFormValues {
  startAt: Date | null;
  reverseRoute: boolean;
  copyStopLocations: boolean;
}

const CloneRideDialog = ({ target, jwt, onClose, onCloned }: CloneRideDialogProps) => {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const { showSnackbar } = useSnackbar();
  const dateLocale = normalizeLanguage(i18n.language) === "en" ? enUS : et;

  const [submitError, setSubmitError] = useState<string | null>(null);
  const [emailVerificationRequired, setEmailVerificationRequired] = useState(false);

  const schema = useMemo(
    () =>
      z.object({
        startAt: z
          .date({ error: t("repeatRide.startAtRequired") })
          .nullable()
          .refine((val): val is Date => val !== null && !Number.isNaN(val.getTime()), {
            message: t("repeatRide.startAtRequired"),
          })
          .refine((val) => val.getTime() > Date.now(), {
            message: t("repeatRide.startAtFuture"),
          }),
        reverseRoute: z.boolean(),
        copyStopLocations: z.boolean(),
      }),
    [t]
  );

  const {
    control,
    handleSubmit,
    reset,
    watch,
    formState: { isSubmitting },
  } = useForm<CloneRideFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      startAt: getDeparturePresetDate("tomorrowMorning"),
      reverseRoute: false,
      copyStopLocations: true,
    },
  });

  useEffect(() => {
    if (target) {
      setSubmitError(null);
      setEmailVerificationRequired(false);
      reset({
        startAt: getDeparturePresetDate("tomorrowMorning"),
        reverseRoute: target.reverseRoute,
        copyStopLocations: true,
      });
    }
  }, [reset, target]);

  const reverseRoute = watch("reverseRoute");
  const copyStopLocations = watch("copyStopLocations");

  const displayOrigin = target ? (reverseRoute ? target.destinationCity : target.originCity) : "";
  const displayDest = target ? (reverseRoute ? target.originCity : target.destinationCity) : "";

  const onSubmit = async (values: CloneRideFormValues) => {
    if (!target || !jwt || !values.startAt) return;
    setSubmitError(null);
    setEmailVerificationRequired(false);

    const payload = {
      startAt: values.startAt.toISOString(),
      reverseRoute: values.reverseRoute,
      copyStopLocations: target.adType === "Offer" ? values.copyStopLocations : false,
    };

    const res =
      target.adType === "Offer"
        ? await TransportService.cloneOffer(target.adId, payload, jwt)
        : await TransportService.cloneNeed(target.adId, payload, jwt);

    if (res.ok && res.data?.id) {
      const createdId = res.data.id;
      showSnackbar(t("repeatRide.submitSuccess"), "success");
      onClose();
      if (onCloned) {
        onCloned(createdId, target.adType);
      } else {
        navigate(
          target.adType === "Offer"
            ? `/transportoffers/${createdId}`
            : `/transportneeds/${createdId}`
        );
      }
      return;
    }

    if (isEmailVerificationRequiredError(res)) {
      setEmailVerificationRequired(true);
      return;
    }

    setSubmitError(res.messages?.filter(Boolean).join(" ") || t("repeatRide.submitFailed"));
  };

  return (
    <Dialog
      open={Boolean(target)}
      onClose={() => (isSubmitting ? undefined : onClose())}
      aria-labelledby="clone-ride-dialog-title"
      fullWidth
      maxWidth="sm"
    >
      <form onSubmit={handleSubmit(onSubmit)} noValidate>
        <DialogTitle id="clone-ride-dialog-title">
          {reverseRoute ? t("repeatRide.dialogTitleReturn") : t("repeatRide.dialogTitle")}
        </DialogTitle>
        <DialogContent>
          <Stack spacing={2}>
            <DialogContentText>{t("repeatRide.dialogDescription")}</DialogContentText>

            {target ? (
              <Box
                sx={{
                  px: 1.5,
                  py: 1,
                  borderRadius: 1.5,
                  bgcolor: "action.hover",
                  display: "flex",
                  alignItems: "center",
                  gap: 1,
                  flexWrap: "wrap",
                }}
              >
                <SwapHorizIcon fontSize="small" color="primary" />
                <Typography variant="subtitle1" fontWeight={600}>
                  {displayOrigin} &rarr; {displayDest}
                </Typography>
              </Box>
            ) : null}

            {emailVerificationRequired ? <EmailVerificationRequiredBanner /> : null}
            {submitError ? <Alert severity="error">{submitError}</Alert> : null}

            <Controller
              name="startAt"
              control={control}
              render={({ field, fieldState }) => (
                <Box>
                  <DepartureTimePresets value={field.value} onSelect={field.onChange} />
                  <Box sx={{ mt: 1.5 }}>
                    <LocalizationProvider dateAdapter={AdapterDateFns} adapterLocale={dateLocale}>
                      <DateTimePicker
                        label={t("repeatRide.departureLabel")}
                        value={field.value}
                        onChange={field.onChange}
                        disablePast
                        slotProps={{
                          textField: {
                            id: "clone-ride-start-at",
                            required: true,
                            fullWidth: true,
                            variant: "outlined",
                            error: Boolean(fieldState.error),
                            helperText: fieldState.error?.message || undefined,
                          },
                        }}
                      />
                    </LocalizationProvider>
                  </Box>
                </Box>
              )}
            />

            <Controller
              name="reverseRoute"
              control={control}
              render={({ field }) => (
                <FormControlLabel
                  control={
                    <Switch
                      checked={field.value}
                      onChange={(e) => field.onChange(e.target.checked)}
                    />
                  }
                  label={t("repeatRide.reverseRouteLabel")}
                />
              )}
            />

            {target?.adType === "Offer" && target.hasStops !== false ? (
              <Box>
                <Controller
                  name="copyStopLocations"
                  control={control}
                  render={({ field }) => (
                    <FormControlLabel
                      control={
                        <Checkbox
                          checked={field.value}
                          onChange={(e) => field.onChange(e.target.checked)}
                        />
                      }
                      label={t("repeatRide.copyStopsLabel")}
                    />
                  )}
                />
                {copyStopLocations && reverseRoute ? (
                  <Typography
                    variant="caption"
                    color="text.secondary"
                    display="block"
                    sx={{ ml: 4 }}
                  >
                    {t("repeatRide.reversedStopsHint")}
                  </Typography>
                ) : null}
              </Box>
            ) : null}
          </Stack>
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2 }}>
          <Button onClick={onClose} disabled={isSubmitting}>
            {t("common.cancel")}
          </Button>
          <Button
            type="submit"
            variant="contained"
            disabled={isSubmitting || !jwt}
            startIcon={isSubmitting ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("repeatRide.submitButton")}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
};

export default CloneRideDialog;
