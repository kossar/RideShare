import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { SnackbarProvider, useSnackbar } from "./SnackbarContext";

const TriggerButtons = () => {
  const { showSnackbar } = useSnackbar();
  return (
    <>
      <button type="button" onClick={() => showSnackbar("Salvestatud!", "success")}>
        Trigger success
      </button>
      <button type="button" onClick={() => showSnackbar("Viga!", "error")}>
        Trigger error
      </button>
    </>
  );
};

describe("SnackbarContext", () => {
  it("shows a non-blocking snackbar alert and allows dismissing it", async () => {
    const user = userEvent.setup();

    render(
      <SnackbarProvider>
        <TriggerButtons />
      </SnackbarProvider>
    );

    expect(screen.queryByRole("alert")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Trigger success" }));
    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Salvestatud!");

    await user.click(screen.getByRole("button", { name: /Close/i }));
    await waitFor(() => {
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    });

    await user.click(screen.getByRole("button", { name: "Trigger error" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Viga!");
  });

  it("provides a safe no-op fallback when rendered without SnackbarProvider", async () => {
    const user = userEvent.setup();
    render(<TriggerButtons />);

    await user.click(screen.getByRole("button", { name: "Trigger success" }));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });
});
