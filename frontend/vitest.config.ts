import { defineConfig } from 'vitest/config'

export default defineConfig({
  test: {
    // The Playwright specs under e2e/ are not Vitest tests.
    exclude: ['**/node_modules/**', '**/dist/**', 'e2e/**'],
  },
})
