import { Box, List, ListItem, ListItemText } from "@mui/material";
import { useTranslation } from "react-i18next";
import { ToTextHelper } from "../helpers/ToTextHelper";
import { normalizeLanguage } from "../i18n";
import type { TransportOfferDraft } from "../types/adWizardTypes";
import { formatInstantBookGuardrailsSummary } from "./ads/InstantBookBadge";
import PaymentMethodChips from "./ads/PaymentMethodChips";
import RidePreferenceChips, { hasRidePreferences } from "./ads/RidePreferenceChips";
import SummaryLine from "./SummaryLine";

const TransportOfferCreateEditSummary = (props: {
  transportOffer: TransportOfferDraft;
  recurrenceDates?: string[];
  scheduleName?: string;
  returnTripStartAt?: Date | null;
}) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const extraDates = props.recurrenceDates ?? [];
  const instantBookRules = formatInstantBookGuardrailsSummary(
    Boolean(props.transportOffer.instantBookVerifiedOnly),
    props.transportOffer.instantBookMinRating,
    t,
    Boolean(props.transportOffer.instantBookExcludeRecentNoShows)
  );

  return (
    <List
      sx={{
        width: "100%",
        bgcolor: "background.paper",
      }}
    >
      <SummaryLine
        itemName={`${t("ads.fields.startLocation")}:`}
        mainText={ToTextHelper.locationToText(props.transportOffer.startLocation)}
        subText={props.transportOffer.startLocation.description}
      />
      {props.transportOffer.stopLocations.length > 0 ? (
        <SummaryLine
          itemName={`${t("ads.stops.detailTitle")}:`}
          mainText={props.transportOffer.stopLocations
            .map((s) => {
              const label = [s.city, s.address].filter(Boolean).join(", ");
              const extras: string[] = [];
              if (typeof s.estimatedOffsetMinutes === "number") {
                extras.push(t("ads.stops.offsetShort", { minutes: s.estimatedOffsetMinutes }));
              }
              if (typeof s.priceFromStart === "number") {
                extras.push(t("ads.stops.priceFromStartValue", { price: s.priceFromStart }));
              }
              return extras.length > 0 ? `${label} (${extras.join(", ")})` : label;
            })
            .join(" → ")}
        />
      ) : null}
      <SummaryLine
        itemName={`${t("ads.fields.destinationLocation")}:`}
        mainText={ToTextHelper.locationToText(props.transportOffer.destinationLocation)}
        subText={props.transportOffer.destinationLocation.description}
      />
      <SummaryLine
        itemName={`${t("ads.fields.vehicle")}:`}
        mainText={ToTextHelper.vehicleToText(props.transportOffer.vehicle)}
      />
      <SummaryLine
        itemName={`${t("ads.fields.time")}:`}
        mainText={ToTextHelper.dateToText(props.transportOffer.startAt, lang)}
      />
      {extraDates.length > 0 ? (
        <SummaryLine
          itemName={`${t("wizard.recurrence.summaryLabel", { count: extraDates.length + 1 })}:`}
          mainText={extraDates.map((d) => ToTextHelper.dateToText(d, lang)).join(", ")}
          subText={props.scheduleName || undefined}
        />
      ) : null}
      {props.returnTripStartAt ? (
        <SummaryLine
          itemName={`${t("wizard.returnTrip.summaryLabel")}:`}
          mainText={`${ToTextHelper.locationToText(props.transportOffer.destinationLocation)} → ${ToTextHelper.locationToText(props.transportOffer.startLocation)}`}
          subText={ToTextHelper.dateToText(props.returnTripStartAt, lang)}
        />
      ) : null}
      <SummaryLine
        itemName={`${t("ads.fields.availableSeatsShort")}:`}
        mainText={props.transportOffer.availableSeatCount?.toString()}
      />
      <SummaryLine
        itemName={`${t("ads.fields.price")}:`}
        mainText={props.transportOffer.price?.toString()}
      />
      {(props.transportOffer.acceptedPaymentMethods?.length ?? 0) > 0 ? (
        <ListItem>
          <ListItemText
            primary={`${t("ads.payment.detailTitle")}:`}
            secondaryTypographyProps={{ component: "div" }}
            secondary={
              <Box sx={{ mt: 0.75 }}>
                <PaymentMethodChips
                  methods={props.transportOffer.acceptedPaymentMethods}
                  size="small"
                />
              </Box>
            }
          />
        </ListItem>
      ) : null}
      {props.transportOffer.paymentInstructions?.trim() ? (
        <SummaryLine
          itemName={`${t("ads.payment.instructionsTitle")}`}
          mainText={props.transportOffer.paymentInstructions.trim()}
        />
      ) : null}
      <SummaryLine
        itemName={`${t("ads.fields.comment")}:`}
        mainText={props.transportOffer.description}
      />
      <SummaryLine
        itemName={`${t("ads.instantBook.sectionTitle")}:`}
        mainText={
          props.transportOffer.instantBookEnabled
            ? t("ads.instantBook.summaryEnabled")
            : t("ads.instantBook.summaryDisabled")
        }
        subText={
          props.transportOffer.instantBookEnabled
            ? instantBookRules
              ? t("ads.instantBook.guardrailsSummary", { rules: instantBookRules })
              : t("ads.instantBook.guardrailNoRequirements")
            : undefined
        }
      />
      {hasRidePreferences(props.transportOffer) ? (
        <ListItem>
          <ListItemText
            primary={`${t("ads.preferences.detailTitle")}:`}
            secondaryTypographyProps={{ component: "div" }}
            secondary={
              <Box sx={{ mt: 0.75 }}>
                <RidePreferenceChips preferences={props.transportOffer} size="small" />
              </Box>
            }
          />
        </ListItem>
      ) : null}
    </List>
  );
};

export default TransportOfferCreateEditSummary;
