import { List } from "@mui/material";
import { ToTextHelper } from "../helpers/ToTextHelper";
import SummaryLine from "./SummaryLine";
import { ITransportOffer } from "../dto/ITransportOffer";

const TransportOfferCreateEditSummary = (props: {
  transportOffer: ITransportOffer;
  recurrenceDates?: string[];
  scheduleName?: string;
}) => {
  const extraDates = props.recurrenceDates ?? [];

  return (
    <List
      sx={{
        width: "100%",
        bgcolor: "background.paper",
      }}
    >
      <SummaryLine
        itemName="Alguskoht:"
        mainText={ToTextHelper.locationToText(props.transportOffer.startLocation)}
        subText={props.transportOffer.startLocation.description}
      />
      <SummaryLine
        itemName="Sihtkoht:"
        mainText={ToTextHelper.locationToText(props.transportOffer.destinationLocation)}
        subText={props.transportOffer.destinationLocation.description}
      />
      <SummaryLine
        itemName="Sõiduk:"
        mainText={ToTextHelper.vehicleToText(props.transportOffer.vehicle)}
      />
      <SummaryLine
        itemName="Aeg:"
        mainText={ToTextHelper.dateToText(props.transportOffer.startAt)}
      />
      {extraDates.length > 0 ? (
        <SummaryLine
          itemName={`Korduvad ajad (kokku ${extraDates.length + 1} sõitu):`}
          mainText={extraDates.map((d) => ToTextHelper.dateToText(d)).join(", ")}
          subText={props.scheduleName || undefined}
        />
      ) : null}
      <SummaryLine
        itemName="Vabu kohti:"
        mainText={props.transportOffer.availableSeatCount.toString()}
      />
      <SummaryLine itemName="Hind:" mainText={props.transportOffer.price?.toString()} />
      <SummaryLine itemName="Kommentaar:" mainText={props.transportOffer.description} />
    </List>
  );
};

export default TransportOfferCreateEditSummary;
