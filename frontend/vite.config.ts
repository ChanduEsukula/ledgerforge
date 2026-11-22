import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

const proxy = {
  '/api/v1/ml': {
    target: process.env.ML_API_PROXY_TARGET || 'http://127.0.0.1:8001',
    changeOrigin: true,
  },
  '/api': {
    target: process.env.API_PROXY_TARGET || 'http://127.0.0.1:5088',
    changeOrigin: true,
  },
}

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: { host: '127.0.0.1', port: 5173, strictPort: true, proxy },
  preview: { host: '127.0.0.1', port: 4173, strictPort: true, proxy },
})
