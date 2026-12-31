import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: { proxy: { '/api': 'http://localhost:5185' } },
  // The page is served from the same computer, so one larger file loads instantly.
  build: { outDir: '../src/SmartLedger.Server/wwwroot', emptyOutDir: true, chunkSizeWarningLimit: 2000 },
})
