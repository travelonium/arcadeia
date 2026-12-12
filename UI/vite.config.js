/*
 *  Copyright © 2024 Travelonium AB
 *
 *  This file is part of Arcadeia.
 *
 *  Arcadeia is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU Affero General Public License as published
 *  by the Free Software Foundation, either version 3 of the License, or
 *  (at your option) any later version.
 *
 *  Arcadeia is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of
 *  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 *  GNU Affero General Public License for more details.
 *
 *  You should have received a copy of the GNU Affero General Public License
 *  along with Arcadeia. If not, see <https://www.gnu.org/licenses/>.
 *
 */

import { readFileSync } from 'node:fs';
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { VitePWA } from 'vite-plugin-pwa';
import removeConsole from 'vite-plugin-remove-console';

const { env } = process;

const solr = 'http://localhost';
const target = env.ASPNETCORE_HTTPS_PORT
  ? `https://localhost:${env.ASPNETCORE_HTTPS_PORT}`
  : env.ASPNETCORE_URLS
    ? env.ASPNETCORE_URLS.split(';')[0]
    : 'http://localhost:31735';

const read = (file) => JSON.parse(readFileSync(new URL(file, import.meta.url)));

// The versions installed of what the application depends on, and of hls.js which Video.js brings along,
// for the About tab to show. They come of the lock file as the manifest only has the ranges they're within.
const { packages } = read('./package-lock.json');
const versions = Object.fromEntries(
  [...Object.keys(read('./package.json').dependencies), 'hls.js'].map((name) => [name, packages[`node_modules/${name}`]?.version])
);

export default defineConfig({
  define: {
    __PACKAGE_VERSIONS__: JSON.stringify(versions),
  },
  test: {
    environment: 'node',
    globals: true,
    setupFiles: ['./src/vitest.setup.js'],
  },
  css: {
    preprocessorOptions: {
      // Vitest bundles Vite 5 which still defaults to the deprecated legacy Sass API.
      scss: { api: 'modern' },
    },
  },
  plugins: [
    react(),
    removeConsole({
      includes: ['trace', 'debug', 'group', 'groupCollapsed', 'groupEnd']
    }),
    VitePWA({
      strategies: 'injectManifest',
      registerType: 'autoUpdate',
      manifest: false,
      outDir: 'build',
      srcDir: 'src',
      filename: 'sw.js',
      injectManifest: {
        globPatterns: ['**/*.{js,css,html,woff,woff2,png,svg}'],
      },
      devOptions: {
        enabled: true
      }
    }),
  ],
  base: '/',
  build: {
    outDir: 'build',  // match the output directory .NET Core expects
  },
  server: {
    proxy: {
      '/api': {
        target: target,
        changeOrigin: true,
        secure: false,
        headers: {
          Connection: 'Keep-Alive, Upgrade'
        }
      },
      '/solr': {
        target: solr,
        changeOrigin: true,
        secure: false,
        headers: {
          Connection: 'Keep-Alive, Upgrade'
        }
      },
      '/signalr': {
        target: target,
        changeOrigin: true,
        secure: false,
        ws: true,
        headers: {
          Connection: 'Keep-Alive, Upgrade'
        }
      }
    }
  }
});