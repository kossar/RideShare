import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  server: {
    port: 3000,
  },
  build: {
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (!id.includes("node_modules")) {
            return undefined;
          }
          if (id.includes("/leaflet/") || id.includes("\\leaflet\\")) {
            return "leaflet";
          }
          if (
            id.includes("@mui/x-date-pickers") ||
            id.includes("/date-fns/") ||
            id.includes("\\date-fns\\")
          ) {
            return "date-pickers";
          }
          if (id.includes("@mui/") || id.includes("@emotion/") || id.includes("@popperjs/")) {
            return "mui";
          }
          if (
            id.includes("react-hook-form") ||
            id.includes("@hookform/") ||
            id.includes("/zod/") ||
            id.includes("\\zod\\")
          ) {
            return "forms";
          }
          if (
            id.includes("/react/") ||
            id.includes("\\react\\") ||
            id.includes("/react-dom/") ||
            id.includes("\\react-dom\\") ||
            id.includes("react-router")
          ) {
            return "react-vendor";
          }
          return undefined;
        },
      },
    },
  },
  test: {
    globals: true,
    environment: "jsdom",
    setupFiles: "./src/setupTests.ts",
    testTimeout: 15000,
    exclude: ["**/node_modules/**", "**/dist/**", "**/e2e/**"],
  },
});
