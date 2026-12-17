// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

async function readManifest() {
    return JSON.parse(await readFile(path.join(root, "manifest.json"), "utf8"));
}

test("production manifest uses a local MV3 module worker and popup", async () => {
    const manifest = await readManifest();
    assert.equal(manifest.manifest_version, 3);
    assert.deepEqual(manifest.background, { service_worker: "worker/index.js", type: "module" });
    assert.equal(manifest.action.default_popup, "popup/index.html");
});

test("manifest source template has no pre-granted host access", async () => {
    const manifest = await readManifest();
    assert.deepEqual(manifest.permissions, ["storage", "identity", "offscreen", "activeTab", "scripting"]);
    assert.deepEqual(manifest.optional_permissions, ["clipboardWrite"]);
    assert.deepEqual(manifest.host_permissions ?? [], []);
    assert.equal("content_scripts" in manifest, false);
});

test("molde: só permissões de host opcionais (https e loopback de ensaio) e dois recursos acessíveis (barra e menu do ícone)", async () => {
    const manifest = await readManifest();
    const hosts = ["https://*/*", "http://localhost/*", "http://127.0.0.1/*"];
    assert.deepEqual(manifest.optional_host_permissions, hosts);
    assert.deepEqual(manifest.web_accessible_resources, [{ resources: ["save-prompt/bar.html", "inline/menu.html"], matches: hosts }]);
    for (const pattern of [...manifest.optional_host_permissions, ...manifest.web_accessible_resources[0].matches]) {
        assert.doesNotMatch(pattern, /<all_urls>|^\*:|^http:\/\/\*|^file:/);
    }
    assert.deepEqual(manifest.host_permissions ?? [], []);
    assert.equal(manifest.externally_connectable, undefined, "sem externally_connectable: a página não fala com a extensão");
});

test("manifest source template keeps CSP restrictive until build binds an exact origin", async () => {
    const manifest = await readManifest();
    const csp = manifest.content_security_policy.extension_pages;
    assert.match(csp, /script-src 'self' 'wasm-unsafe-eval'/);
    assert.match(csp, /worker-src 'self'/);
    assert.match(csp, /connect-src 'self'(?:;|$)/);
    assert.match(csp, /object-src 'none'/);
    assert.match(csp, /base-uri 'none'/);
    assert.match(csp, /form-action 'none'/);
    assert.doesNotMatch(csp, /unsafe-inline|(?<!wasm-)unsafe-eval|https?:|\*/);
});
