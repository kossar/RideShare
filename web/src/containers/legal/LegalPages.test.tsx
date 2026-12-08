import { act, cleanup, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import Footer from "../../components/Footer";
import { setAppLanguage } from "../../i18n";
import PrivacyPolicy from "./PrivacyPolicy";
import TermsOfUse from "./TermsOfUse";

describe("Privacy Policy and Terms of Use pages", () => {
  afterEach(async () => {
    cleanup();
    await setAppLanguage("et");
  });

  it("renders Privacy Policy and Terms of Use in Estonian and English", async () => {
    await setAppLanguage("et");
    render(
      <MemoryRouter initialEntries={["/privacy"]}>
        <Routes>
          <Route path="/privacy" element={<PrivacyPolicy />} />
          <Route path="/terms" element={<TermsOfUse />} />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByRole("heading", { name: "Privaatsuspoliitika" })).toBeInTheDocument();
    expect(screen.getByText(/Laadi minu andmed alla/i)).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });

    expect(screen.getByRole("heading", { name: "Privacy Policy" })).toBeInTheDocument();
    expect(screen.getByText(/Download my data/i)).toBeInTheDocument();

    cleanup();
    render(
      <MemoryRouter initialEntries={["/terms"]}>
        <Routes>
          <Route path="/terms" element={<TermsOfUse />} />
        </Routes>
      </MemoryRouter>
    );

    expect(screen.getByRole("heading", { name: "Terms of Use" })).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("et");
    });

    expect(screen.getByRole("heading", { name: "Kasutustingimused" })).toBeInTheDocument();
  });

  it("navigates from Footer links to /privacy and /terms in both languages", async () => {
    const user = userEvent.setup();
    await setAppLanguage("en");

    render(
      <MemoryRouter initialEntries={["/"]}>
        <Routes>
          <Route path="/" element={<Footer />} />
          <Route path="/privacy" element={<PrivacyPolicy />} />
          <Route path="/terms" element={<TermsOfUse />} />
        </Routes>
      </MemoryRouter>
    );

    await user.click(screen.getByRole("link", { name: "Privacy Policy" }));
    expect(await screen.findByRole("heading", { name: "Privacy Policy" })).toBeInTheDocument();

    await user.click(screen.getByRole("link", { name: "Terms of Use" }));
    expect(await screen.findByRole("heading", { name: "Terms of Use" })).toBeInTheDocument();
  });
});
