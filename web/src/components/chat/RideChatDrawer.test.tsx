import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { TransportService } from "../../services/TransportService";
import RideChatDrawer from "./RideChatDrawer";

vi.mock("../../services/TransportService", () => ({
  TransportService: {
    getMessages: vi.fn(),
    sendMessage: vi.fn(),
  },
}));

describe("RideChatDrawer", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("loads messages, safely renders HTML as plain text, marks read, and sends a reply", async () => {
    const onMessagesRead = vi.fn();
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [
        {
          id: "msg-1",
          transportId: "tr-1",
          senderId: "u-other",
          senderName: "Kalle Kivi",
          content: "Tere! <script>alert(1)</script>",
          createdAt: "2026-12-06T08:00:00Z",
          readAt: "2026-12-06T08:01:00Z",
          isOwnMessage: false,
        },
      ],
    });
    vi.mocked(TransportService.sendMessage).mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "msg-2",
        transportId: "tr-1",
        senderId: "u-me",
        senderName: "Mari Mets",
        content: "Kohtume Viru ees!",
        createdAt: "2026-12-06T08:02:00Z",
        readAt: null,
        isOwnMessage: true,
      },
    });

    const user = userEvent.setup();
    render(
      <RideChatDrawer
        open
        transportId="tr-1"
        counterpartName="Kalle Kivi"
        subtitle="Tallinn → Tartu"
        jwt="fake-jwt"
        onClose={vi.fn()}
        onMessagesRead={onMessagesRead}
      />
    );

    expect(await screen.findByText("Tere! <script>alert(1)</script>")).toBeInTheDocument();
    expect(document.querySelector("script")).toBeNull();
    expect(onMessagesRead).toHaveBeenCalledWith("tr-1");

    const input = screen.getByPlaceholderText(/Kirjuta sõnum/i);
    await user.type(input, "Kohtume Viru ees!");
    await user.click(screen.getByRole("button", { name: /^Saada$/i }));

    await waitFor(() => {
      expect(TransportService.sendMessage).toHaveBeenCalledWith(
        "tr-1",
        { content: "Kohtume Viru ees!" },
        "fake-jwt"
      );
    });

    expect(await screen.findByText("Kohtume Viru ees!")).toBeInTheDocument();
  });

  it("shows read-only notice and hides composer when match is closed", async () => {
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    render(
      <RideChatDrawer
        open
        transportId="tr-closed"
        counterpartName="Kalle Kivi"
        readOnly
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText(/sobivus on suletud/i)).toBeInTheDocument();
    expect(screen.queryByPlaceholderText(/Kirjuta sõnum/i)).not.toBeInTheDocument();
  });

  it("shows load error with retry and send error feedback when requests fail", async () => {
    vi.mocked(TransportService.getMessages)
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Serveri viga"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: [],
      });
    vi.mocked(TransportService.sendMessage).mockResolvedValue({
      ok: false,
      statusCode: 409,
      messages: ["Sõnumit ei saa saata"],
    });

    const user = userEvent.setup();
    render(
      <RideChatDrawer
        open
        transportId="tr-err"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText("Serveri viga")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByText(/Sõnumeid pole veel/i)).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText(/Kirjuta sõnum/i), "Proovisõnum");
    await user.click(screen.getByRole("button", { name: /^Saada$/i }));
    expect(await screen.findByText("Sõnumit ei saa saata")).toBeInTheDocument();
  });
});
