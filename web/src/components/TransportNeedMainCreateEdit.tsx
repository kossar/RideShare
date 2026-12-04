import { Box, TextField, Typography } from "@mui/material";
import { AdapterDateFns } from "@mui/x-date-pickers/AdapterDateFnsV3";
import { LocalizationProvider } from "@mui/x-date-pickers/LocalizationProvider";
import { DateTimePicker } from "@mui/x-date-pickers/DateTimePicker";
import { enUS } from "date-fns/locale/en-US";
import { et } from "date-fns/locale/et";
import { useTranslation } from "react-i18next";
import { normalizeLanguage } from "../i18n";
import { ITransportNeedCreateEditProps } from "../types/ITransportNeedCreateEditProps";

const TransportNeedMainCreateEdit = (props: ITransportNeedCreateEditProps) => {
  const { t, i18n } = useTranslation();
  const dateLocale = normalizeLanguage(i18n.language) === "en" ? enUS : et;

  return (
    <Box
      component="form"
      autoComplete="off"
      px={2}
      sx={{
        "& .MuiTextField-root": { my: 1 },
      }}
    >
      <Typography variant="caption" component={"p"} my={2} color="palette.info">
        {t("common.requiredFieldsNote")}
      </Typography>
      <TextField
        required
        id="person-count"
        label={t("ads.fields.personCount")}
        type={"number"}
        aria-describedby={t("ads.fields.personCount")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.transportNeed.personCount}
        onChange={(e) =>
          props.setTransportNeed({ ...props.transportNeed, personCount: Number(e.target.value) })
        }
      />
      <TextField
        id="price"
        label={t("ads.fields.price")}
        type="number"
        autoComplete="current-price"
        aria-describedby={t("ads.fields.price")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.transportNeed.price}
        onChange={(e) =>
          props.setTransportNeed({ ...props.transportNeed, price: Number(e.target.value) })
        }
      />
      <TextField
        required
        id="comment"
        label={t("ads.fields.comment")}
        type="text"
        autoComplete="current-comment"
        aria-describedby={t("ads.fields.comment")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.transportNeed.description}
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
          slotProps={{ textField: { variant: "standard" } }}
        />
      </LocalizationProvider>
    </Box>
  );
};

export default TransportNeedMainCreateEdit;
