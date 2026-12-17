// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

async function readJson(relativePath) {
    return JSON.parse(await readFile(path.join(root, relativePath), "utf8"));
}

test("MV3 spike manifest has only local executable contexts and minimum permission", async () => {
    const manifest = await readJson("src/manifest.json");
    assert.equal(manifest.manifest_version, 3);
    assert.deepEqual(manifest.permissions, ["offscreen"]);
    assert.deepEqual(manifest.host_permissions ?? [], []);
    assert.equal(manifest.background.type, "module");
    assert.equal(manifest.action.default_popup, "popup.html");

    const csp = manifest.content_security_policy.extension_pages;
    assert.match(csp, /script-src 'self' 'wasm-unsafe-eval'/);
    assert.match(csp, /worker-src 'self'/);
    assert.match(csp, /object-src 'none'/);
    assert.match(csp, /connect-src 'self'/);
    assert.doesNotMatch(csp, /unsafe-inline|(?<!wasm-)unsafe-eval|https?:|\*/);
});

test("spike requests WORKERS only while creating the packaged offscreen worker context", async () => {
    const serviceWorker = await readFile(path.join(root, "src/service-worker.js"), "utf8");
    assert.match(serviceWorker, /reasons:\s*\[\s*["']WORKERS["']\s*\]/);
    assert.match(serviceWorker, /createDocument\s*\(/);
});

test("packaging and extension modules contain no remote code or string evaluation", async () => {
    const packageBuilder = await readFile(path.join(root, "package.mjs"), "utf8");
    assert.match(packageBuilder, /PocketVault\.BrowserCore/);

    const sources = ["src/service-worker.js", "src/offscreen.js", "src/workers/argon2id-worker.js", "src/popup.js"];
    for (const file of sources) {
        const source = await readFile(path.join(root, file), "utf8");
        assert.doesNotMatch(source, /\beval\s*\(|\bnew\s+Function\s*\(|https?:\/\//);
    }
});
