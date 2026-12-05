import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { Route, Routes } from "react-router-dom";
import { AppContextProvider } from "./context/AppContext";
import { AppThemeProvider } from "./context/ThemeContext";
import { IAuth } from "./types/IAuth";
import HomeIndex from "./containers/home/HomeIndex";
import Login from "./containers/identity/Login";
import Page404 from "./containers/Page404";
import Profile from "./containers/identity/Profile";
import Register from "./containers/identity/Register";
import ResponsiveAppBar from "./components/ResponsiveAppBar";
import Footer from "./components/Footer";
import ProtectedRoute from "./components/ProtectedRoute";
import TransportNeedsIndex from "./containers/transport-needs/TransportNeedsIndex";
import TransportOffersIndex from "./containers/transport-offers/TransportOffersIndex";
import TransportOfferCreateEdit from "./containers/transport-offers/TransportOfferCreateEdit";
import TransportNeedCreateEdit from "./containers/transport-needs/TransportNeedCreateEdit";
import AdDetail from "./containers/ads/AdDetail";
import FaqIndex from "./containers/faq/FaqIndex";
import MySchedule from "./containers/schedule/MySchedule";
import AdminDashboard from "./containers/admin/AdminDashboard";
import { EMPTY_AUTH, loadAuthState, saveAuthState } from "./helpers/authStorage";
import { BaseService } from "./services/BaseService";

function App() {
  const { t } = useTranslation();
  const [auth, setAuth] = useState<IAuth>(() => loadAuthState());

  const setState = useCallback((nextAuth: IAuth): void => {
    setAuth(nextAuth);
    saveAuthState(nextAuth);
  }, []);

  useEffect(() => {
    BaseService.setUnauthorizedHandler(() => {
      setAuth(EMPTY_AUTH);
      saveAuthState(EMPTY_AUTH);
    });
    return () => BaseService.setUnauthorizedHandler(undefined);
  }, []);

  const appState = useMemo(() => ({ auth, setState }), [auth, setState]);

  return (
    <AppContextProvider value={appState}>
      <AppThemeProvider>
        <a href="#main-content" className="skip-link">
          {t("nav.skipToContent")}
        </a>
        <ResponsiveAppBar />
        <main id="main-content" tabIndex={-1} role="main">
          <Routes>
            <Route path="/" element={<HomeIndex />} />
            <Route path="/faq" element={<FaqIndex />} />
            <Route path="/identity/login" element={<Login />} />
            <Route path="/identity/register" element={<Register />} />
            <Route
              path="/account/profile"
              element={
                <ProtectedRoute>
                  <Profile />
                </ProtectedRoute>
              }
            />
            <Route
              path="/my-schedule"
              element={
                <ProtectedRoute>
                  <MySchedule />
                </ProtectedRoute>
              }
            />
            <Route
              path="/admin"
              element={
                <ProtectedRoute>
                  <AdminDashboard />
                </ProtectedRoute>
              }
            />

            <Route
              path="/transportneeds/create"
              element={
                <ProtectedRoute>
                  <TransportNeedCreateEdit />
                </ProtectedRoute>
              }
            />
            <Route
              path="/transportneeds/:id"
              element={
                <ProtectedRoute>
                  <AdDetail type="need" />
                </ProtectedRoute>
              }
            />
            <Route path="/transportneeds" element={<TransportNeedsIndex />} />

            <Route
              path="/transportoffers/create"
              element={
                <ProtectedRoute>
                  <TransportOfferCreateEdit />
                </ProtectedRoute>
              }
            />
            <Route
              path="/transportoffers/:id"
              element={
                <ProtectedRoute>
                  <AdDetail type="offer" />
                </ProtectedRoute>
              }
            />
            <Route path="/transportoffers" element={<TransportOffersIndex />} />

            <Route path="*" element={<Page404 />} />
          </Routes>
        </main>
        <Footer />
      </AppThemeProvider>
    </AppContextProvider>
  );
}

export default App;
