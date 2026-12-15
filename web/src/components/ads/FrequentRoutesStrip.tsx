import DirectionsCarIcon from "@mui/icons-material/DirectionsCar";
import PersonIcon from "@mui/icons-material/Person";
import ReplayIcon from "@mui/icons-material/Replay";
import SwapHorizIcon from "@mui/icons-material/SwapHoriz";
import { Box, Button, Chip, Paper, Stack, Typography } from "@mui/material";
import { useContext, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import type { FrequentRouteModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { TransportService } from "../../services/TransportService";
import CloneRideDialog, { type CloneRideTarget } from "./CloneRideDialog";

export interface FrequentRoutesStripProps {
  onCloned?: (createdId: string, adType: "Offer" | "Need") => void;
}

const FrequentRoutesStrip = ({ onCloned }: FrequentRoutesStripProps) => {
  const { t } = useTranslation();
  const { auth, connectivityRetryTick = 0 } = useContext(AppContext);
  const [routes, setRoutes] = useState<FrequentRouteModel[]>([]);
  const [cloneTarget, setCloneTarget] = useState<CloneRideTarget | null>(null);

  useEffect(() => {
    if (!auth.token) {
      setRoutes([]);
      return;
    }

    const controller = new AbortController();
    const load = async () => {
      const res = await TransportService.getFrequentRoutes(auth.token!, controller.signal);
      if (controller.signal.aborted || res.aborted) {
        return;
      }
      if (res.ok && Array.isArray(res.data)) {
        setRoutes(res.data);
      } else {
        setRoutes([]);
      }
    };

    void load();
    return () => {
      controller.abort();
    };
  }, [auth.token, connectivityRetryTick]);

  if (!auth.token || routes.length === 0) {
    return null;
  }

  return (
    <Paper
      variant="outlined"
      data-testid="frequent-routes-strip"
      sx={{ p: 2, mb: 3, borderRadius: 2 }}
    >
      <Stack spacing={1.5}>
        <Box>
          <Typography variant="subtitle1" fontWeight={700}>
            {t("repeatRide.frequentRoutesTitle")}
          </Typography>
          <Typography variant="caption" color="text.secondary">
            {t("repeatRide.frequentRoutesSubtitle")}
          </Typography>
        </Box>

        <Stack spacing={1.25}>
          {routes.map((route) => {
            const isDriver = route.role === "Driver";
            const seatUnit = t("common.seat", { count: route.typicalSeats });
            return (
              <Paper
                key={`${route.role}-${route.sourceAdId}-${route.originCity}-${route.destinationCity}`}
                variant="outlined"
                sx={{
                  p: 1.25,
                  borderRadius: 1.5,
                  display: "flex",
                  flexDirection: { xs: "column", sm: "row" },
                  justifyContent: "space-between",
                  alignItems: { xs: "flex-start", sm: "center" },
                  gap: 1.25,
                }}
              >
                <Box sx={{ minWidth: 0 }}>
                  <Stack
                    direction="row"
                    spacing={0.75}
                    alignItems="center"
                    flexWrap="wrap"
                    useFlexGap
                    sx={{ mb: 0.5 }}
                  >
                    <Chip
                      size="small"
                      icon={
                        isDriver ? (
                          <DirectionsCarIcon fontSize="small" />
                        ) : (
                          <PersonIcon fontSize="small" />
                        )
                      }
                      color={isDriver ? "info" : "primary"}
                      variant="outlined"
                      label={
                        isDriver
                          ? t("repeatRide.frequentRouteRoleDriver")
                          : t("repeatRide.frequentRouteRolePassenger")
                      }
                    />
                    <Typography variant="subtitle2" fontWeight={600}>
                      {route.originCity} &rarr; {route.destinationCity}
                    </Typography>
                    {route.tripCount > 1 ? (
                      <Chip
                        size="small"
                        variant="outlined"
                        label={t("repeatRide.frequentRouteTrips", { count: route.tripCount })}
                      />
                    ) : null}
                  </Stack>
                  <Typography variant="caption" color="text.secondary">
                    {t("repeatRide.frequentRouteMeta", {
                      price: route.typicalPrice,
                      seats: route.typicalSeats,
                      unit: seatUnit,
                    })}
                  </Typography>
                </Box>

                <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                  <Button
                    size="small"
                    variant="contained"
                    startIcon={<ReplayIcon fontSize="small" />}
                    onClick={() =>
                      setCloneTarget({
                        adId: route.sourceAdId,
                        adType: route.sourceAdType,
                        originCity: route.originCity,
                        destinationCity: route.destinationCity,
                        reverseRoute: false,
                        hasStops: route.sourceAdType === "Offer",
                      })
                    }
                  >
                    {t("repeatRide.rideAgain")}
                  </Button>
                  <Button
                    size="small"
                    variant="outlined"
                    startIcon={<SwapHorizIcon fontSize="small" />}
                    onClick={() =>
                      setCloneTarget({
                        adId: route.sourceAdId,
                        adType: route.sourceAdType,
                        originCity: route.originCity,
                        destinationCity: route.destinationCity,
                        reverseRoute: true,
                        hasStops: route.sourceAdType === "Offer",
                      })
                    }
                  >
                    {t("repeatRide.postReturnTrip")}
                  </Button>
                </Stack>
              </Paper>
            );
          })}
        </Stack>
      </Stack>

      <CloneRideDialog
        target={cloneTarget}
        jwt={auth.token}
        onClose={() => setCloneTarget(null)}
        onCloned={onCloned}
      />
    </Paper>
  );
};

export default FrequentRoutesStrip;
