import * as React from "react";
import { useContext } from "react";
import AppBar from "@mui/material/AppBar";
import Box from "@mui/material/Box";
import Toolbar from "@mui/material/Toolbar";
import IconButton from "@mui/material/IconButton";
import Typography from "@mui/material/Typography";
import Menu from "@mui/material/Menu";
import MenuIcon from "@mui/icons-material/Menu";
import Container from "@mui/material/Container";
import Avatar from "@mui/material/Avatar";
import Button from "@mui/material/Button";
import Tooltip from "@mui/material/Tooltip";
import MenuItem from "@mui/material/MenuItem";
import Drawer from "@mui/material/Drawer";
import { ButtonGroup, Divider, List, ListItem, ListItemText } from "@mui/material";
import { NavLink, useNavigate } from "react-router-dom";
import { teal } from "@mui/material/colors";
import { useTranslation } from "react-i18next";
import { AppContext } from "../context/AppContext";
import { normalizeLanguage, setAppLanguage, SupportedLanguage } from "../i18n";

const ResponsiveAppBar = () => {
  const { t, i18n } = useTranslation();
  const [isOpen, setState] = React.useState(false);
  const appState = useContext(AppContext);
  const currentLang = normalizeLanguage(i18n.language);

  const handleLanguageChange = (lang: SupportedLanguage) => {
    void setAppLanguage(lang);
  };

  const avatarText = () => {
    if (
      appState.auth.token &&
      appState.auth.firstname.length > 0 &&
      appState.auth.lastname.length > 0
    ) {
      const firstLetter = appState.auth.firstname.toUpperCase()[0];
      const lastLetter = appState.auth.lastname.toUpperCase()[0];
      return `${firstLetter}${lastLetter}`;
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

    setState(open);
  };

  const [anchorElUser, setAnchorElUser] = React.useState<null | HTMLElement>(null);

  const handleOpenUserMenu = (event: React.MouseEvent<HTMLElement>) => {
    setAnchorElUser(event.currentTarget);
  };

  const handleCloseNavMenu = () => {
    setState(false);
  };

  const handleCloseUserMenu = () => {
    setAnchorElUser(null);
  };
  const navigate = useNavigate();

  const handleLogOut = () => {
    appState.setState({ firstname: "", lastname: "", token: null });
    navigate("/");
  };

  const renderLanguageSwitcher = () => (
    <ButtonGroup
      size="small"
      variant="outlined"
      role="group"
      aria-label={t("nav.languageSwitcher")}
      sx={{
        ml: 1,
        "& .MuiButton-root": {
          minWidth: 36,
          px: 1,
          py: 0.25,
          color: "white",
          borderColor: "rgba(255, 255, 255, 0.5)",
          fontWeight: 500,
        },
        "& .MuiButton-root:hover": {
          borderColor: "white",
          bgcolor: "rgba(255, 255, 255, 0.12)",
        },
      }}
    >
      <Button
        type="button"
        aria-label={t("nav.switchToEstonian")}
        aria-pressed={currentLang === "et"}
        onClick={() => handleLanguageChange("et")}
        sx={{
          bgcolor: currentLang === "et" ? "rgba(255, 255, 255, 0.25)" : "transparent",
          fontWeight: currentLang === "et" ? 700 : 400,
        }}
      >
        ET
      </Button>
      <Button
        type="button"
        aria-label={t("nav.switchToEnglish")}
        aria-pressed={currentLang === "en"}
        onClick={() => handleLanguageChange("en")}
        sx={{
          bgcolor: currentLang === "en" ? "rgba(255, 255, 255, 0.25)" : "transparent",
          fontWeight: currentLang === "en" ? 700 : 400,
        }}
      >
        EN
      </Button>
    </ButtonGroup>
  );

  return (
    <AppBar position="static">
      <Container maxWidth="xl">
        <Toolbar disableGutters>
          <Box sx={{ flexGrow: 1, display: { xs: "none", md: "flex" } }}>
            <Typography
              variant="h6"
              noWrap
              component="div"
              sx={{ mr: 2, display: { xs: "none", md: "flex" } }}
            >
              {t("common.brand")}
            </Typography>
          </Box>

          <Drawer anchor={"left"} open={isOpen} onClose={toggleDrawer(false)}>
            <Box
              sx={{ width: 250 }}
              role="presentation"
              onClick={toggleDrawer(false)}
              onKeyDown={toggleDrawer(false)}
            >
              <List>
                <ListItem button>
                  <Typography textAlign="center" variant="h6" noWrap>
                    {t("common.brand")}
                  </Typography>
                </ListItem>
              </List>
              <Divider />
              <List role={"navigation"}>
                <ListItem button component={NavLink} to={"/"}>
                  <ListItemText primary={t("nav.home")} />
                </ListItem>
                <ListItem button component={NavLink} to={"/transportneeds"}>
                  <ListItemText primary={t("nav.needs")} />
                </ListItem>
                <ListItem button component={NavLink} to={"/transportoffers"}>
                  <ListItemText primary={t("nav.offers")} />
                </ListItem>
                {appState.auth.token !== null ? (
                  <ListItem button component={NavLink} to={"/my-schedule"}>
                    <ListItemText primary={t("nav.mySchedule")} />
                  </ListItem>
                ) : null}
                <ListItem button component={NavLink} to={"/faq"}>
                  <ListItemText primary={t("nav.faq")} />
                </ListItem>
              </List>
              <Divider />
              {appState.auth.token === null ? (
                <List>
                  <ListItem button={false}>
                    <Button
                      title={t("nav.login")}
                      variant="contained"
                      size="small"
                      component={NavLink}
                      to="/identity/login"
                      onClick={handleCloseNavMenu}
                      sx={{
                        bgcolor: teal[700],
                      }}
                    >
                      {t("nav.login")}
                    </Button>
                  </ListItem>
                  <ListItem button={false}>
                    <Button
                      title={t("nav.register")}
                      variant="contained"
                      size="small"
                      component={NavLink}
                      to="/identity/register"
                      onClick={handleCloseNavMenu}
                      sx={{
                        bgcolor: teal[700],
                      }}
                    >
                      {t("nav.register")}
                    </Button>
                  </ListItem>
                </List>
              ) : (
                <List>
                  <ListItem button component={NavLink} to={"/account/profile"}>
                    <ListItemText primary={t("nav.myProfile")} />
                  </ListItem>
                  <ListItem>
                    <Button
                      title={t("nav.addAd")}
                      variant="contained"
                      size="small"
                      component={NavLink}
                      to="/add"
                      onClick={handleCloseNavMenu}
                      sx={{
                        bgcolor: teal[700],
                      }}
                    >
                      {t("nav.addAd")}
                    </Button>
                  </ListItem>
                  <ListItem>
                    <Button
                      title={t("nav.logout")}
                      variant="text"
                      size="small"
                      onClick={handleLogOut}
                      color="error"
                    >
                      {t("nav.logout")}
                    </Button>
                  </ListItem>
                </List>
              )}
            </Box>
          </Drawer>
          <Box sx={{ flexGrow: 1, display: { xs: "flex", md: "none" } }}>
            <IconButton
              size="large"
              aria-label={t("nav.openNavMenu")}
              aria-controls="menu-appbar"
              aria-haspopup="true"
              onClick={toggleDrawer(true)}
              color="inherit"
            >
              <MenuIcon />
            </IconButton>
          </Box>

          <Typography
            variant="h6"
            noWrap
            component="div"
            sx={{ flexGrow: 1, display: { xs: "flex", md: "none" } }}
          >
            {t("common.brand")}
          </Typography>

          <Box sx={{ flexGrow: 2, display: { xs: "none", md: "flex" } }}>
            <Button
              key={"Avaleht"}
              component={NavLink}
              to="/"
              onClick={handleCloseNavMenu}
              sx={{ my: 2, color: "white", display: "block" }}
            >
              {t("nav.home")}
            </Button>
            <Button
              key={"Soovid"}
              component={NavLink}
              to="/transportneeds"
              onClick={handleCloseNavMenu}
              sx={{ my: 2, color: "white", display: "block" }}
            >
              {t("nav.needs")}
            </Button>
            <Button
              key={"Pakkumised"}
              component={NavLink}
              to="/transportoffers"
              onClick={handleCloseNavMenu}
              sx={{ my: 2, color: "white", display: "block" }}
            >
              {t("nav.offers")}
            </Button>
            {appState.auth.token !== null ? (
              <Button
                key={"MinuPlaan"}
                component={NavLink}
                to="/my-schedule"
                onClick={handleCloseNavMenu}
                sx={{ my: 2, color: "white", display: "block" }}
              >
                {t("nav.mySchedule")}
              </Button>
            ) : null}
          </Box>

          <Box sx={{ flexGrow: 1, display: { xs: "none", md: "flex" }, alignItems: "center" }}>
            <Button
              key={"KKK"}
              component={NavLink}
              to="/faq"
              onClick={handleCloseNavMenu}
              sx={{ my: 2, color: "white", display: "block" }}
            >
              {t("nav.faq")}
            </Button>
            {appState.auth.token !== null ? (
              <Tooltip title={t("nav.openSettings")}>
                <IconButton onClick={handleOpenUserMenu} aria-label={t("nav.userMenu")}>
                  <Typography
                    variant="button"
                    display="block"
                    gutterBottom
                    sx={{ my: 2, mr: 2, color: "white", display: "block" }}
                  >
                    {appState.auth.firstname}
                  </Typography>
                  <Avatar
                    sx={{
                      my: 1,
                      bgcolor: teal[700],
                      border: "1px solid #ffffff",
                      width: 35,
                      height: 35,
                    }}
                  >
                    {avatarText()}
                  </Avatar>
                </IconButton>
              </Tooltip>
            ) : (
              <Box sx={{ flexGrow: 2, display: { xs: "none", md: "flex" }, alignItems: "center" }}>
                <Button
                  title={t("nav.login")}
                  variant="contained"
                  size="small"
                  component={NavLink}
                  to="/identity/login"
                  onClick={handleCloseNavMenu}
                  sx={{
                    bgcolor: teal[700],
                    border: 1,
                    my: 2,
                    padding: "6px 16px",
                    color: "white",
                    display: "block",
                  }}
                >
                  {t("nav.login")}
                </Button>
                <Typography
                  variant="subtitle1"
                  gutterBottom
                  component="p"
                  color="white"
                  mx={2}
                  my={"auto"}
                >
                  {t("common.or")}
                </Typography>
                <Button
                  title={t("nav.register")}
                  variant="contained"
                  size="small"
                  component={NavLink}
                  to="/identity/register"
                  onClick={handleCloseNavMenu}
                  sx={{
                    bgcolor: teal[700],
                    border: 1,
                    my: 2,
                    padding: "6px 16px",
                    color: "white",
                    display: "block",
                  }}
                >
                  {t("nav.register")}
                </Button>
              </Box>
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
                <Typography textAlign="center">{t("nav.logout")}</Typography>
              </MenuItem>
            </Menu>
          </Box>

          <Box sx={{ display: "flex", alignItems: "center" }}>{renderLanguageSwitcher()}</Box>
        </Toolbar>
      </Container>
    </AppBar>
  );
};
export default ResponsiveAppBar;
