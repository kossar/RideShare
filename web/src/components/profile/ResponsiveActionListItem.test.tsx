import { List, ListItemText } from "@mui/material";
import { render, screen } from "@testing-library/react";
import ResponsiveActionListItem from "./ResponsiveActionListItem";

describe("ResponsiveActionListItem", () => {
  it("renders icon, content, and action in flex layout without MuiListItemSecondaryAction", () => {
    const { container } = render(
      <List>
        <ResponsiveActionListItem
          icon={<span data-testid="row-icon">IC</span>}
          action={<button type="button">Eemalda blokeering</button>}
        >
          <ListItemText primary="Väga pikk kasutajanimi" secondary="Blokeeritud 14.12.2026" />
        </ResponsiveActionListItem>
      </List>
    );

    expect(screen.getByTestId("row-icon")).toBeInTheDocument();
    expect(screen.getByText("Väga pikk kasutajanimi")).toBeInTheDocument();
    expect(screen.getByText("Blokeeritud 14.12.2026")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Eemalda blokeering" })).toBeInTheDocument();
    expect(container.querySelector(".MuiListItemSecondaryAction-root")).toBeNull();
  });

  it("omits icon and action slots when not provided", () => {
    const { container } = render(
      <List>
        <ResponsiveActionListItem divider={false}>
          <ListItemText primary="Ainult tekst" />
        </ResponsiveActionListItem>
      </List>
    );

    expect(screen.getByText("Ainult tekst")).toBeInTheDocument();
    expect(container.querySelector(".MuiListItem-divider")).toBeNull();
    expect(container.querySelector(".MuiListItemSecondaryAction-root")).toBeNull();
  });
});
