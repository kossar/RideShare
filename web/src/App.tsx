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
import {
  BaseService,
  isTerminalRefreshFailure,
  type TokenRefreshHandler,
  type TokenRefreshResult,
} from "./services/BaseService";
import { RealtimeService } from "./services/RealtimeService";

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
  const refreshedSessionTokensRef = useRef<Set<string>>(new Set());
  const [serverUnreachable, setServerUnreachable] = useState(false);
  const [connectivityRetryTick, setConnectivityRetryTick] = useState(0);

  const setState = useCallback((nextAuth: IAuth, rememberMe?: boolean): void => {
    refreshedSessionTokensRef.current.clear();
    authRef.current = nextAuth;
    setAuth(nextAuth);
    saveAuthState(nextAuth, rememberMe);
  }, []);

  const getAuth = useCallback((): IAuth => authRef.current, []);

  useEffect(() => {
    const handleUnauthorized = (failedToken?: string) => {
      if (failedToken) {
        const currentToken = authRef.current.token;
        if (!currentToken || currentToken !== failedToken) {
          return;
        }
      }
      refreshedSessionTokensRef.current.clear();
      authRef.current = EMPTY_AUTH;
      setAuth(EMPTY_AUTH);
      saveAuthState(EMPTY_AUTH);
    };

    let inFlightRefresh: Promise<TokenRefreshResult> | null = null;
    let inFlightRefreshToken: string | undefined;

    const handleTokenRefresh: TokenRefreshHandler = async (failedToken?: string) => {
      const currentAuth = authRef.current;
      if (failedToken) {
        if (!currentAuth.token) {
          return { status: "aborted" };
        }
        if (currentAuth.token !== failedToken) {
          if (refreshedSessionTokensRef.current.has(failedToken)) {
            return { status: "refreshed", token: currentAuth.token };
          }
          return { status: "aborted" };
        }
      }
      if (!currentAuth.token || !currentAuth.refreshToken) {
        return { status: "rejected" };
      }
      if (inFlightRefresh && inFlightRefreshToken === currentAuth.refreshToken) {
        return inFlightRefresh;
      }

      const tokenForFlight = currentAuth.token;
      const refreshTokenForFlight = currentAuth.refreshToken;
      const refreshWork = (async (): Promise<TokenRefreshResult> => {
        try {
          const result = await AccountService.refreshToken(refreshTokenForFlight);
          const latestAuth = authRef.current;
          if (
            !latestAuth.token ||
            latestAuth.token !== tokenForFlight ||
            latestAuth.refreshToken !== refreshTokenForFlight
          ) {
            return { status: "aborted" };
          }
          if (result.ok && result.data?.token) {
            const nextAuth: IAuth = {
              token: result.data.token,
              refreshToken: result.data.refreshToken ?? refreshTokenForFlight,
              firstname: result.data.firstName ?? currentAuth.firstname,
              lastname: result.data.lastName ?? currentAuth.lastname,
            };
            if (refreshedSessionTokensRef.current.size >= 10) {
              const oldest = refreshedSessionTokensRef.current.values().next().value;
              if (oldest !== undefined) {
                refreshedSessionTokensRef.current.delete(oldest);
              }
            }
            refreshedSessionTokensRef.current.add(tokenForFlight);
            authRef.current = nextAuth;
            setAuth(nextAuth);
            saveAuthState(nextAuth);
            return { status: "refreshed", token: result.data.token };
          }
          if (isTerminalRefreshFailure(result.statusCode)) {
            return { status: "rejected" };
          }
          return { status: "transient_error" };
        } catch {
          return { status: "transient_error" };
        }
      })().finally(() => {
        if (inFlightRefresh === refreshWork) {
          inFlightRefresh = null;
          inFlightRefreshToken = undefined;
        }
      });

      inFlightRefresh = refreshWork;
      inFlightRefreshToken = refreshTokenForFlight;
      return refreshWork;
    };

    BaseService.setUnauthorizedHandler(handleUnauthorized);
    BaseService.setTokenRefreshHandler(handleTokenRefresh);
    BaseService.setConnectivityHandler((unreachable) => {
      setServerUnreachable(unreachable);
    });
    RealtimeService.setUnauthorizedHandler(handleUnauthorized);
    RealtimeService.setTokenRefreshHandler(handleTokenRefresh);
    return () => {
      inFlightRefresh = null;
      inFlightRefreshToken = undefined;
      BaseService.setUnauthorizedHandler(undefined);
      BaseService.setTokenRefreshHandler(undefined);
      BaseService.setConnectivityHandler(undefined);
      RealtimeService.setUnauthorizedHandler(undefined);
      RealtimeService.setTokenRefreshHandler(undefined);
    };
  }, []);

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
