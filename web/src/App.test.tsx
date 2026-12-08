import React from "react";
import { render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import App from "./App";
import { BaseService } from "./services/BaseService";

vi.mock("./services/BaseService", () => ({
  BaseService: {
    setUnauthorizedHandler: vi.fn(),
    setTokenRefreshHandler: vi.fn(),
    setConnectivityHandler: vi.fn(),
    getAll: vi.fn(),
    getPaged: vi.fn(),
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
  },
}));

const mockedGetAll = vi.mocked(BaseService.getAll);

beforeEach(() => {
  mockedGetAll.mockResolvedValue({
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
  await waitFor(() => expect(mockedGetAll).toHaveBeenCalled());
});
