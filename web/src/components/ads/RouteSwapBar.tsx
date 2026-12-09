import { SwapHoriz as SwapHorizIcon } from "@mui/icons-material";
import { Box, Button, Paper, Stack, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import { formatLocationLabel, hasLocationInput } from "../../helpers/adWizardHelpers";
import type { LocationDraft } from "../../types/adWizardTypes";

export interface RouteSwapBarProps {
  startLocation: LocationDraft;
  destinationLocation: LocationDraft;
  onSwap: () => void;
}

const RouteSwapBar = ({ startLocation, destinationLocation, onSwap }: RouteSwapBarProps) => {
  const { t } = useTranslation();

  const hasStart = hasLocationInput(startLocation);
  const hasDest = hasLocationInput(destinationLocation);
  const canSwap = hasStart || hasDest;

  const startLabel = formatLocationLabel(startLocation) || t("wizard.routeNotSet");
  const destLabel = formatLocationLabel(destinationLocation) || t("wizard.routeNotSet");

  return (
    <Paper
      variant="outlined"
      sx={{
        mb: 2.5,
        mx: 2,
        px: 1.5,
        py: 1,
        bgcolor: "action.hover",
      }}
    >
      <Stack
        direction={{ xs: "column", sm: "row" }}
        alignItems={{ xs: "stretch", sm: "center" }}
        justifyContent="space-between"
        spacing={1}
      >
        <Box sx={{ minWidth: 0 }}>
          <Typography variant="body2" noWrap title={`${startLabel} → ${destLabel}`}>
            {startLabel} → {destLabel}
          </Typography>
        </Box>
        <Button
          type="button"
          size="small"
          variant="outlined"
          startIcon={<SwapHorizIcon />}
          disabled={!canSwap}
          onClick={onSwap}
          sx={{ flexShrink: 0 }}
        >
          {t("wizard.swapOriginDestination")}
        </Button>
      </Stack>
    </Paper>
  );
};

export default RouteSwapBar;
