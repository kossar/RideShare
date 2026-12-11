import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { AccountService } from "../../services/AccountService";
import Register from "./Register";

describe("Register page", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("delegates registration to AccountService and redirects home on success", async () => {
    const user = userEvent.setup();
    const setState = vi.fn();
    const registerSpy = vi.spyOn(AccountService, "register").mockResolvedValue({
      token: "jwt-new",
      firstname: "Mari",
      lastname: "Tamm",
    });

    render(
      <MemoryRouter initialEntries={["/identity/register"]}>
        <AppContextProvider
          value={{ auth: { token: null, firstname: "", lastname: "" }, setState }}
        >
          <Routes>
            <Route path="/" element={<div>Home Page</div>} />
            <Route path="/identity/register" element={<Register />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText(/Eesnimi/i), "Mari");
    await user.type(screen.getByLabelText(/Perekonnanimi/i), "Tamm");
    await user.type(screen.getByLabelText(/Telefon/i), "+372 5551 2345");
    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.type(document.getElementById("register-password")!, "Password1!");
    await user.type(document.getElementById("register-password-confirmation")!, "Password1!");
    await user.click(screen.getByRole("button", { name: /Registreeru/i }));

    expect(await screen.findByText("Home Page")).toBeInTheDocument();
    await waitFor(() => {
      expect(registerSpy).toHaveBeenCalledWith({
        firstName: "Mari",
        lastName: "Tamm",
        phoneNumber: "+372 5551 2345",
        email: "mari@rideshare.ee",
        password: "Password1!",
        passwordConfirmation: "Password1!",
      });
      expect(setState).toHaveBeenCalledWith(
        { token: "jwt-new", firstname: "Mari", lastname: "Tamm" },
        true
      );
    });
  });

  it("displays backend error messages returned by AccountService.register", async () => {
    const user = userEvent.setup();
    vi.spyOn(AccountService, "register").mockResolvedValue({
      messages: ["Email already taken"],
    });

    render(
      <MemoryRouter initialEntries={["/identity/register"]}>
        <AppContextProvider
          value={{ auth: { token: null, firstname: "", lastname: "" }, setState: vi.fn() }}
        >
          <Routes>
            <Route path="/identity/register" element={<Register />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText(/Eesnimi/i), "Mari");
    await user.type(screen.getByLabelText(/Perekonnanimi/i), "Tamm");
    await user.type(screen.getByLabelText(/Telefon/i), "+372 5551 2345");
    await user.type(screen.getByLabelText(/E-mail/i), "mari@rideshare.ee");
    await user.type(document.getElementById("register-password")!, "Password1!");
    await user.type(document.getElementById("register-password-confirmation")!, "Password1!");
    await user.click(screen.getByRole("button", { name: /Registreeru/i }));

    expect(await screen.findByText("Email already taken")).toBeInTheDocument();
  });

  it("links to Privacy Policy and Terms of Use pages", () => {
    render(
      <MemoryRouter initialEntries={["/identity/register"]}>
        <AppContextProvider
          value={{ auth: { token: null, firstname: "", lastname: "" }, setState: vi.fn() }}
        >
          <Routes>
            <Route path="/identity/register" element={<Register />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(screen.getByRole("link", { name: /privaatsuspoliitikaga/i })).toHaveAttribute(
      "href",
      "/privacy"
    );
    expect(screen.getByRole("link", { name: /kasutustingimustega/i })).toHaveAttribute(
      "href",
      "/terms"
    );
  });
});
