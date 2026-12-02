import { render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { AppContextProvider } from "../context/AppContext";
import ProtectedRoute from "./ProtectedRoute";

describe("ProtectedRoute", () => {
  it("redirects unauthenticated users to /identity/login", () => {
    render(
      <AppContextProvider
        value={{ auth: { token: null, firstname: "", lastname: "" }, setState: () => {} }}
      >
        <MemoryRouter initialEntries={["/protected"]}>
          <Routes>
            <Route path="/identity/login" element={<div>Login Page</div>} />
            <Route
              path="/protected"
              element={
                <ProtectedRoute>
                  <div>Secret Content</div>
                </ProtectedRoute>
              }
            />
          </Routes>
        </MemoryRouter>
      </AppContextProvider>
    );

    expect(screen.getByText("Login Page")).toBeInTheDocument();
    expect(screen.queryByText("Secret Content")).not.toBeInTheDocument();
  });

  it("renders protected content for authenticated users", () => {
    render(
      <AppContextProvider
        value={{
          auth: { token: "valid-jwt", firstname: "Ott", lastname: "K" },
          setState: () => {},
        }}
      >
        <MemoryRouter initialEntries={["/protected"]}>
          <Routes>
            <Route path="/identity/login" element={<div>Login Page</div>} />
            <Route
              path="/protected"
              element={
                <ProtectedRoute>
                  <div>Secret Content</div>
                </ProtectedRoute>
              }
            />
          </Routes>
        </MemoryRouter>
      </AppContextProvider>
    );

    expect(screen.getByText("Secret Content")).toBeInTheDocument();
  });
});
