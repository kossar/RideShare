import { Box, List, ListItem, ListItemText } from "@mui/material";
import { useTranslation } from "react-i18next";
import { ToTextHelper } from "../helpers/ToTextHelper";
import { normalizeLanguage } from "../i18n";
import type { TransportNeedDraft } from "../types/adWizardTypes";
import RidePreferenceChips, { hasRidePreferences } from "./ads/RidePreferenceChips";
import SummaryLine from "./SummaryLine";

const TransportNeedCreateEditSummary = (props: {
  transportNeed: TransportNeedDraft;
  recurrenceDates?: string[];
  scheduleName?: string;
  returnTripStartAt?: Date | null;
}) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const extraDates = props.recurrenceDates ?? [];

  return (
    <List
      sx={{
        width: "100%",
        bgcolor: "background.paper",
      }}
    >
      <SummaryLine
        itemName={t("ads.fields.startLocation")}
        mainText={ToTextHelper.locationToText(props.transportNeed.startLocation)}
        subText={props.transportNeed.startLocation.description}
      />
      <SummaryLine
        itemName={t("ads.fields.destinationLocation")}
        mainText={ToTextHelper.locationToText(props.transportNeed.destinationLocation)}
        subText={props.transportNeed.destinationLocation.description}
      />
      <SummaryLine
        itemName={t("ads.fields.time")}
        mainText={ToTextHelper.dateToText(props.transportNeed.startAt, lang)}
      />
      {extraDates.length > 0 ? (
        <SummaryLine
          itemName={t("wizard.recurrence.summaryLabel", { count: extraDates.length + 1 })}
          mainText={extraDates.map((d) => ToTextHelper.dateToText(d, lang)).join(", ")}
          subText={props.scheduleName || undefined}
        />
      ) : null}
      {props.returnTripStartAt ? (
        <SummaryLine
          itemName={t("wizard.returnTrip.summaryLabel")}
          mainText={`${ToTextHelper.locationToText(props.transportNeed.destinationLocation)} → ${ToTextHelper.locationToText(props.transportNeed.startLocation)}`}
          subText={ToTextHelper.dateToText(props.returnTripStartAt, lang)}
        />
      ) : null}
      <SummaryLine
        itemName={t("ads.fields.personCount")}
        mainText={props.transportNeed.personCount?.toString()}
      />
      <SummaryLine
        itemName={t("ads.fields.maxPrice")}
        mainText={props.transportNeed.price?.toString()}
      />
      <SummaryLine itemName={t("ads.fields.comment")} mainText={props.transportNeed.description} />
      {hasRidePreferences(props.transportNeed) ? (
        <ListItem>
          <ListItemText
            primary={t("ads.preferences.detailTitle")}
            secondary={
              <Box component="span" sx={{ display: "inline-block", mt: 0.75 }}>
                <RidePreferenceChips preferences={props.transportNeed} size="small" />
              </Box>
            }
          />
        </ListItem>
      ) : null}
    </List>
  );
};

export default TransportNeedCreateEditSummary;
