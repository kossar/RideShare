import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import type { FaqItemModel } from "../../api/types";
import { CFaq } from "../../configuration";
import { BaseService } from "../../services/BaseService";
import FaqIndex from "./FaqIndex";

const sampleFaqs: FaqItemModel[] = [
  {
    id: "faq-1",
    question: "Kuidas lisada sõidusoov?",
    answer: "Vali menüüst Soovid ja klõpsa Tahan küüti.",
    createdAt: "2026-12-01T00:00:00Z",
  },
  {
    id: "faq-2",
    question: "Kuidas kustutada konto?",
    answer: "Ava Profiil ja klõpsa Kustuta konto.",
    createdAt: "2026-12-01T00:00:00Z",
  },
];

describe("FaqIndex page", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renders FAQ items, searches by keyword, and resets cleanly", async () => {
    const user = userEvent.setup();
    const getAllSpy = vi
      .spyOn(BaseService, "getAll")
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: sampleFaqs })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: [sampleFaqs[1]] })
      .mockResolvedValueOnce({ ok: true, statusCode: 200, data: sampleFaqs });

    render(
      <MemoryRouter initialEntries={["/faq"]}>
        <Routes>
          <Route path="/faq" element={<FaqIndex />} />
        </Routes>
      </MemoryRouter>
    );

    expect(await screen.findByText("Kuidas lisada sõidusoov?")).toBeInTheDocument();
    expect(screen.getByText("Kuidas kustutada konto?")).toBeInTheDocument();

    const searchInput = screen.getByLabelText(/Otsi küsimuste seast/i);
    await user.type(searchInput, "konto");
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    await waitFor(() => {
      expect(getAllSpy).toHaveBeenCalledWith(`${CFaq}?search=konto`);
    });

    await user.click(screen.getByRole("button", { name: /^Lähtesta$/i }));
    await waitFor(() => {
      expect(getAllSpy).toHaveBeenLastCalledWith(CFaq);
    });
  });

  it("shows error alert when loading FAQs fails", async () => {
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: false,
      statusCode: 500,
      messages: ["Serveri viga"],
    });

    render(
      <MemoryRouter initialEntries={["/faq"]}>
        <Routes>
          <Route path="/faq" element={<FaqIndex />} />
        </Routes>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Serveri viga/i)).toBeInTheDocument();
  });
});
