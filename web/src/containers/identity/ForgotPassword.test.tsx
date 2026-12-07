import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import { AccountService } from "../../services/AccountService";
import ForgotPassword from "./ForgotPassword";

describe("ForgotPassword flow", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("validates email before submitting and shows uniform confirmation on success", async () => {
    const user = userEvent.setup();
    const forgotSpy = vi.spyOn(AccountService, "forgotPassword").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["Sent"] },
    });

    render(
      <MemoryRouter initialEntries={["/identity/forgot-password"]}>
        <Routes>
          <Route path="/identity/forgot-password" element={<ForgotPassword />} />
          <Route path="/identity/login" element={<div>Login Page</div>} />
        </Routes>
      </MemoryRouter>
    );

    // Invalid email triggers Zod error without calling API
    await user.type(screen.getByLabelText(/E-mail/i), "not-an-email");
    await user.click(screen.getByRole("button", { name: /Saada lähtestamise link/i }));
    expect(await screen.findByText(/Vigane e-maili aadress/i)).toBeInTheDocument();
    expect(forgotSpy).not.toHaveBeenCalled();

    // Valid email submits and renders uniform success banner
    await user.clear(screen.getByLabelText(/E-mail/i));
    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.click(screen.getByRole("button", { name: /Saada lähtestamise link/i }));

    expect(await screen.findByText(/Kui selle e-mailiga konto on olemas/i)).toBeInTheDocument();
    expect(forgotSpy).toHaveBeenCalledWith({ email: "mari@rideshare.ee" });

    // Back to login link works
    await user.click(screen.getByRole("link", { name: /Tagasi sisselogimisele/i }));
    expect(await screen.findByText("Login Page")).toBeInTheDocument();
  });

  it("shows rate-limit error message when backend returns 429", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "forgotPassword").mockResolvedValue({
      ok: false,
      statusCode: 429,
      messages: [],
    });

    render(
      <MemoryRouter initialEntries={["/identity/forgot-password"]}>
        <Routes>
          <Route path="/identity/forgot-password" element={<ForgotPassword />} />
        </Routes>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.click(screen.getByRole("button", { name: /Saada lähtestamise link/i }));

    expect(await screen.findByText(/Liiga palju päringuid/i)).toBeInTheDocument();
  });
});
