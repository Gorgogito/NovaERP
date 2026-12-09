import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'

// En desarrollo, /api y /health se redirigen a la API (.NET) para evitar CORS.
const api = process.env.VITE_API_TARGET ?? 'http://localhost:5271'

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: { '/api': api, '/health': api },
  },
  test: { environment: 'node' },
})
