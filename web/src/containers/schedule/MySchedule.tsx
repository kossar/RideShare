import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  Container,
  Paper,
  Skeleton,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Typography,
} from "@mui/material";
import { useCallback, useContext, useEffect, useState } from "react";
import { Link as RouterLink } from "react-router-dom";
import type { ScheduleItemModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { TransportService } from "../../services/TransportService";

function scheduleStatusInfo(status?: string | null): {
  label: string;
  color: "default" | "info" | "success" | "warning" | "error";
} {
  switch (status) {
    case "Open":
      return { label: "Avatud", color: "default" };
    case "Submitted":
      return { label: "Ootel", color: "info" };
    case "Accepted":
      return { label: "Kinnitatud", color: "success" };
    case "Denied":
      return { label: "Keeldutud", color: "error" };
    case "Cancelled":
      return { label: "Tühistatud", color: "warning" };
    case "Completed":
      return { label: "Lõpetatud", color: "default" };
    default:
      return { label: status ?? "-", color: "default" };
  }
}

function getDetailPath(item: ScheduleItemModel): string {
  return item.targetAdType === "Need"
    ? `/transportneeds/${item.targetAdId}`
    : `/transportoffers/${item.targetAdId}`;
}

const MySchedule = () => {
  const { auth } = useContext(AppContext);
  const [items, setItems] = useState<ScheduleItemModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const loadSchedule = useCallback(async () => {
    if (!auth.token) {
      setLoading(false);
      return;
    }
    setLoading(true);
    setLoadError(null);
    const result = await TransportService.getSchedule(auth.token, 50);
    if (result.ok && result.data) {
      setItems(result.data);
    } else {
      setLoadError(result.messages?.join(" ") ?? "Plaani laadimine ebaõnnestus.");
    }
    setLoading(false);
  }, [auth.token]);

  useEffect(() => {
    let active = true;
    const run = async () => {
      if (!auth.token) {
        if (active) setLoading(false);
        return;
      }
      setLoading(true);
      setLoadError(null);
      const result = await TransportService.getSchedule(auth.token, 50);
      if (!active) return;
      if (result.ok && result.data) {
        setItems(result.data);
      } else {
        setLoadError(result.messages?.join(" ") ?? "Plaani laadimine ebaõnnestus.");
      }
      setLoading(false);
    };
    void run();
    return () => {
      active = false;
    };
  }, [auth.token]);

  return (
    <Container maxWidth="lg" sx={{ my: 4 }}>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "flex-start", sm: "center" }}
        spacing={2}
        sx={{ mb: 3 }}
      >
        <Typography variant="h4" component="h1">
          Minu plaan
        </Typography>
        <Stack direction="row" spacing={1}>
          <Chip
            label="Olen reisija"
            size="small"
            sx={{ bgcolor: "primary.main", color: "primary.contrastText" }}
          />
          <Chip
            label="Olen juht"
            size="small"
            sx={{ bgcolor: "info.dark", color: "info.contrastText" }}
          />
        </Stack>
      </Stack>

      {loading ? (
        <Stack spacing={2}>
          <Skeleton variant="rounded" height={64} />
          <Skeleton variant="rounded" height={64} />
          <Skeleton variant="rounded" height={64} />
        </Stack>
      ) : loadError ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void loadSchedule()}>
              Proovi uuesti
            </Button>
          }
        >
          {loadError}
        </Alert>
      ) : items.length === 0 ? (
        <Card variant="outlined">
          <CardContent>
            <Typography variant="body1" color="text.secondary" gutterBottom>
              Sul ei ole hetkel ühtegi eelseisvat sõitu.
            </Typography>
            <Stack direction="row" spacing={2} sx={{ mt: 2 }}>
              <Button component={RouterLink} to="/transportoffers" variant="contained" size="small">
                Sirvi pakkumisi
              </Button>
              <Button component={RouterLink} to="/transportneeds" variant="outlined" size="small">
                Sirvi soove
              </Button>
            </Stack>
          </CardContent>
        </Card>
      ) : (
        <>
          {/* Desktop table view */}
          <TableContainer component={Paper} sx={{ display: { xs: "none", md: "block" } }}>
            <Table aria-label="Minu plaan">
              <TableHead>
                <TableRow>
                  <TableCell>Roll</TableCell>
                  <TableCell>Marsruut</TableCell>
                  <TableCell>Algusaeg</TableCell>
                  <TableCell>Kaaslane</TableCell>
                  <TableCell>Staatus</TableCell>
                  <TableCell align="right">Tegevus</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {items.map((item) => {
                  const isPassenger = item.role === "Passenger";
                  const badge = scheduleStatusInfo(item.status);
                  return (
                    <TableRow
                      key={`${item.id}-${item.targetAdType}`}
                      sx={{
                        borderLeft: 4,
                        borderLeftColor: isPassenger ? "primary.main" : "info.dark",
                      }}
                    >
                      <TableCell>
                        <Chip
                          label={isPassenger ? "Olen reisija" : "Olen juht"}
                          size="small"
                          sx={{
                            bgcolor: isPassenger ? "primary.main" : "info.dark",
                            color: isPassenger ? "primary.contrastText" : "info.contrastText",
                          }}
                        />
                      </TableCell>
                      <TableCell>
                        <Typography variant="body2" fontWeight={600}>
                          {item.originCity} &rarr; {item.destinationCity}
                        </Typography>
                        {item.originAddress ? (
                          <Typography variant="caption" color="text.secondary">
                            {item.originAddress}
                          </Typography>
                        ) : null}
                      </TableCell>
                      <TableCell>
                        {item.startAt ? ToTextHelper.dateToText(item.startAt) : "-"}
                      </TableCell>
                      <TableCell>{item.counterpartName ?? "Ootab kaaslast"}</TableCell>
                      <TableCell>
                        <Chip label={badge.label} color={badge.color} size="small" />
                      </TableCell>
                      <TableCell align="right">
                        <Button
                          component={RouterLink}
                          to={getDetailPath(item)}
                          variant="contained"
                          size="small"
                        >
                          Vaata
                        </Button>
                      </TableCell>
                    </TableRow>
                  );
                })}
              </TableBody>
            </Table>
          </TableContainer>

          {/* Mobile stacked cards view */}
          <Stack spacing={2} sx={{ display: { xs: "flex", md: "none" } }}>
            {items.map((item) => {
              const isPassenger = item.role === "Passenger";
              const badge = scheduleStatusInfo(item.status);
              return (
                <Card
                  key={`${item.id}-${item.targetAdType}-mobile`}
                  variant="outlined"
                  sx={{
                    borderLeft: 5,
                    borderLeftColor: isPassenger ? "primary.main" : "info.dark",
                  }}
                >
                  <CardContent>
                    <Stack
                      direction="row"
                      justifyContent="space-between"
                      alignItems="center"
                      sx={{ mb: 1 }}
                    >
                      <Chip
                        label={isPassenger ? "Olen reisija" : "Olen juht"}
                        size="small"
                        sx={{
                          bgcolor: isPassenger ? "primary.main" : "info.dark",
                          color: isPassenger ? "primary.contrastText" : "info.contrastText",
                        }}
                      />
                      <Chip label={badge.label} color={badge.color} size="small" />
                    </Stack>
                    <Typography variant="subtitle1" fontWeight={600}>
                      {item.originCity} &rarr; {item.destinationCity}
                    </Typography>
                    {item.originAddress ? (
                      <Typography variant="body2" color="text.secondary">
                        {item.originAddress}
                      </Typography>
                    ) : null}
                    <Typography variant="body2" sx={{ mt: 1 }}>
                      <strong>Algusaeg:</strong>{" "}
                      {item.startAt ? ToTextHelper.dateToText(item.startAt) : "-"}
                    </Typography>
                    <Typography variant="body2">
                      <strong>Kaaslane:</strong> {item.counterpartName ?? "Ootab kaaslast"}
                    </Typography>
                    <Box sx={{ mt: 1.5 }}>
                      <Button
                        component={RouterLink}
                        to={getDetailPath(item)}
                        variant="contained"
                        size="small"
                        fullWidth
                      >
                        Vaata
                      </Button>
                    </Box>
                  </CardContent>
                </Card>
              );
            })}
          </Stack>
        </>
      )}
    </Container>
  );
};

export default MySchedule;
