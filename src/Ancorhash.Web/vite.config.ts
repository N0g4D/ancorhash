import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  test: {
    // The library has no need of a DOM: Web Crypto, fetch and File are in Node.
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
})
