import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import { AppContextProvider } from "../../context/AppContext";
import { EMPTY_AUTH } from "../../helpers/authStorage";
import { AccountService } from "../../services/AccountService";
import Profile from "./Profile";

describe("Profile page", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("loads profile, updates fields, and refreshes auth context", async () => {
    const user = userEvent.setup();
    const setState = vi.fn();

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
      },
    });

    const updateSpy = vi.spyOn(AccountService, "updateProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        firstName: "Mari-Liis",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5559 9999",
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState,
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    const firstNameInput = await screen.findByLabelText(/Eesnimi/i);
    expect(firstNameInput).toHaveValue("Mari");

    await user.clear(firstNameInput);
    await user.type(firstNameInput, "Mari-Liis");

    const phoneInput = screen.getByLabelText(/Telefon/i);
    await user.clear(phoneInput);
    await user.type(phoneInput, "+372 5559 9999");

    await user.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        {
          firstName: "Mari-Liis",
          lastName: "Tamm",
          email: "mari@rideshare.ee",
          phoneNumber: "+372 5559 9999",
        },
        "jwt-123"
      );
    });

    expect(setState).toHaveBeenCalledWith({
      token: "jwt-123",
      firstname: "Mari-Liis",
      lastname: "Tamm",
    });
    expect(await screen.findByText(/Profiili andmed on salvestatud/i)).toBeInTheDocument();
  });

  it("confirms account deletion and clears auth state", async () => {
    const user = userEvent.setup();
    const setState = vi.fn();

    vi.spyOn(AccountService, "getProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
      },
    });
    const deleteSpy = vi.spyOn(AccountService, "deleteProfile").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState,
          }}
        >
          <Profile />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByLabelText(/Eesnimi/i);
    await user.click(screen.getByRole("button", { name: /^Kustuta konto$/i }));
    await user.click(await screen.findByRole("button", { name: /Kustuta jäädavalt/i }));

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith("jwt-123");
      expect(setState).toHaveBeenCalledWith(EMPTY_AUTH);
    });
  });
});
