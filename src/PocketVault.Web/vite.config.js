// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// The browser code of PocketVault Web. Sources live in Client/, outside wwwroot, so they are never
// served as they are; the build writes content-hashed files to wwwroot/dist and a manifest that
// ClientScripts.razor reads to emit the <script> tags.
//
// There is deliberately no Vite dev server: its hot reload needs inline scripts and a WebSocket to
// another origin, and the Content-Security-Policy allows neither. Use `npm run watch` next to the
// ASP.NET host instead.
import { defineConfig } from "vite";
import { fileURLToPath } from "node:url";

// A referência npm local a BrowserCore resolve para os módulos canónicos e entra no mesmo bundle.
// O caminho público dos WASM continua a ser fornecido exclusivamente pelo adaptador Web.

const here = relative => fileURLToPath(new URL(relative, import.meta.url));

export default defineConfig({
    root: here("./Client"),
    publicDir: false,
    base: "/dist/",
    build: {
        outDir: here("./wwwroot/dist"),
        emptyOutDir: true,
        manifest: true,
        // The polyfill would be an inline <script>, which script-src 'self' refuses.
        modulePreload: { polyfill: false },
        sourcemap: false,
        target: "es2022",
        rollupOptions: {
            input: {
                vault: here("./Client/entries/vault.js"),
                account: here("./Client/entries/account.js"),
                admin: here("./Client/entries/admin.js")
            },
            output: {
                // Licence notices survive minification. GSAP's licence forbids removing its
                // proprietary notice, and the minifier drops every comment by default: the first
                // build shipped GSAP without it. DesignDependencyTests checks the bundle for it.
                comments: { legal: true, annotation: false, jsdoc: false }
            }
        }
    }
});
