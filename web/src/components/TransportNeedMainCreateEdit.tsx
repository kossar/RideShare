import { Box, TextField, Typography } from "@mui/material";
import { AdapterDateFns } from "@mui/x-date-pickers/AdapterDateFnsV3";
import { LocalizationProvider } from "@mui/x-date-pickers/LocalizationProvider";
import { DateTimePicker } from "@mui/x-date-pickers/DateTimePicker";
import { enUS } from "date-fns/locale/en-US";
import { et } from "date-fns/locale/et";
import { useTranslation } from "react-i18next";
import { parseOptionalNumberInput } from "../helpers/adWizardHelpers";
import { normalizeLanguage } from "../i18n";
import { ITransportNeedCreateEditProps } from "../types/ITransportNeedCreateEditProps";
import DepartureTimePresets from "./ads/DepartureTimePresets";
import RidePreferencesFields from "./ads/RidePreferencesFields";

const TransportNeedMainCreateEdit = (props: ITransportNeedCreateEditProps) => {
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
        id="person-count"
        label={t("ads.fields.personCount")}
        type="number"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        error={props.errors.personCountError}
        helperText={props.errors.personCountError ? props.errors.personCountErrorText : undefined}
        value={props.transportNeed.personCount ?? ""}
        onChange={(e) =>
          props.setTransportNeed({
            ...props.transportNeed,
            personCount: parseOptionalNumberInput(e.target.value),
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
        value={props.transportNeed.price ?? ""}
        onChange={(e) =>
          props.setTransportNeed({
            ...props.transportNeed,
            price: parseOptionalNumberInput(e.target.value),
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
        value={props.transportNeed.description ?? ""}
        onChange={(e) =>
          props.setTransportNeed({ ...props.transportNeed, description: e.target.value })
        }
      />
      <LocalizationProvider dateAdapter={AdapterDateFns} adapterLocale={dateLocale}>
        <DateTimePicker
          label={t("ads.fields.startAt")}
          value={props.transportNeed.startAt}
          onChange={(newValue) => {
            props.setTransportNeed({ ...props.transportNeed, startAt: newValue });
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
        value={props.transportNeed.startAt}
        onSelect={(nextDate) =>
          props.setTransportNeed({ ...props.transportNeed, startAt: nextDate })
        }
      />
      <RidePreferencesFields
        value={{
          luggageSize: props.transportNeed.luggageSize ?? null,
          petsAllowed: props.transportNeed.petsAllowed ?? null,
          smokingAllowed: props.transportNeed.smokingAllowed ?? null,
          flexiblePickup: props.transportNeed.flexiblePickup ?? null,
        }}
        onChange={(next) =>
          props.setTransportNeed({
            ...props.transportNeed,
            luggageSize: next.luggageSize ?? null,
            petsAllowed: next.petsAllowed ?? null,
            smokingAllowed: next.smokingAllowed ?? null,
            flexiblePickup: next.flexiblePickup ?? null,
          })
        }
      />
    </Box>
  );
};

export default TransportNeedMainCreateEdit;
