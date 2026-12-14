import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { packagedCspPlugin } from './csp.mjs';

/**
 * Splits third-party dependencies that the shell needs at start-up into long-lived chunks.
 * Monaco is deliberately not listed: it is only reachable through a dynamic import (see EditorPane), so Rollup
 * already emits it as a lazy chunk. Naming it here makes Rollup hoist shared helpers into it and load it eagerly.
 */
function vendorChunk(id: string): string | undefined {
  if (!id.includes('node_modules')) return undefined;
  if (id.includes('lucide-react')) return 'icons';
  if (/node_modules\/(react|react-dom|scheduler)\//.test(id)) return 'react';
  if (id.includes('zustand')) return 'vendor';
  return undefined;
}

export default defineConfig({
  base: './',
  plugins: [react(), packagedCspPlugin()],
  server: {
    host: '127.0.0.1',
    port: 5175,
    strictPort: true
  },
  build: {
    rollupOptions: {
      output: { manualChunks: vendorChunk }
    }
  }
});
