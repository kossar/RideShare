import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: [
      {
        find: /^@mui\/icons-material\/([A-Z][^/]*)$/,
        replacement: "@mui/icons-material/esm/$1",
      },
    ],
  },
  server: {
    port: 3000,
  },
  build: {
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            {
              name: "react-vendor",
              test: /[\\/]node_modules[\\/](react|react-dom|react-router|react-router-dom|scheduler)[\\/]/,
              priority: 20,
            },
            {
              name: "mui",
              test: /[\\/]node_modules[\\/](?:@mui[\\/](?!x-date-pickers)|@emotion[\\/]|@popperjs[\\/])/,
              priority: 15,
            },
            {
              name: "date-fns",
              test: /[\\/]node_modules[\\/]date-fns[\\/]/,
              priority: 15,
            },
            {
              name: "date-pickers",
              test: /[\\/]node_modules[\\/]@mui[\\/]x-date-pickers[\\/]/,
              priority: 10,
              maxSize: 450_000,
              minSize: 20_000,
            },
            {
              name: "leaflet",
              test: /[\\/]node_modules[\\/]leaflet[\\/]/,
              priority: 10,
            },
            {
              name: "forms",
              test: /[\\/]node_modules[\\/](react-hook-form|@hookform|zod)[\\/]/,
              priority: 10,
            },
          ],
        },
      },
    },
  },
  test: {
    globals: true,
    environment: "jsdom",
    pool: "vmThreads",
    maxWorkers: 4,
    setupFiles: "./src/setupTests.ts",
    testTimeout: 15000,
    exclude: ["**/node_modules/**", "**/dist/**", "**/e2e/**", "**/e2e-fullstack/**"],
  },
});
