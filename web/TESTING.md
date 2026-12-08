# AgentHub Frontend Testing Guide

## Stack Overview
- **Unit & Integration**: **Vitest** (Jest-compatible globals: `describe`, `it`, `expect`, `vi`) + React Testing Library + **MSW** (`jsdom`).
- **Component Tests (Real Browser DOM)**: **Cypress** (`cypress/component/*.cy.tsx`) for `@dnd-kit` drag physics, clipboard copy, and Mantine portals.
- **End-to-End (Cross-Browser)**: **Playwright** (`e2e/*.spec.ts`) across Chromium, Firefox, WebKit, and mobile viewport.
- **Standalone Preview Mode**: Powered by an in-browser mock fetch layer (`src/mocks/browserFetch.ts`). Set `VITE_USE_MOCK_API=false` when pointing at your real ASP.NET Core backend. Demo credentials: `jane@agenthub.dev` / `password123` (or open `/?autostart=1`).

## Commands
```bash
# Run unit & integration suite (installed & ready)
npm test

# Watch mode
npm run test:watch

# Run with v8 coverage report
npm run test:coverage

# Cypress component tests (install devDependency in your local repo: npm i -D cypress)
npm run test:ct
npm run test:ct:open

# Playwright E2E tests (install in your local repo: npm i -D @playwright/test && npx playwright install)
npm run test:e2e
npm run test:e2e:ui
```
