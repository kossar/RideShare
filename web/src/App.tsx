import React, { useCallback, useMemo, useState } from "react";
import { initialAppState, AppContextProvider } from "./context/AppContext";
import { IAuth } from "./types/IAuth";
import { Route, Routes } from "react-router-dom";
import HomeIndex from "./containers/home/HomeIndex";
import Login from "./containers/identity/Login";
import Page404 from "./containers/Page404";
import Register from "./containers/identity/Register";
import ResponsiveAppBar from "./components/ResponsiveAppBar";
import Footer from "./components/Footer";
import { createTheme, ThemeProvider } from "@mui/material/styles";
import { teal } from "@mui/material/colors";
import { CssBaseline } from "@mui/material";
import TransportNeedsIndex from "./containers/transport-needs/TransportNeedsIndex";
import TransportOffersIndex from "./containers/transport-offers/TransportOffersIndex";
import TransportOfferCreateEdit from "./containers/transport-offers/TransportOffferCreateEdit";
import TransportNeedCreateEdit from "./containers/transport-needs/TransportNeedCreateEdit";

const theme = createTheme({
  palette: {
    primary: {
      main: teal[700],
    },
    background: {
      default: "#F2F2F2",
    },
  },
});

function App() {
  const [auth, setAuth] = useState<IAuth>(initialAppState.auth);

  const setState = useCallback((nextAuth: IAuth): void => {
    setAuth(nextAuth);
  }, []);

  const appState = useMemo(() => ({ auth, setState }), [auth, setState]);

  return (
    <AppContextProvider value={appState}>
      <ThemeProvider theme={theme}>
        <CssBaseline />
        <ResponsiveAppBar />
        <main role="main" className="pb-3" style={{ minHeight: "90%" }}>
          <Routes>
            <Route path="/" element={<HomeIndex />} />
            <Route path="/identity/login" element={<Login />} />
            <Route path="/identity/register" element={<Register />} />

            <Route path="/transportneeds/create" element={<TransportNeedCreateEdit />} />
            <Route path="/transportneeds" element={<TransportNeedsIndex />} />

            <Route path="/transportoffers/create" element={<TransportOfferCreateEdit />} />
            <Route path="/transportoffers" element={<TransportOffersIndex />} />

            <Route path="*" element={<Page404 />} />
          </Routes>
        </main>
        <Footer />
      </ThemeProvider>
    </AppContextProvider>
  );
}

export default App;
