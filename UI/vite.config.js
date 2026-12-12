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
      // Bootstrap is yet to move on from what Sass has deprecated, which it can only be kept quiet about.
      scss: { quietDeps: true },
    },
  },
  plugins: [
    react(),
    VitePWA({
      strategies: 'injectManifest',
      registerType: 'autoUpdate',
      manifest: false,
      outDir: 'build',
      srcDir: 'src',
      filename: 'sw.js',
      injectManifest: {
        globPatterns: ['**/*.{js,css,html,woff,woff2,png,svg}'],
        rollupFormat: 'iife',
      },
      devOptions: {
        enabled: true
      }
    }),
  ],
  base: '/',
  build: {
    outDir: 'build',  // match the output directory .NET Core expects
    // The application is one bundle, which the service worker caches whole, and what plays HLS alone is
    // larger than the size a chunk is warned of by default.
    chunkSizeWarningLimit: 2048,
    rolldownOptions: {
      // What the application says for the one who develops it is left out of what is built: a call to any of
      // these is taken to do nothing, and so is dropped by the bundler.
      treeshake: {
        manualPureFunctions: ['console.trace', 'console.debug', 'console.group', 'console.groupCollapsed', 'console.groupEnd'],
      },
      // The bundler warns of what is done for it in JavaScript taking long, which the stylesheet compiled
      // by Sass and the service worker built once the application has been always do on a slow machine.
      checks: { bundlerTimings: false },
      onwarn(warning, warn) {
        // "use no memo" is said to the compiler of React by what it has compiled, the runtime of which
        // comes along with the player, and means nothing to a bundle.
        if (warning.code === 'MODULE_LEVEL_DIRECTIVE' && warning.message.includes('"use no memo"')) return;
        warn(warning);
      },
    },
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