import * as React from "react";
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
import { List, ListItem, ListItemText, Divider } from "@mui/material";
import { NavLink, useNavigate } from "react-router-dom";
import { teal } from "@mui/material/colors";
import { AppContext } from "../context/AppContext";
import { useContext } from "react";

const ResponsiveAppBar = () => {
  const [isOpen, setState] = React.useState(false);
  const appState = useContext(AppContext);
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
              Tahan Küüti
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
                  {/* <ListItemText primary={"RideShare"} /> */}
                  <Typography textAlign="center" variant="h6" noWrap>
                    Tahan Küüti
                  </Typography>
                </ListItem>
              </List>
              <Divider />
              <List role={"navigation"}>
                <ListItem button component={NavLink} to={"/"}>
                  <ListItemText primary="Avaleht" />
                </ListItem>
                <ListItem button component={NavLink} to={"/transportneeds"}>
                  <ListItemText primary="Soovid" />
                </ListItem>
                <ListItem button component={NavLink} to={"/transportoffers"}>
                  <ListItemText primary="Pakkumised" />
                </ListItem>
                {appState.auth.token !== null ? (
                  <ListItem button component={NavLink} to={"/my-schedule"}>
                    <ListItemText primary="Minu plaan" />
                  </ListItem>
                ) : null}
                <ListItem button component={NavLink} to={"/faq"}>
                  <ListItemText primary="KKK" />
                </ListItem>
              </List>
              <Divider />
              {appState.auth.token === null ? (
                <List>
                  <ListItem button={false}>
                    <Button
                      title="Logi sisse"
                      variant="contained"
                      size="small"
                      component={NavLink}
                      to="/identity/login"
                      onClick={handleCloseNavMenu}
                      sx={{
                        bgcolor: teal[700],
                      }}
                    >
                      Logi sisse
                    </Button>
                  </ListItem>
                  <ListItem button={false}>
                    <Button
                      title="Logi sisse"
                      variant="contained"
                      size="small"
                      component={NavLink}
                      to="/identity/register"
                      onClick={handleCloseNavMenu}
                      sx={{
                        bgcolor: teal[700],
                      }}
                    >
                      Registreeru
                    </Button>
                  </ListItem>
                </List>
              ) : (
                <List>
                  <ListItem button component={NavLink} to={"/account/profile"}>
                    <ListItemText primary="Minu profiil" />
                  </ListItem>
                  <ListItem>
                    <Button
                      title="Lisa kuulutus"
                      variant="contained"
                      size="small"
                      component={NavLink}
                      to="/add"
                      onClick={handleCloseNavMenu}
                      sx={{
                        bgcolor: teal[700],
                      }}
                    >
                      Lisa kuulutus
                    </Button>
                  </ListItem>
                  <ListItem>
                    <Button
                      title="Logi välja"
                      variant="text"
                      size="small"
                      onClick={handleLogOut}
                      color="error"
                    >
                      Logi välja
                    </Button>
                  </ListItem>
                </List>
              )}
            </Box>
          </Drawer>
          <Box sx={{ flexGrow: 1, display: { xs: "flex", md: "none" } }}>
            <IconButton
              size="large"
              aria-label="Open navigation menu"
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
            Tahan Küüti
          </Typography>

          <Box sx={{ flexGrow: 2, display: { xs: "none", md: "flex" } }}>
            <Button
              key={"Avaleht"}
              component={NavLink}
              to="/"
              onClick={handleCloseNavMenu}
              sx={{ my: 2, color: "white", display: "block" }}
            >
              Avaleht
            </Button>
            <Button
              key={"Soovid"}
              component={NavLink}
              to="/transportneeds"
              onClick={handleCloseNavMenu}
              sx={{ my: 2, color: "white", display: "block" }}
            >
              Soovid
            </Button>
            <Button
              key={"Pakkumised"}
              component={NavLink}
              to="/transportoffers"
              onClick={handleCloseNavMenu}
              sx={{ my: 2, color: "white", display: "block" }}
            >
              Pakkumised
            </Button>
            {appState.auth.token !== null ? (
              <Button
                key={"MinuPlaan"}
                component={NavLink}
                to="/my-schedule"
                onClick={handleCloseNavMenu}
                sx={{ my: 2, color: "white", display: "block" }}
              >
                Minu plaan
              </Button>
            ) : null}
          </Box>

          <Box sx={{ flexGrow: 1, display: { xs: "none", md: "flex" } }}>
            <Button
              key={"KKK"}
              component={NavLink}
              to="/faq"
              onClick={handleCloseNavMenu}
              sx={{ my: 2, color: "white", display: "block" }}
            >
              KKK
            </Button>
            {appState.auth.token !== null ? (
              <Tooltip title="Ava seaded">
                <IconButton onClick={handleOpenUserMenu} aria-label="Kasutaja menüü">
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
              <Box sx={{ flexGrow: 2, display: { xs: "none", md: "flex" } }}>
                <Button
                  title="Logi sisse"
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
                  Logi sisse
                </Button>
                <Typography
                  variant="subtitle1"
                  gutterBottom
                  component="p"
                  color="white"
                  mx={2}
                  my={"auto"}
                >
                  või
                </Typography>
                <Button
                  title="Registreeru"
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
                  Registreeru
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
                <Typography textAlign="center">Profiil</Typography>
              </MenuItem>
              <MenuItem
                onClick={() => {
                  handleCloseUserMenu();
                  handleLogOut();
                }}
              >
                <Typography textAlign="center">Logi välja</Typography>
              </MenuItem>
            </Menu>
          </Box>
        </Toolbar>
      </Container>
    </AppBar>
  );
};
export default ResponsiveAppBar;
