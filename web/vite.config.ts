/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Dev: the API runs on :5080 and Vite proxies /api to it.
// Build: the app is written into the API's wwwroot so one server serves both.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': 'http://127.0.0.1:5080',
    },
  },
  build: {
    outDir: '../api/src/Sangha.Api/wwwroot',
    emptyOutDir: true,
    chunkSizeWarningLimit: 1500,
  },
  test: {
    environment: 'node',
  },
})
