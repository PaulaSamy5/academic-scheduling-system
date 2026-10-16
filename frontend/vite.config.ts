import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// In development the API runs on http://localhost:5129 (see backend launchSettings.json).
// `npm run build` writes into the API's wwwroot so the whole app can be deployed as one site.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': 'http://localhost:5129',
    },
  },
  build: {
    outDir: '../backend/src/CourseScheduling.Api/wwwroot',
    emptyOutDir: true,
  },
})
