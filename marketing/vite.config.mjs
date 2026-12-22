// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { defineConfig } from 'vite';
import { resolve } from 'node:path';
import { cpSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';

const root = import.meta.dirname;
const policy = readFileSync(resolve(root, 'web.config'), 'utf8').match(/name="Content-Security-Policy" value="([^"]+)"/)[1];
export default defineConfig({
  root,
  publicDir: false,
  plugins: [{
    name: 'pocketvault-static-files',
    configurePreviewServer(server) {
      server.middlewares.use((request, response, next) => {
        const pathname = new URL(request.url, 'http://localhost').pathname;
        const formPage = /^\/(?:en\/)?(?:feedback|support)(?:\/|$)/.test(pathname);
        response.setHeader('Content-Security-Policy', formPage ? policy.replace("connect-src 'none'", "connect-src 'self'").replace("form-action 'none'", "form-action 'self'") : policy);
        response.setHeader('Cache-Control', /^\/assets\/[\w.-]+-[\w-]{8}\.(js|css|webp|png)$/.test(pathname)
          ? 'public, max-age=31536000, immutable' : 'no-cache');
        next();
      });
    },
    writeBundle(_options, bundle) {
      const dist = resolve(root, 'dist');
      mkdirSync(resolve(dist, 'assets/showcase'), { recursive: true });
      mkdirSync(resolve(dist, '.well-known'), { recursive: true });
      for (const file of ['robots.txt', 'sitemap.xml', 'google7d8a0693b2fb27d5.html', '.well-known/security.txt', 'assets/favicon.png', 'assets/logo-social.png',
        'assets/showcase/desktop-create-vault.png', 'assets/showcase/desktop-entries-1440.webp', 'assets/showcase/desktop-folders-1440.webp', 'assets/showcase/desktop-entries.png', 'assets/showcase/desktop-folders.png', 'assets/showcase/desktop-notes.png']) {
        cpSync(resolve(root, file), resolve(dist, file));
      }
      // Apenas nomes com hash recebem cache imutável; HTML e URLs estáveis são revalidados.
      const locations = Object.keys(bundle).filter(name => name.startsWith('assets/')).map(name =>
        `<location path="${name}"><system.webServer><httpProtocol><customHeaders><remove name="Cache-Control"/><add name="Cache-Control" value="public, max-age=31536000, immutable"/></customHeaders></httpProtocol></system.webServer></location>`).join('\n');
      const config = readFileSync(resolve(root, 'web.config'), 'utf8');
      const formLocations = ['feedback', 'support', 'en/feedback', 'en/support'].map(route => `<location path="${route}"><system.webServer><httpProtocol><customHeaders><remove name="Content-Security-Policy"/><add name="Content-Security-Policy" value="${policy.replace("connect-src 'none'", "connect-src 'self'").replace("form-action 'none'", "form-action 'self'")}"/></customHeaders></httpProtocol></system.webServer></location>`).join('\n');
      writeFileSync(resolve(dist, 'web.config'), config.replace('</configuration>', `${locations}\n${formLocations}\n</configuration>`));
    }
  }],
  build: {
    outDir: 'dist',
    assetsInlineLimit: 0,
    modulePreload: { polyfill: false },
    sourcemap: false,
    minify: true,
    cssMinify: true,
    rolldownOptions: { input: { pt: resolve(root, 'index.html'), en: resolve(root, 'en/index.html'), ...Object.fromEntries(['feedback', 'support', 'guide', 'trust', 'privacidade', 'privacy', 'termos', 'terms', 'cookies', 'en/feedback', 'en/support', 'en/guide', 'en/trust', 'en/cookies', 'extension', 'en/extension'].map(route => [route.replace('/', '-'), resolve(root, route, 'index.html')])) } }
  }
});
