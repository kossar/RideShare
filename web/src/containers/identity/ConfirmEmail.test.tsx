import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { EMPTY_AUTH } from "../../helpers/authStorage";
import { AccountService } from "../../services/AccountService";
import ConfirmEmail from "./ConfirmEmail";

describe("ConfirmEmail flow", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("auto-confirms email from query params on mount and navigates to login", async () => {
    const user = userEvent.setup();
    const confirmSpy = vi.spyOn(AccountService, "confirmEmail").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["Your email address has been confirmed."] },
    });

    render(
      <MemoryRouter
        initialEntries={[
          "/identity/confirm-email?email=mari%40rideshare.ee&token=valid-confirm-token",
        ]}
      >
        <AppContextProvider value={{ auth: EMPTY_AUTH, setState: vi.fn() }}>
          <Routes>
            <Route path="/identity/confirm-email" element={<ConfirmEmail />} />
            <Route path="/identity/login" element={<div>Login Page</div>} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Sinu e-maili aadress on kinnitatud/i)).toBeInTheDocument();
    expect(confirmSpy).toHaveBeenCalledWith(
      { email: "mari@rideshare.ee", token: "valid-confirm-token" },
      expect.any(AbortSignal)
    );

    await user.click(screen.getByRole("link", { name: /Logi sisse/i }));
    expect(await screen.findByText("Login Page")).toBeInTheDocument();
  });

  it("links authenticated users back to their profile after confirmation", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "confirmEmail").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["Confirmed"] },
    });

    render(
      <MemoryRouter
        initialEntries={["/identity/confirm-email?email=mari%40rideshare.ee&token=token-123"]}
      >
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/identity/confirm-email" element={<ConfirmEmail />} />
            <Route path="/account/profile" element={<div>Profile Page</div>} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Sinu e-maili aadress on kinnitatud/i)).toBeInTheDocument();
    await user.click(screen.getByRole("link", { name: /Mine profiilile/i }));
    expect(await screen.findByText("Profile Page")).toBeInTheDocument();
  });

  it("displays backend error when token is invalid and rate-limit error on 429", async () => {
    vi.spyOn(AccountService, "confirmEmail").mockResolvedValueOnce({
      ok: false,
      statusCode: 400,
      messages: ["Invalid or expired email confirmation token."],
    });

    const { unmount } = render(
      <MemoryRouter
        initialEntries={["/identity/confirm-email?email=mari%40rideshare.ee&token=bad-token"]}
      >
        <AppContextProvider value={{ auth: EMPTY_AUTH, setState: vi.fn() }}>
          <Routes>
            <Route path="/identity/confirm-email" element={<ConfirmEmail />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(
      await screen.findByText("Invalid or expired email confirmation token.")
    ).toBeInTheDocument();
    unmount();

    vi.spyOn(AccountService, "confirmEmail").mockResolvedValueOnce({
      ok: false,
      statusCode: 429,
      messages: [],
    });

    render(
      <MemoryRouter
        initialEntries={["/identity/confirm-email?email=mari%40rideshare.ee&token=token-123"]}
      >
        <AppContextProvider value={{ auth: EMPTY_AUTH, setState: vi.fn() }}>
          <Routes>
            <Route path="/identity/confirm-email" element={<ConfirmEmail />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Liiga palju päringuid/i)).toBeInTheDocument();
  });

  it("validates manual form with Zod when query params are missing", async () => {
    const user = userEvent.setup();
    const confirmSpy = vi.spyOn(AccountService, "confirmEmail").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["Confirmed"] },
    });

    render(
      <MemoryRouter initialEntries={["/identity/confirm-email"]}>
        <AppContextProvider value={{ auth: EMPTY_AUTH, setState: vi.fn() }}>
          <Routes>
            <Route path="/identity/confirm-email" element={<ConfirmEmail />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(screen.getByText(/Ava e-kirjas saadetud kinnituslink/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Kinnita e-mail$/i }));
    expect(await screen.findByText(/E-mail on kohustuslik/i)).toBeInTheDocument();
    expect(await screen.findByText(/Kinnituskood on kohustuslik/i)).toBeInTheDocument();
    expect(confirmSpy).not.toHaveBeenCalled();

    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.type(screen.getByLabelText(/Kinnituskood/i), "manual-token");
    await user.click(screen.getByRole("button", { name: /^Kinnita e-mail$/i }));

    await waitFor(() => {
      expect(confirmSpy).toHaveBeenCalledWith(
        { email: "mari@rideshare.ee", token: "manual-token" },
        undefined
      );
    });
    expect(await screen.findByText(/Sinu e-maili aadress on kinnitatud/i)).toBeInTheDocument();
  });
});
