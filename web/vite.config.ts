/// <reference types="vitest/config" />
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// In development the API runs on :5080. The proxy keeps everything same-origin, so the auth cookie,
// SignalR WebSockets and OAuth callbacks (/signin-*) behave exactly as in production.
const api = "http://localhost:5080";

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5317,
    strictPort: true,
    proxy: {
      "/api": { target: api },
      "/hubs": { target: api, ws: true },
      "/signin-google": { target: api },
      "/signin-microsoft": { target: api },
      "/signin-github": { target: api },
      "/health": { target: api },
    },
  },
  build: {
    outDir: "dist",
    sourcemap: false,
    chunkSizeWarningLimit: 900,
  },
  test: {
    environment: "jsdom",
    setupFiles: ["./src/test/setup.ts"],
    css: false,
  },
});
