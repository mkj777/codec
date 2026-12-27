import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  appType: 'mpa',
  plugins: [react(), tailwindcss()],
  test: { include: ['tests/unit/**/*.test.ts'] },
});
