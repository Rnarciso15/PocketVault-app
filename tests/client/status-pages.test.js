// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const read = path => readFile(new URL(path, web), "utf8");

test("error and not-found pages are in pt-PT, icon-first and carry no development text", async () => {
    for (const path of ["Components/Pages/Error.razor", "Components/Pages/NotFound.razor"]) {
        const page = await read(path);
        assert.match(page, /class="status-page"/, path);
        assert.match(page, /<h1 id="[a-z-]+-title">/, path);
        assert.match(page, /class="status-action" href="\/vault" data-enhance-nav="false"/, path);
        assert.match(page, /aria-hidden="true"/, path);
        assert.doesNotMatch(page, /Development|ASPNETCORE_ENVIRONMENT|text-danger|\bNot Found\b|\bError\.|\bSorry\b/, path);
        assert.doesNotMatch(page, /\sstyle=/, path);
    }
});

test("offline page no longer mentions HomeCloud, Tailscale or a VPN and keeps its promise about the vault", async () => {
    const page = await read("wwwroot/offline.html");
    assert.doesNotMatch(page, /HomeCloud|Tailscale|VPN|telemóvel/);
    assert.match(page, /Nada do teu cofre/);
    assert.doesNotMatch(page, /<script|<style|\sstyle=/);
});

test("status pages use a white-on-dark-blue primary action and only tokens", async () => {
    const css = (await read("wwwroot/app.css")).replace(/\/\*[\s\S]*?\*\//g, "");
    assert.match(css, /\.status-action,\.offline-retry\{[^}]*background:var\(--accent-fill\)[^}]*color:var\(--on-accent\)/);
    assert.match(css, /prefers-reduced-motion:reduce\)\{\.status-action/);
    assert.doesNotMatch(css, /#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(/);
});

test("service worker refreshes its offline cache for the new page", async () => {
    assert.match(await read("wwwroot/sw.js"), /const CACHE = "pocketvault-offline-v3";/);
});
