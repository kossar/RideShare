import React from "react";
import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import App from "./App";
import { BaseService } from "./services/BaseService";

jest.mock("./services/BaseService");

const mockedBaseService = BaseService as jest.Mocked<typeof BaseService>;

beforeEach(() => {
  mockedBaseService.getAll.mockResolvedValue({
    ok: true,
    statusCode: 200,
    data: [],
  });
});

test("renders RideShare app shell without crashing", async () => {
  render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();
  expect(mockedBaseService.getAll).toHaveBeenCalled();
});
