import CalendarMonthIcon from "@mui/icons-material/CalendarMonthOutlined";
import DownloadIcon from "@mui/icons-material/DownloadOutlined";
import OpenInNewIcon from "@mui/icons-material/OpenInNewOutlined";
import {
  Button,
  CircularProgress,
  ListItemIcon,
  ListItemText,
  Menu,
  MenuItem,
} from "@mui/material";
import { useState, type MouseEvent } from "react";
import { useTranslation } from "react-i18next";
import { useSnackbar } from "../../context/SnackbarContext";
import {
  buildCalendarFilename,
  buildGoogleCalendarUrl,
  buildOutlookCalendarUrl,
  triggerIcsDownload,
} from "../../helpers/calendarExport";
import { TransportService } from "../../services/TransportService";

export interface AddToCalendarMenuProps {
  transportId: string;
  originCity: string;
  originAddress?: string | null;
  destinationCity: string;
  destinationAddress?: string | null;
  startAt: string;
  estimatedMinutes?: number | null;
  deepLinkPath?: string | null;
  jwt: string;
  size?: "small" | "medium";
  fullWidth?: boolean;
}

const AddToCalendarMenu = ({
  transportId,
  originCity,
  originAddress,
  destinationCity,
  destinationAddress,
  startAt,
  estimatedMinutes,
  deepLinkPath,
  jwt,
  size = "small",
  fullWidth = false,
}: AddToCalendarMenuProps) => {
  const { t } = useTranslation();
  const { showSnackbar } = useSnackbar();
  const [anchorEl, setAnchorEl] = useState<HTMLElement | null>(null);
  const [downloading, setDownloading] = useState(false);

  const open = Boolean(anchorEl);

  const handleOpenMenu = (event: MouseEvent<HTMLButtonElement>) => {
    setAnchorEl(event.currentTarget);
  };

  const handleCloseMenu = () => {
    setAnchorEl(null);
  };

  const eventInput = {
    originCity,
    originAddress,
    destinationCity,
    destinationAddress,
    startAt,
    estimatedMinutes,
    deepLinkPath,
  };

  const handleOpenExternal = (url: string) => {
    handleCloseMenu();
    window.open(url, "_blank", "noopener,noreferrer");
  };

  const handleDownloadIcs = async () => {
    handleCloseMenu();
    setDownloading(true);
    const res = await TransportService.downloadCalendarIcs(transportId, jwt);
    setDownloading(false);

    if (res.ok && res.data) {
      triggerIcsDownload(res.data, buildCalendarFilename(originCity, destinationCity));
      showSnackbar(t("trips.calendarDownloaded"), "success");
    } else {
      showSnackbar(
        res.messages?.filter(Boolean).join(" ") || t("trips.calendarDownloadFailed"),
        "error"
      );
    }
  };

  return (
    <>
      <Button
        variant="outlined"
        size={size}
        fullWidth={fullWidth}
        disabled={downloading}
        startIcon={
          downloading ? (
            <CircularProgress size={16} color="inherit" />
          ) : (
            <CalendarMonthIcon fontSize="small" />
          )
        }
        aria-haspopup="menu"
        aria-expanded={open ? "true" : undefined}
        onClick={handleOpenMenu}
      >
        {t("trips.addToCalendar")}
      </Button>
      <Menu
        anchorEl={anchorEl}
        open={open}
        onClose={handleCloseMenu}
        anchorOrigin={{ vertical: "bottom", horizontal: "right" }}
        transformOrigin={{ vertical: "top", horizontal: "right" }}
      >
        <MenuItem onClick={() => handleOpenExternal(buildGoogleCalendarUrl(eventInput))}>
          <ListItemIcon>
            <OpenInNewIcon fontSize="small" />
          </ListItemIcon>
          <ListItemText>{t("trips.calendarGoogle")}</ListItemText>
        </MenuItem>
        <MenuItem onClick={() => void handleDownloadIcs()}>
          <ListItemIcon>
            <DownloadIcon fontSize="small" />
          </ListItemIcon>
          <ListItemText>{t("trips.calendarApple")}</ListItemText>
        </MenuItem>
        <MenuItem onClick={() => handleOpenExternal(buildOutlookCalendarUrl(eventInput))}>
          <ListItemIcon>
            <OpenInNewIcon fontSize="small" />
          </ListItemIcon>
          <ListItemText>{t("trips.calendarOutlook")}</ListItemText>
        </MenuItem>
        <MenuItem onClick={() => void handleDownloadIcs()}>
          <ListItemIcon>
            <DownloadIcon fontSize="small" />
          </ListItemIcon>
          <ListItemText>{t("trips.calendarIcs")}</ListItemText>
        </MenuItem>
      </Menu>
    </>
  );
};

export default AddToCalendarMenu;
