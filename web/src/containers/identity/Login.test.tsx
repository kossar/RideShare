import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { AccountService } from "../../services/AccountService";
import { BaseService } from "../../services/BaseService";
import Login from "./Login";

describe("Login return URL redirect & rememberMe persistence", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("redirects back to safe location.state.from and passes rememberMe=false to setState", async () => {
    const user = userEvent.setup();
    const setState = vi.fn();
    vi.spyOn(BaseService, "post").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { token: "jwt-abc", firstName: "Mari", lastName: "Tamm" },
    });

    render(
      <MemoryRouter
        initialEntries={[
          {
            pathname: "/identity/login",
            state: { from: { pathname: "/transportoffers/123", search: "?tab=chat" } },
          },
        ]}
      >
        <AppContextProvider
          value={{ auth: { token: null, firstname: "", lastname: "" }, setState }}
        >
          <Routes>
            <Route path="/identity/login" element={<Login />} />
            <Route path="/transportoffers/:id" element={<div>Offer Detail Target</div>} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.type(screen.getByLabelText(/Parool/i), "Password1!");
    await user.click(screen.getByRole("checkbox"));
    await user.click(screen.getByRole("button", { name: /Logi sisse/i }));

    expect(await screen.findByText("Offer Detail Target")).toBeInTheDocument();
    await waitFor(() =>
      expect(setState).toHaveBeenCalledWith(
        { token: "jwt-abc", firstname: "Mari", lastname: "Tamm" },
        false
      )
    );
  });

  it.each([
    { pathname: "//evil.example.com" },
    { pathname: "/\\evil.example.com" },
    { pathname: "https://evil.example.com" },
    { pathname: "/", search: "/evil.example.com" },
  ])("ignores unsafe redirect target %o and falls back to /", async (unsafeFrom) => {
    const user = userEvent.setup();
    const setState = vi.fn();
    vi.spyOn(BaseService, "post").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { token: "jwt-abc", firstName: "Mari", lastName: "Tamm" },
    });

    render(
      <MemoryRouter
        initialEntries={[
          {
            pathname: "/identity/login",
            state: { from: unsafeFrom },
          },
        ]}
      >
        <AppContextProvider
          value={{ auth: { token: null, firstname: "", lastname: "" }, setState }}
        >
          <Routes>
            <Route path="/" element={<div>Home Fallback</div>} />
            <Route path="/identity/login" element={<Login />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.type(screen.getByLabelText(/Parool/i), "Password1!");
    await user.click(screen.getByRole("button", { name: /Logi sisse/i }));

    expect(await screen.findByText("Home Fallback")).toBeInTheDocument();
  });

  it("delegates login to AccountService and displays backend error messages on failure", async () => {
    const user = userEvent.setup();
    const loginSpy = vi
      .spyOn(AccountService, "login")
      .mockResolvedValue({ messages: ["Invalid credentials"] });

    render(
      <MemoryRouter initialEntries={["/identity/login"]}>
        <AppContextProvider
          value={{ auth: { token: null, firstname: "", lastname: "" }, setState: vi.fn() }}
        >
          <Routes>
            <Route path="/identity/login" element={<Login />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.type(screen.getByLabelText(/Parool/i), "WrongPass1!");
    await user.click(screen.getByRole("button", { name: /Logi sisse/i }));

    expect(await screen.findByText("Invalid credentials")).toBeInTheDocument();
    expect(loginSpy).toHaveBeenCalledWith({
      email: "mari@rideshare.ee",
      password: "WrongPass1!",
    });
  });

  it("links to the forgot password page", async () => {
    const user = userEvent.setup();

    render(
      <MemoryRouter initialEntries={["/identity/login"]}>
        <AppContextProvider
          value={{ auth: { token: null, firstname: "", lastname: "" }, setState: vi.fn() }}
        >
          <Routes>
            <Route path="/identity/login" element={<Login />} />
            <Route path="/identity/forgot-password" element={<div>Forgot Password Target</div>} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.click(screen.getByRole("link", { name: /Unustasid parooli\?/i }));
    expect(await screen.findByText("Forgot Password Target")).toBeInTheDocument();
  });
});
