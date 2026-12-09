import { defineConfig } from 'vitest/config'

export default defineConfig({
  test: {
    // The Playwright specs under e2e/ are not Vitest tests.
    exclude: ['**/node_modules/**', '**/dist/**', 'e2e/**'],
    // jest-dom matchers for component tests (lib tests run in the default env;
    // component tests opt into jsdom per-file).
    setupFiles: ['./src/test-setup.ts'],
    coverage: {
      // Report-only in CI (artifact), no thresholds until a baseline exists.
      reporter: ['text', 'cobertura'],
      reportsDirectory: './coverage',
    },
  },
})
