import AutoAwesomeOutlinedIcon from "@mui/icons-material/AutoAwesomeOutlined";
import {
  Button,
  Card,
  CardContent,
  Chip,
  List,
  ListItem,
  ListItemText,
  Stack,
  Typography,
} from "@mui/material";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { TransportAdListModel } from "../../api/types";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";

export interface OppositeSideSuggestionsCardProps {
  sourceAdType: "Need" | "Offer";
  items: TransportAdListModel[];
  totalCount: number;
  originCity?: string | null;
  destinationCity?: string | null;
}

const OppositeSideSuggestionsCard = ({
  sourceAdType,
  items,
  totalCount,
  originCity,
  destinationCity,
}: OppositeSideSuggestionsCardProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);

  if (totalCount <= 0 || items.length === 0) {
    return null;
  }

  const targetIsOffer = sourceAdType === "Need";
  const targetBasePath = targetIsOffer ? "/transportoffers" : "/transportneeds";
  const browseParams = new URLSearchParams();
  if (originCity?.trim()) browseParams.set("originCity", originCity.trim());
  if (destinationCity?.trim()) browseParams.set("destinationCity", destinationCity.trim());
  const browseUrl = browseParams.toString()
    ? `${targetBasePath}?${browseParams.toString()}`
    : targetBasePath;

  return (
    <Card variant="outlined" sx={{ mt: 2 }}>
      <CardContent>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems={{ xs: "flex-start", sm: "center" }}
          spacing={1}
          sx={{ mb: 1.5 }}
        >
          <Stack direction="row" spacing={1} alignItems="center">
            <AutoAwesomeOutlinedIcon color="primary" fontSize="small" />
            <Typography variant="subtitle1" fontWeight={600}>
              {targetIsOffer
                ? t("ads.suggestions.headingOffers", { count: totalCount })
                : t("ads.suggestions.headingNeeds", { count: totalCount })}
            </Typography>
          </Stack>
          <Button size="small" component={RouterLink} to={browseUrl}>
            {t("ads.suggestions.browseAll")}
          </Button>
        </Stack>

        <List disablePadding>
          {items.map((item) => {
            const detailPath = item.isTransportNeed
              ? `/transportneeds/${item.id}`
              : `/transportoffers/${item.id}`;
            const seatsCount = item.isTransportNeed
              ? (item.personSeatCount ?? 1)
              : (item.remainingSeatCount ?? item.personSeatCount ?? 1);

            return (
              <ListItem
                key={item.id}
                divider
                disableGutters
                secondaryAction={
                  <Button size="small" variant="outlined" component={RouterLink} to={detailPath}>
                    {t("common.view")}
                  </Button>
                }
              >
                <ListItemText
                  primary={
                    <Stack
                      direction="row"
                      spacing={1}
                      alignItems="center"
                      flexWrap="wrap"
                      useFlexGap
                      sx={{ pr: 8 }}
                    >
                      <Typography variant="body2" fontWeight={600}>
                        {item.startLocationCity} → {item.destinationLocationCity}
                      </Typography>
                      <Chip size="small" variant="outlined" label={`${item.price ?? 0} €`} />
                    </Stack>
                  }
                  secondary={[
                    item.startAt ? ToTextHelper.dateToText(item.startAt, lang) : "",
                    `${seatsCount} ${t("common.seat", { count: seatsCount })}`,
                    item.posterFirstName ?? "",
                  ]
                    .filter(Boolean)
                    .join(" · ")}
                />
              </ListItem>
            );
          })}
        </List>
      </CardContent>
    </Card>
  );
};

export default OppositeSideSuggestionsCard;
