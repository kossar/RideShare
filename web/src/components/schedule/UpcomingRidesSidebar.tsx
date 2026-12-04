import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  Divider,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { useContext, useEffect, useState } from "react";
import { Link as RouterLink } from "react-router-dom";
import type { ScheduleItemModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { TransportService } from "../../services/TransportService";

const UpcomingRidesSidebar = () => {
  const { auth } = useContext(AppContext);
  const [items, setItems] = useState<ScheduleItemModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);

  useEffect(() => {
    if (!auth.token) {
      setItems([]);
      setLoadError(null);
      setLoading(false);
      return;
    }

    let active = true;
    const load = async () => {
      setLoading(true);
      setLoadError(null);
      const res = await TransportService.getSchedule(auth.token!, 5);
      if (active) {
        if (res.ok && res.data) {
          setItems(res.data);
        } else {
          setLoadError(res.messages?.join(" ") ?? "Sõitude laadimine ebaõnnestus.");
        }
        setLoading(false);
      }
    };

    void load();
    return () => {
      active = false;
    };
  }, [auth.token, reloadTick]);

  if (!auth.token) {
    return null;
  }

  return (
    <Box
      component="aside"
      aria-label="Järgmised sõidud"
      sx={{ display: { xs: "none", lg: "block" } }}
    >
      <Card variant="outlined">
        <CardContent>
          <Typography variant="h6" gutterBottom>
            Järgmised sõidud
          </Typography>
          <Divider sx={{ mb: 1.5 }} />

          {loading ? (
            <Stack spacing={1.5}>
              <Skeleton variant="rounded" height={48} />
              <Skeleton variant="rounded" height={48} />
            </Stack>
          ) : loadError ? (
            <Alert
              severity="error"
              action={
                <Button color="inherit" size="small" onClick={() => setReloadTick((n) => n + 1)}>
                  Proovi uuesti
                </Button>
              }
            >
              {loadError}
            </Alert>
          ) : items.length === 0 ? (
            <Typography variant="body2" color="text.secondary">
              Eelseisvaid sõite pole.
            </Typography>
          ) : (
            <Stack spacing={1.5}>
              {items.map((item) => {
                const isPassenger = item.role === "Passenger";
                const detailPath =
                  item.targetAdType === "Need"
                    ? `/transportneeds/${item.targetAdId}`
                    : `/transportoffers/${item.targetAdId}`;
                return (
                  <Box
                    key={`${item.id}-${item.targetAdType}`}
                    sx={{
                      p: 1.25,
                      borderRadius: 1,
                      borderLeft: 4,
                      borderLeftColor: isPassenger ? "primary.main" : "info.dark",
                      bgcolor: "action.hover",
                    }}
                  >
                    <Stack
                      direction="row"
                      justifyContent="space-between"
                      alignItems="center"
                      sx={{ mb: 0.5 }}
                    >
                      <Typography variant="body2" fontWeight={600}>
                        {item.originCity} &rarr; {item.destinationCity}
                      </Typography>
                      <Chip
                        label={
                          item.status === "Accepted"
                            ? "Kinnitatud"
                            : item.status === "Submitted"
                              ? "Ootel"
                              : "Avatud"
                        }
                        size="small"
                        color={
                          item.status === "Accepted"
                            ? "success"
                            : item.status === "Submitted"
                              ? "info"
                              : "default"
                        }
                      />
                    </Stack>
                    <Typography variant="caption" color="text.secondary" display="block">
                      {item.startAt ? ToTextHelper.dateToText(item.startAt) : "-"}
                    </Typography>
                    <Button
                      component={RouterLink}
                      to={detailPath}
                      size="small"
                      sx={{ mt: 0.5, px: 0 }}
                    >
                      Vaata
                    </Button>
                  </Box>
                );
              })}
            </Stack>
          )}

          <Divider sx={{ my: 1.5 }} />
          <Button
            component={RouterLink}
            to="/my-schedule"
            variant="outlined"
            size="small"
            fullWidth
          >
            Vaata kogu plaani
          </Button>
        </CardContent>
      </Card>
    </Box>
  );
};

export default UpcomingRidesSidebar;
