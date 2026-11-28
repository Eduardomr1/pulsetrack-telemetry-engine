import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      "/api": {
        target: "http://localhost:5150",
        changeOrigin: true
      },
      "/hubs": {
        target: "http://localhost:5150",
        ws: true,
        changeOrigin: true
      }
    }
  }
});
