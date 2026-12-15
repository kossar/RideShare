import { Box, TextField, Typography } from "@mui/material";
import { AdapterDateFns } from "@mui/x-date-pickers/AdapterDateFnsV3";
import { LocalizationProvider } from "@mui/x-date-pickers/LocalizationProvider";
import { DateTimePicker } from "@mui/x-date-pickers/DateTimePicker";
import { enUS } from "date-fns/locale/en-US";
import { et } from "date-fns/locale/et";
import { useTranslation } from "react-i18next";
import { parseOptionalNumberInput } from "../helpers/adWizardHelpers";
import { normalizeLanguage } from "../i18n";
import { ITransportOfferCreateEditProps } from "../types/ITransportOfferCreateEditProps";
import DepartureTimePresets from "./ads/DepartureTimePresets";
import InstantBookFields from "./ads/InstantBookFields";
import PaymentMethodFields from "./ads/PaymentMethodFields";
import RidePreferencesFields from "./ads/RidePreferencesFields";

const TransportOfferMainCreateEdit = (props: ITransportOfferCreateEditProps) => {
  const { t, i18n } = useTranslation();
  const dateLocale = normalizeLanguage(i18n.language) === "en" ? enUS : et;

  return (
    <Box
      component="form"
      noValidate
      autoComplete="off"
      px={2}
      sx={{
        "& .MuiTextField-root": { my: 1 },
      }}
    >
      <Typography variant="caption" component="p" my={2} color="info.main">
        {t("common.requiredFieldsNote")}
      </Typography>
      <TextField
        required
        id="seat-count"
        label={t("ads.fields.availableSeatsShort")}
        type="number"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        error={props.errors.availableSeatCountError}
        helperText={
          props.errors.availableSeatCountError
            ? props.errors.availableSeatCountErrorText
            : undefined
        }
        value={props.transportOffer.availableSeatCount ?? ""}
        onChange={(e) =>
          props.setTransportOffer({
            ...props.transportOffer,
            availableSeatCount: parseOptionalNumberInput(e.target.value),
          })
        }
      />
      <TextField
        id="price"
        label={t("ads.fields.price")}
        type="number"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        error={Boolean(props.errors.priceError)}
        helperText={props.errors.priceError ? props.errors.priceErrorText : undefined}
        value={props.transportOffer.price ?? ""}
        onChange={(e) =>
          props.setTransportOffer({
            ...props.transportOffer,
            price: parseOptionalNumberInput(e.target.value),
          })
        }
      />
      <PaymentMethodFields
        acceptedPaymentMethods={props.transportOffer.acceptedPaymentMethods ?? []}
        paymentInstructions={props.transportOffer.paymentInstructions ?? ""}
        price={props.transportOffer.price ?? 0}
        methodsError={
          props.errors.acceptedPaymentMethodsError
            ? props.errors.acceptedPaymentMethodsErrorText
            : undefined
        }
        instructionsError={
          props.errors.paymentInstructionsError
            ? props.errors.paymentInstructionsErrorText
            : undefined
        }
        onChange={(next) =>
          props.setTransportOffer({
            ...props.transportOffer,
            acceptedPaymentMethods: next.acceptedPaymentMethods,
            paymentInstructions: next.paymentInstructions,
          })
        }
      />
      <TextField
        id="comment"
        label={t("ads.fields.comment")}
        type="text"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.transportOffer.description ?? ""}
        onChange={(e) =>
          props.setTransportOffer({ ...props.transportOffer, description: e.target.value })
        }
      />
      <LocalizationProvider dateAdapter={AdapterDateFns} adapterLocale={dateLocale}>
        <DateTimePicker
          label={t("ads.fields.startAt")}
          value={props.transportOffer.startAt}
          onChange={(newValue) => {
            props.setTransportOffer({ ...props.transportOffer, startAt: newValue });
          }}
          slotProps={{
            textField: {
              required: true,
              fullWidth: true,
              variant: "standard",
              error: props.errors.startAtError,
              helperText: props.errors.startAtError ? props.errors.startAtErrorText : undefined,
            },
          }}
        />
      </LocalizationProvider>
      <DepartureTimePresets
        value={props.transportOffer.startAt}
        onSelect={(nextDate) =>
          props.setTransportOffer({ ...props.transportOffer, startAt: nextDate })
        }
      />
      <RidePreferencesFields
        value={{
          luggageSize: props.transportOffer.luggageSize ?? null,
          petsAllowed: props.transportOffer.petsAllowed ?? null,
          smokingAllowed: props.transportOffer.smokingAllowed ?? null,
          flexiblePickup: props.transportOffer.flexiblePickup ?? null,
        }}
        onChange={(next) =>
          props.setTransportOffer({
            ...props.transportOffer,
            luggageSize: next.luggageSize ?? null,
            petsAllowed: next.petsAllowed ?? null,
            smokingAllowed: next.smokingAllowed ?? null,
            flexiblePickup: next.flexiblePickup ?? null,
          })
        }
      />
      <InstantBookFields
        value={{
          instantBookEnabled: Boolean(props.transportOffer.instantBookEnabled),
          instantBookVerifiedOnly: Boolean(props.transportOffer.instantBookVerifiedOnly),
          instantBookExcludeRecentNoShows: Boolean(
            props.transportOffer.instantBookExcludeRecentNoShows
          ),
          instantBookMinRating: props.transportOffer.instantBookMinRating ?? null,
        }}
        onChange={(next) =>
          props.setTransportOffer({
            ...props.transportOffer,
            instantBookEnabled: next.instantBookEnabled,
            instantBookVerifiedOnly: next.instantBookVerifiedOnly,
            instantBookExcludeRecentNoShows: next.instantBookExcludeRecentNoShows,
            instantBookMinRating: next.instantBookMinRating,
          })
        }
      />
    </Box>
  );
};

export default TransportOfferMainCreateEdit;
