# RideShare Web Frontend (*Tahan Küüti*)

React + TypeScript + MUI frontend built with Vite, tested with Vitest and Playwright.

## Prerequisites
- Node.js 22+
- Backend API running at `http://localhost:5000` (or set `VITE_API_BASE_URL` in `.env.local`)

## Available Scripts

- `npm run dev` — start Vite dev server on `http://localhost:3000`
- `npm run build` — build production bundle into `dist/`
- `npm run preview` — preview the production build locally
- `npm run lint` — run ESLint (`--max-warnings=0`)
- `npm run format:check` — verify Prettier formatting
- `npm test` — run Vitest unit & component tests
- `npm run test:e2e` — run Playwright browser smoke tests
- `npm run generate:api` — regenerate `src/api/generated.ts` from `../contracts/openapi.json`
