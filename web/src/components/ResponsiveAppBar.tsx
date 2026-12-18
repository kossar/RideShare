import * as React from "react";
import { useContext } from "react";
import DarkModeRoundedIcon from "@mui/icons-material/DarkModeRounded";
import DirectionsCarRoundedIcon from "@mui/icons-material/DirectionsCarRounded";
import LightModeRoundedIcon from "@mui/icons-material/LightModeRounded";
import MenuIcon from "@mui/icons-material/Menu";
import {
  AppBar,
  Avatar,
  Badge,
  Box,
  Button,
  ButtonGroup,
  Container,
  Divider,
  Drawer,
  IconButton,
  List,
  ListItem,
  ListItemButton,
  ListItemText,
  Menu,
  MenuItem,
  Stack,
  Toolbar,
  Tooltip,
  Typography,
} from "@mui/material";
import { alpha, useTheme } from "@mui/material/styles";
import { NavLink, useNavigate } from "react-router-dom";
import { useTranslation } from "react-i18next";
import { AppContext } from "../context/AppContext";
import { useThemeMode } from "../context/ThemeContext";
import { EMPTY_AUTH, getUserIdFromToken, isAdminToken } from "../helpers/authStorage";
import { subscribeUnreadMessagesChanged } from "../helpers/chatEvents";
import { normalizeLanguage, setAppLanguage, SupportedLanguage } from "../i18n";
import { AccountService } from "../services/AccountService";
import { RealtimeService } from "../services/RealtimeService";
import { TransportService } from "../services/TransportService";
import NotificationBell from "./notifications/NotificationBell";

const ResponsiveAppBar = () => {
  const { t, i18n } = useTranslation();
  const theme = useTheme();
  const { mode, toggleColorMode } = useThemeMode();
  const [drawerOpen, setDrawerOpen] = React.useState(false);
  const [anchorElUser, setAnchorElUser] = React.useState<null | HTMLElement>(null);
  const [unreadMessagesCount, setUnreadMessagesCount] = React.useState(0);
  const appState = useContext(AppContext);
  const navigate = useNavigate();

  const currentLang = normalizeLanguage(i18n.language);
  const isDark = mode === "dark";
  const isAdmin = isAdminToken(appState.auth.token);
  const authToken = appState.auth.token;
  const tokenRef = React.useRef(authToken);
  tokenRef.current = authToken;
  const hasToken = Boolean(authToken);
  const currentUserId = React.useMemo(() => getUserIdFromToken(authToken), [authToken]);

  const fetchUnreadMessagesCount = React.useCallback(async () => {
    const token = tokenRef.current;
    if (!hasToken || !token || getUserIdFromToken(token) !== currentUserId) {
      if (!hasToken || !token) {
        setUnreadMessagesCount(0);
      }
      return;
    }
    const res = await TransportService.getConversations(token, 1, 1);
    if (res.ok && res.data) {
      setUnreadMessagesCount(res.data.totalUnreadCount ?? 0);
    }
  }, [currentUserId, hasToken]);

  React.useEffect(() => {
    const token = tokenRef.current;
    if (!hasToken || !token) {
      setUnreadMessagesCount(0);
      return;
    }

    void fetchUnreadMessagesCount();

    const unsubNotifs = RealtimeService.subscribeNotifications(token, (notification) => {
      if (notification.type === "ChatMessageReceived") {
        void fetchUnreadMessagesCount();
      }
    });
    const unsubReconnect = RealtimeService.onReconnected(() => {
      void fetchUnreadMessagesCount();
    });
    const unsubLocalRead = subscribeUnreadMessagesChanged(() => {
      void fetchUnreadMessagesCount();
    });

    return () => {
      unsubNotifs();
      unsubReconnect();
      unsubLocalRead();
    };
  }, [currentUserId, fetchUnreadMessagesCount, hasToken]);

  const handleLanguageChange = (lang: SupportedLanguage) => {
    void setAppLanguage(lang);
  };

  const avatarText = () => {
    if (
      appState.auth.token &&
      appState.auth.firstname.length > 0 &&
      appState.auth.lastname.length > 0
    ) {
      return `${appState.auth.firstname[0].toUpperCase()}${appState.auth.lastname[0].toUpperCase()}`;
    }
    return "XX";
  };

  const toggleDrawer = (open: boolean) => (event: React.KeyboardEvent | React.MouseEvent) => {
    if (
      event.type === "keydown" &&
      ((event as React.KeyboardEvent).key === "Tab" ||
        (event as React.KeyboardEvent).key === "Shift")
    ) {
      return;
    }
    setDrawerOpen(open);
  };

  const handleOpenUserMenu = (event: React.MouseEvent<HTMLElement>) => {
    setAnchorElUser(event.currentTarget);
  };

  const handleCloseNavMenu = () => {
    setDrawerOpen(false);
  };

  const handleCloseUserMenu = () => {
    setAnchorElUser(null);
  };

  const handleLogOut = () => {
    const { refreshToken, token } = appState.auth;
    appState.setState(EMPTY_AUTH);
    navigate("/");
    if (refreshToken || token) {
      void AccountService.logout(refreshToken, token);
    }
  };

  const navLinkSx = {
    px: 1.5,
    py: 0.75,
    borderRadius: 2,
    color: "text.primary",
    fontWeight: 600,
    "&:hover": {
      bgcolor: alpha(theme.palette.primary.main, 0.08),
    },
    "&.active": {
      color: "primary.main",
      bgcolor: alpha(theme.palette.primary.main, isDark ? 0.16 : 0.1),
    },
  };

  const themeToggleLabel = isDark ? t("nav.switchToLightMode") : t("nav.switchToDarkMode");

  const languageOptions: ReadonlyArray<{
    code: SupportedLanguage;
    label: string;
    ariaLabel: string;
  }> = [
    { code: "et", label: "ET", ariaLabel: t("nav.switchToEstonian") },
    { code: "en", label: "EN", ariaLabel: t("nav.switchToEnglish") },
    { code: "uk", label: "UK", ariaLabel: t("nav.switchToUkrainian") },
    { code: "ru", label: "RU", ariaLabel: t("nav.switchToRussian") },
  ];

  const renderLanguageSwitcher = () => (
    <ButtonGroup
      size="small"
      variant="outlined"
      role="group"
      aria-label={t("nav.languageSwitcher")}
      sx={{
        "& .MuiButton-root": {
          minWidth: { xs: 28, sm: 34 },
          px: { xs: 0.5, sm: 0.9 },
          py: 0.35,
          fontSize: { xs: "0.7rem", sm: "0.8125rem" },
          borderColor: "divider",
        },
      }}
    >
      {languageOptions.map(({ code, label, ariaLabel }) => (
        <Button
          key={code}
          type="button"
          aria-label={ariaLabel}
          aria-pressed={currentLang === code}
          onClick={() => handleLanguageChange(code)}
          sx={{
            bgcolor:
              currentLang === code
                ? alpha(theme.palette.primary.main, isDark ? 0.22 : 0.12)
                : "transparent",
            color: currentLang === code ? "primary.main" : "text.secondary",
            fontWeight: currentLang === code ? 700 : 500,
          }}
        >
          {label}
        </Button>
      ))}
    </ButtonGroup>
  );

  return (
    <AppBar position="sticky" color="default">
      <Container maxWidth="xl">
        <Toolbar disableGutters sx={{ minHeight: { xs: 60, md: 68 }, gap: { xs: 0.5, sm: 1 } }}>
          {/* Mobile menu button */}
          <Box sx={{ display: { xs: "flex", md: "none" }, flexShrink: 0 }}>
            <IconButton
              size="medium"
              aria-label={t("nav.openNavMenu")}
              aria-controls="mobile-nav-drawer"
              aria-haspopup="true"
              aria-expanded={drawerOpen}
              onClick={toggleDrawer(true)}
              color="inherit"
            >
              <MenuIcon />
            </IconButton>
          </Box>

          {/* Brand */}
          <Box
            component={NavLink}
            to="/"
            sx={{
              display: "flex",
              alignItems: "center",
              gap: 1,
              textDecoration: "none",
              color: "text.primary",
              mr: { md: 3 },
              flexGrow: { xs: 1, md: 0 },
              minWidth: 0,
              overflow: "hidden",
            }}
          >
            <Box
              sx={{
                display: "inline-flex",
                alignItems: "center",
                justifyContent: "center",
                flexShrink: 0,
                width: 34,
                height: 34,
                borderRadius: 2,
                bgcolor: "primary.main",
                color: "primary.contrastText",
              }}
            >
              <DirectionsCarRoundedIcon fontSize="small" />
            </Box>
            <Typography
              variant="h6"
              noWrap
              component="span"
              fontWeight={800}
              sx={{ minWidth: 0, fontSize: { xs: "1rem", sm: "1.25rem" } }}
            >
              {t("common.brand")}
            </Typography>
          </Box>

          {/* Mobile drawer */}
          <Drawer
            id="mobile-nav-drawer"
            anchor="left"
            open={drawerOpen}
            onClose={toggleDrawer(false)}
          >
            <Box
              sx={{ width: 270, display: "flex", flexDirection: "column", height: "100%" }}
              role="presentation"
              onClick={toggleDrawer(false)}
              onKeyDown={toggleDrawer(false)}
            >
              <Stack direction="row" alignItems="center" spacing={1.25} sx={{ p: 2 }}>
                <Box
                  sx={{
                    display: "inline-flex",
                    alignItems: "center",
                    justifyContent: "center",
                    width: 32,
                    height: 32,
                    borderRadius: 2,
                    bgcolor: "primary.main",
                    color: "primary.contrastText",
                  }}
                >
                  <DirectionsCarRoundedIcon fontSize="small" />
                </Box>
                <Typography variant="h6" fontWeight={800} noWrap>
                  {t("common.brand")}
                </Typography>
              </Stack>
              <Divider />
              <List component="nav" aria-label={t("common.brand")}>
                <ListItem disablePadding>
                  <ListItemButton component={NavLink} to="/" end>
                    <ListItemText primary={t("nav.home")} />
                  </ListItemButton>
                </ListItem>
                <ListItem disablePadding>
                  <ListItemButton component={NavLink} to="/transportneeds">
                    <ListItemText primary={t("nav.needs")} />
                  </ListItemButton>
                </ListItem>
                <ListItem disablePadding>
                  <ListItemButton component={NavLink} to="/transportoffers">
                    <ListItemText primary={t("nav.offers")} />
                  </ListItemButton>
                </ListItem>
                {appState.auth.token !== null ? (
                  <>
                    <ListItem disablePadding>
                      <ListItemButton component={NavLink} to="/my-schedule">
                        <ListItemText primary={t("nav.mySchedule")} />
                      </ListItemButton>
                    </ListItem>
                    <ListItem disablePadding>
                      <ListItemButton
                        component={NavLink}
                        to="/messages"
                        aria-label={
                          unreadMessagesCount > 0
                            ? t("nav.messagesUnreadAria", { count: unreadMessagesCount })
                            : undefined
                        }
                      >
                        <ListItemText primary={t("nav.messages")} />
                        {unreadMessagesCount > 0 ? (
                          <Badge
                            badgeContent={unreadMessagesCount}
                            color="error"
                            max={99}
                            sx={{ "& .MuiBadge-badge": { position: "static", transform: "none" } }}
                          />
                        ) : null}
                      </ListItemButton>
                    </ListItem>
                    <ListItem disablePadding>
                      <ListItemButton component={NavLink} to="/my-ads">
                        <ListItemText primary={t("nav.myAds")} />
                      </ListItemButton>
                    </ListItem>
                  </>
                ) : null}
                {isAdmin ? (
                  <ListItem disablePadding>
                    <ListItemButton component={NavLink} to="/admin">
                      <ListItemText primary={t("nav.admin")} />
                    </ListItemButton>
                  </ListItem>
                ) : null}
                <ListItem disablePadding>
                  <ListItemButton component={NavLink} to="/faq">
                    <ListItemText primary={t("nav.faq")} />
                  </ListItemButton>
                </ListItem>
              </List>
              <Divider />
              {appState.auth.token === null ? (
                <Stack spacing={1.25} sx={{ p: 2 }}>
                  <Button
                    title={t("nav.login")}
                    variant="contained"
                    size="medium"
                    fullWidth
                    component={NavLink}
                    to="/identity/login"
                    onClick={handleCloseNavMenu}
                  >
                    {t("nav.login")}
                  </Button>
                  <Button
                    title={t("nav.register")}
                    variant="outlined"
                    size="medium"
                    fullWidth
                    component={NavLink}
                    to="/identity/register"
                    onClick={handleCloseNavMenu}
                  >
                    {t("nav.register")}
                  </Button>
                </Stack>
              ) : (
                <List>
                  <ListItem disablePadding>
                    <ListItemButton component={NavLink} to="/account/profile">
                      <ListItemText primary={t("nav.myProfile")} />
                    </ListItemButton>
                  </ListItem>
                  <ListItem sx={{ pt: 1 }}>
                    <Stack spacing={1} width="100%">
                      <Button
                        variant="contained"
                        size="small"
                        fullWidth
                        component={NavLink}
                        to="/transportneeds/create"
                        onClick={handleCloseNavMenu}
                      >
                        {t("ads.needsCta")}
                      </Button>
                      <Button
                        variant="outlined"
                        color="info"
                        size="small"
                        fullWidth
                        component={NavLink}
                        to="/transportoffers/create"
                        onClick={handleCloseNavMenu}
                      >
                        {t("ads.offersCta")}
                      </Button>
                      <Button
                        title={t("nav.logout")}
                        variant="text"
                        size="small"
                        fullWidth
                        onClick={handleLogOut}
                        color="error"
                      >
                        {t("nav.logout")}
                      </Button>
                    </Stack>
                  </ListItem>
                </List>
              )}
            </Box>
          </Drawer>

          {/* Desktop primary navigation */}
          <Stack
            component="nav"
            aria-label={t("common.brand")}
            direction="row"
            spacing={0.5}
            alignItems="center"
            sx={{ flexGrow: 1, display: { xs: "none", md: "flex" } }}
          >
            <Button component={NavLink} to="/" end onClick={handleCloseNavMenu} sx={navLinkSx}>
              {t("nav.home")}
            </Button>
            <Button
              component={NavLink}
              to="/transportneeds"
              onClick={handleCloseNavMenu}
              sx={navLinkSx}
            >
              {t("nav.needs")}
            </Button>
            <Button
              component={NavLink}
              to="/transportoffers"
              onClick={handleCloseNavMenu}
              sx={navLinkSx}
            >
              {t("nav.offers")}
            </Button>
            {appState.auth.token !== null ? (
              <>
                <Button
                  component={NavLink}
                  to="/my-schedule"
                  onClick={handleCloseNavMenu}
                  sx={navLinkSx}
                >
                  {t("nav.mySchedule")}
                </Button>
                <Button
                  component={NavLink}
                  to="/messages"
                  onClick={handleCloseNavMenu}
                  sx={navLinkSx}
                  aria-label={
                    unreadMessagesCount > 0
                      ? t("nav.messagesUnreadAria", { count: unreadMessagesCount })
                      : undefined
                  }
                >
                  <Badge
                    badgeContent={unreadMessagesCount}
                    color="error"
                    max={99}
                    sx={{ "& .MuiBadge-badge": { right: -6, top: 2 } }}
                  >
                    {t("nav.messages")}
                  </Badge>
                </Button>
              </>
            ) : null}
            {isAdmin ? (
              <Button component={NavLink} to="/admin" onClick={handleCloseNavMenu} sx={navLinkSx}>
                {t("nav.admin")}
              </Button>
            ) : null}
            <Button component={NavLink} to="/faq" onClick={handleCloseNavMenu} sx={navLinkSx}>
              {t("nav.faq")}
            </Button>
          </Stack>

          {/* Right-side controls: notifications, theme toggle, language switcher, auth/user menu */}
          <Stack
            direction="row"
            spacing={{ xs: 0.75, sm: 1 }}
            alignItems="center"
            sx={{ flexShrink: 0 }}
          >
            {appState.auth.token !== null ? <NotificationBell jwt={appState.auth.token} /> : null}
            <Tooltip title={themeToggleLabel}>
              <IconButton
                type="button"
                onClick={toggleColorMode}
                aria-label={themeToggleLabel}
                size="small"
                sx={{
                  border: 1,
                  borderColor: "divider",
                  borderRadius: 2,
                  color: "text.primary",
                }}
              >
                {isDark ? (
                  <LightModeRoundedIcon fontSize="small" />
                ) : (
                  <DarkModeRoundedIcon fontSize="small" />
                )}
              </IconButton>
            </Tooltip>

            {renderLanguageSwitcher()}

            <Box
              sx={{ display: { xs: "none", md: "flex" }, alignItems: "center", gap: 1, ml: 0.5 }}
            >
              {appState.auth.token !== null ? (
                <Tooltip title={t("nav.openSettings")}>
                  <IconButton
                    onClick={handleOpenUserMenu}
                    aria-label={t("nav.userMenu")}
                    aria-controls={anchorElUser ? "menu-appbar" : undefined}
                    aria-haspopup="true"
                    aria-expanded={Boolean(anchorElUser)}
                    sx={{
                      borderRadius: 2,
                      px: 1,
                      gap: 1,
                      "&:hover": {
                        bgcolor: alpha(theme.palette.primary.main, 0.08),
                      },
                    }}
                  >
                    <Typography variant="body2" fontWeight={600} color="text.primary">
                      {appState.auth.firstname}
                    </Typography>
                    <Avatar
                      sx={{
                        bgcolor: "primary.main",
                        color: "primary.contrastText",
                        width: 34,
                        height: 34,
                        fontSize: "0.875rem",
                        fontWeight: 700,
                      }}
                    >
                      {avatarText()}
                    </Avatar>
                  </IconButton>
                </Tooltip>
              ) : (
                <>
                  <Button
                    title={t("nav.login")}
                    variant="outlined"
                    size="small"
                    component={NavLink}
                    to="/identity/login"
                    onClick={handleCloseNavMenu}
                  >
                    {t("nav.login")}
                  </Button>
                  <Button
                    title={t("nav.register")}
                    variant="contained"
                    size="small"
                    component={NavLink}
                    to="/identity/register"
                    onClick={handleCloseNavMenu}
                  >
                    {t("nav.register")}
                  </Button>
                </>
              )}
              <Menu
                sx={{ mt: "45px" }}
                id="menu-appbar"
                anchorEl={anchorElUser}
                anchorOrigin={{
                  vertical: "top",
                  horizontal: "right",
                }}
                keepMounted
                transformOrigin={{
                  vertical: "top",
                  horizontal: "right",
                }}
                open={Boolean(anchorElUser)}
                onClose={handleCloseUserMenu}
              >
                <MenuItem
                  onClick={() => {
                    handleCloseUserMenu();
                    navigate("/my-ads");
                  }}
                >
                  <Typography textAlign="center">{t("nav.myAds")}</Typography>
                </MenuItem>
                <MenuItem
                  onClick={() => {
                    handleCloseUserMenu();
                    navigate("/account/profile");
                  }}
                >
                  <Typography textAlign="center">{t("nav.profile")}</Typography>
                </MenuItem>
                <MenuItem
                  onClick={() => {
                    handleCloseUserMenu();
                    handleLogOut();
                  }}
                >
                  <Typography textAlign="center" color="error">
                    {t("nav.logout")}
                  </Typography>
                </MenuItem>
              </Menu>
            </Box>
          </Stack>
        </Toolbar>
      </Container>
    </AppBar>
  );
};

export default ResponsiveAppBar;
