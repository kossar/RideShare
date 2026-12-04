import { List } from "@mui/material";
import { ITransportNeed } from "../dto/ITransportNeed";
import { ToTextHelper } from "../helpers/ToTextHelper";
import SummaryLine from "./SummaryLine";

const TransportNeedCreateEditSummary = (props: {
  transportNeed: ITransportNeed;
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
        itemName="Alguskoht"
        mainText={ToTextHelper.locationToText(props.transportNeed.startLocation)}
        subText={props.transportNeed.startLocation.description}
      />
      <SummaryLine
        itemName="Sihtkoht"
        mainText={ToTextHelper.locationToText(props.transportNeed.destinationLocation)}
        subText={props.transportNeed.destinationLocation.description}
      />
      <SummaryLine itemName="Aeg" mainText={ToTextHelper.dateToText(props.transportNeed.startAt)} />
      {extraDates.length > 0 ? (
        <SummaryLine
          itemName={`Korduvad ajad (kokku ${extraDates.length + 1} sõitu)`}
          mainText={extraDates.map((d) => ToTextHelper.dateToText(d)).join(", ")}
          subText={props.scheduleName || undefined}
        />
      ) : null}
      <SummaryLine itemName="Inimeste arv" mainText={props.transportNeed.personCount.toString()} />
      <SummaryLine itemName="Piirhind" mainText={props.transportNeed.price?.toString()} />
      <SummaryLine itemName="Kommentaar" mainText={props.transportNeed.description} />
    </List>
  );
};

export default TransportNeedCreateEditSummary;
