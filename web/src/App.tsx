import { Box, CircularProgress } from "@mui/material";
import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Route, Routes } from "react-router-dom";
import { AppContextProvider } from "./context/AppContext";
import { SnackbarProvider } from "./context/SnackbarContext";
import { AppThemeProvider } from "./context/ThemeContext";
import { IAuth } from "./types/IAuth";
import ResponsiveAppBar from "./components/ResponsiveAppBar";
import ErrorBoundary from "./components/ErrorBoundary";
import Footer from "./components/Footer";
import ProtectedRoute from "./components/ProtectedRoute";
import ServerStatusBanner from "./components/ServerStatusBanner";
import { EMPTY_AUTH, loadAuthState, saveAuthState } from "./helpers/authStorage";
import { AccountService } from "./services/AccountService";
import { BaseService, isTerminalRefreshFailure } from "./services/BaseService";

const HomeIndex = lazy(() => import("./containers/home/HomeIndex"));
const Login = lazy(() => import("./containers/identity/Login"));
const Register = lazy(() => import("./containers/identity/Register"));
const ForgotPassword = lazy(() => import("./containers/identity/ForgotPassword"));
const ResetPassword = lazy(() => import("./containers/identity/ResetPassword"));
const ConfirmEmail = lazy(() => import("./containers/identity/ConfirmEmail"));
const Profile = lazy(() => import("./containers/identity/Profile"));
const Page404 = lazy(() => import("./containers/Page404"));
const TransportNeedsIndex = lazy(() => import("./containers/transport-needs/TransportNeedsIndex"));
const TransportOffersIndex = lazy(
  () => import("./containers/transport-offers/TransportOffersIndex")
);
const TransportOfferCreateEdit = lazy(
  () => import("./containers/transport-offers/TransportOfferCreateEdit")
);
const TransportNeedCreateEdit = lazy(
  () => import("./containers/transport-needs/TransportNeedCreateEdit")
);
const AdDetail = lazy(() => import("./containers/ads/AdDetail"));
const MyAds = lazy(() => import("./containers/ads/MyAds"));
const FaqIndex = lazy(() => import("./containers/faq/FaqIndex"));
const PrivacyPolicy = lazy(() => import("./containers/legal/PrivacyPolicy"));
const TermsOfUse = lazy(() => import("./containers/legal/TermsOfUse"));
const MySchedule = lazy(() => import("./containers/schedule/MySchedule"));
const MessagesIndex = lazy(() => import("./containers/messages/MessagesIndex"));
const AdminDashboard = lazy(() => import("./containers/admin/AdminDashboard"));
const PublicProfile = lazy(() => import("./containers/users/PublicProfile"));
const PublicTripShare = lazy(() => import("./containers/trips/PublicTripShare"));

function App() {
  const { t } = useTranslation();
  const [auth, setAuth] = useState<IAuth>(() => loadAuthState());
  const authRef = useRef(auth);
  authRef.current = auth;
  const [serverUnreachable, setServerUnreachable] = useState(false);
  const [connectivityRetryTick, setConnectivityRetryTick] = useState(0);

  const setState = useCallback((nextAuth: IAuth, rememberMe?: boolean): void => {
    authRef.current = nextAuth;
    setAuth(nextAuth);
    saveAuthState(nextAuth, rememberMe);
  }, []);

  const getAuth = useCallback((): IAuth => authRef.current, []);

  useEffect(() => {
    BaseService.setUnauthorizedHandler(() => {
      authRef.current = EMPTY_AUTH;
      setAuth(EMPTY_AUTH);
      saveAuthState(EMPTY_AUTH);
    });
    BaseService.setTokenRefreshHandler(async () => {
      const currentAuth = authRef.current;
      if (!currentAuth.token || !currentAuth.refreshToken) {
        return { status: "rejected" };
      }
      const result = await AccountService.refreshToken(currentAuth.refreshToken);
      const latestAuth = authRef.current;
      if (!latestAuth.token || latestAuth.refreshToken !== currentAuth.refreshToken) {
        return { status: "aborted" };
      }
      if (result.ok && result.data?.token) {
        const nextAuth: IAuth = {
          token: result.data.token,
          refreshToken: result.data.refreshToken ?? currentAuth.refreshToken,
          firstname: result.data.firstName ?? currentAuth.firstname,
          lastname: result.data.lastName ?? currentAuth.lastname,
        };
        setState(nextAuth);
        return { status: "refreshed", token: result.data.token };
      }
      if (isTerminalRefreshFailure(result.statusCode)) {
        return { status: "rejected" };
      }
      return { status: "transient_error" };
    });
    BaseService.setConnectivityHandler((unreachable) => {
      setServerUnreachable(unreachable);
    });
    return () => {
      BaseService.setUnauthorizedHandler(undefined);
      BaseService.setTokenRefreshHandler(undefined);
      BaseService.setConnectivityHandler(undefined);
    };
  }, [setState]);

  const appState = useMemo(
    () => ({ auth, setState, getAuth, serverUnreachable, connectivityRetryTick }),
    [auth, setState, getAuth, serverUnreachable, connectivityRetryTick]
  );

  return (
    <AppContextProvider value={appState}>
      <AppThemeProvider>
        <SnackbarProvider>
          <a href="#main-content" className="skip-link">
            {t("nav.skipToContent")}
          </a>
          <ResponsiveAppBar />
          <ServerStatusBanner
            visible={serverUnreachable}
            onRetry={() => setConnectivityRetryTick((n) => n + 1)}
          />
          <main id="main-content" tabIndex={-1} role="main">
            <ErrorBoundary>
              <Suspense
                fallback={
                  <Box sx={{ display: "flex", justifyContent: "center", py: 8 }}>
                    <CircularProgress />
                  </Box>
                }
              >
                <Routes>
                  <Route path="/" element={<HomeIndex />} />
                  <Route path="/faq" element={<FaqIndex />} />
                  <Route path="/privacy" element={<PrivacyPolicy />} />
                  <Route path="/terms" element={<TermsOfUse />} />
                  <Route path="/identity/login" element={<Login />} />
                  <Route path="/identity/register" element={<Register />} />
                  <Route path="/identity/forgot-password" element={<ForgotPassword />} />
                  <Route path="/identity/reset-password" element={<ResetPassword />} />
                  <Route path="/identity/confirm-email" element={<ConfirmEmail />} />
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
                    path="/messages"
                    element={
                      <ProtectedRoute>
                        <MessagesIndex />
                      </ProtectedRoute>
                    }
                  />
                  <Route
                    path="/my-ads"
                    element={
                      <ProtectedRoute>
                        <MyAds />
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
                  <Route path="/users/:id" element={<PublicProfile />} />

                  <Route
                    path="/transportneeds/create"
                    element={
                      <ProtectedRoute>
                        <TransportNeedCreateEdit />
                      </ProtectedRoute>
                    }
                  />
                  <Route path="/transportneeds/:id" element={<AdDetail type="need" />} />
                  <Route path="/transportneeds" element={<TransportNeedsIndex />} />

                  <Route
                    path="/transportoffers/create"
                    element={
                      <ProtectedRoute>
                        <TransportOfferCreateEdit />
                      </ProtectedRoute>
                    }
                  />
                  <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
                  <Route path="/transportoffers" element={<TransportOffersIndex />} />

                  <Route path="/trip/:token" element={<PublicTripShare />} />

                  <Route path="*" element={<Page404 />} />
                </Routes>
              </Suspense>
            </ErrorBoundary>
          </main>
          <Footer />
        </SnackbarProvider>
      </AppThemeProvider>
    </AppContextProvider>
  );
}

export default App;
