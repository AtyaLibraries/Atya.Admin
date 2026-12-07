import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Dev: open http://localhost:5190/admin/ — API calls are proxied to the demo host on :5180.
// Build: output goes into the Atya.Admin.Ui project, which ships it as static web assets under /admin.
export default defineConfig({
  base: "/admin/",
  plugins: [react()],
  server: {
    port: 5190,
    strictPort: true,
    open: "/admin/",
    proxy: {
      "/api": "http://localhost:5180",
      "/health": "http://localhost:5180",
    },
  },
  build: {
    outDir: "../../src/Atya.Admin.Ui/wwwroot",
    emptyOutDir: true,
    // The admin CSP only allows fonts and images from the same origin plus data: images; never inline fonts as data: URIs.
    assetsInlineLimit: 0,
  },
});
