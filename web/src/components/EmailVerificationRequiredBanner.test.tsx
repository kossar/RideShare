import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AppContextProvider } from "../context/AppContext";
import { AccountService } from "../services/AccountService";
import EmailVerificationRequiredBanner from "./EmailVerificationRequiredBanner";

describe("EmailVerificationRequiredBanner", () => {
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it("stacks the resend button inside the alert message below the warning text instead of MuiAlert-action", () => {
    const { container } = render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-unverified", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <EmailVerificationRequiredBanner jwt="jwt-unverified" />
      </AppContextProvider>
    );

    const alert = screen.getByRole("alert");
    expect(alert).toHaveTextContent(
      /Palun kinnita enne sõitude lisamist või broneerimist oma e-posti aadress/i
    );

    const button = screen.getByRole("button", { name: /Saada kinnituskiri uuesti/i });
    const alertMessage = container.querySelector(".MuiAlert-message");
    const alertAction = container.querySelector(".MuiAlert-action");

    expect(alertMessage).not.toBeNull();
    expect(alertMessage).toContainElement(button);
    expect(alertAction).toBeNull();
  });

  it("resends confirmation email and shows rate-limit error on 429", async () => {
    const resendSpy = vi
      .spyOn(AccountService, "resendConfirmationEmail")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { messages: ["Sent"] },
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 429,
        messages: [],
      });

    const user = userEvent.setup();
    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-unverified", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <EmailVerificationRequiredBanner jwt="jwt-unverified" />
      </AppContextProvider>
    );

    const button = screen.getByRole("button", { name: /Saada kinnituskiri uuesti/i });
    await user.click(button);

    await waitFor(() => {
      expect(resendSpy).toHaveBeenCalledTimes(1);
    });
    expect(
      await screen.findByText(/Kinnituskiri saadetud! Palun kontrolli oma postkasti/i)
    ).toBeInTheDocument();

    await user.click(button);
    await waitFor(() => {
      expect(resendSpy).toHaveBeenCalledTimes(2);
    });
    expect(screen.getAllByRole("alert").length).toBeGreaterThanOrEqual(2);
  });
});
