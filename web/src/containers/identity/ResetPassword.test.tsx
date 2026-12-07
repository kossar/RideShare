import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import { AccountService } from "../../services/AccountService";
import ResetPassword from "./ResetPassword";

describe("ResetPassword flow", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("submits reset password request using query params and shows success confirmation", async () => {
    const user = userEvent.setup();
    const resetSpy = vi.spyOn(AccountService, "resetPassword").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["Reset ok"] },
    });

    render(
      <MemoryRouter
        initialEntries={[
          "/identity/reset-password?email=mari%40rideshare.ee&token=valid-token-123",
        ]}
      >
        <Routes>
          <Route path="/identity/reset-password" element={<ResetPassword />} />
          <Route path="/identity/login" element={<div>Login Page</div>} />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByLabelText(/E-mail/i)).toHaveValue("mari@rideshare.ee");
    await user.type(screen.getByLabelText(/^Uus parool/i), "NewPassword2!");
    await user.type(screen.getByLabelText(/Korda uut parooli/i), "NewPassword2!");
    await user.click(screen.getByRole("button", { name: /Lähtesta parool/i }));

    expect(await screen.findByText(/Sinu parool on lähtestatud/i)).toBeInTheDocument();
    expect(resetSpy).toHaveBeenCalledWith({
      email: "mari@rideshare.ee",
      token: "valid-token-123",
      newPassword: "NewPassword2!",
      confirmNewPassword: "NewPassword2!",
    });

    await user.click(screen.getByRole("link", { name: /Logi sisse/i }));
    expect(await screen.findByText("Login Page")).toBeInTheDocument();
  });

  it("displays backend error when reset token is invalid or expired", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "resetPassword").mockResolvedValue({
      ok: false,
      statusCode: 400,
      messages: ["Invalid or expired password reset token."],
    });

    render(
      <MemoryRouter
        initialEntries={["/identity/reset-password?email=mari%40rideshare.ee&token=expired-token"]}
      >
        <Routes>
          <Route path="/identity/reset-password" element={<ResetPassword />} />
          <Route path="/identity/forgot-password" element={<div>Forgot Page</div>} />
        </Routes>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText(/^Uus parool/i), "NewPassword2!");
    await user.type(screen.getByLabelText(/Korda uut parooli/i), "NewPassword2!");
    await user.click(screen.getByRole("button", { name: /Lähtesta parool/i }));

    expect(await screen.findByText("Invalid or expired password reset token.")).toBeInTheDocument();
    await user.click(screen.getByRole("link", { name: /Telli uus lähtestamise link/i }));
    expect(await screen.findByText("Forgot Page")).toBeInTheDocument();
  });

  it("shows rate-limit error message when backend returns 429", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "resetPassword").mockResolvedValue({
      ok: false,
      statusCode: 429,
      messages: [],
    });

    render(
      <MemoryRouter
        initialEntries={["/identity/reset-password?email=mari%40rideshare.ee&token=token-123"]}
      >
        <Routes>
          <Route path="/identity/reset-password" element={<ResetPassword />} />
        </Routes>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText(/^Uus parool/i), "NewPassword2!");
    await user.type(screen.getByLabelText(/Korda uut parooli/i), "NewPassword2!");
    await user.click(screen.getByRole("button", { name: /Lähtesta parool/i }));

    expect(await screen.findByText(/Liiga palju päringuid/i)).toBeInTheDocument();
  });

  it("validates token and matching passwords with Zod when query params are missing", async () => {
    const user = userEvent.setup();
    const resetSpy = vi.spyOn(AccountService, "resetPassword");

    render(
      <MemoryRouter initialEntries={["/identity/reset-password"]}>
        <Routes>
          <Route path="/identity/reset-password" element={<ResetPassword />} />
        </Routes>
      </MemoryRouter>
    );

    expect(
      screen.getByText(/Ava e-kirjas saadetud parooli lähtestamise link/i)
    ).toBeInTheDocument();
    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.type(screen.getByLabelText(/^Uus parool/i), "NewPassword2!");
    await user.type(screen.getByLabelText(/Korda uut parooli/i), "Different3!");
    await user.click(screen.getByRole("button", { name: /Lähtesta parool/i }));

    expect(await screen.findByText(/Lähtestamise kood on kohustuslik/i)).toBeInTheDocument();
    expect(await screen.findByText(/Paroolid ei ühti/i)).toBeInTheDocument();
    expect(resetSpy).not.toHaveBeenCalled();
  });
});
