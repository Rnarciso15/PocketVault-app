// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// A interface de partilha respeita a CSP restritiva e nunca injeta HTML de contas alheias (ADR-0100).
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const read = path => readFile(new URL(path, import.meta.url), "utf8");

test("the sharing UI builds the DOM programmatically with no HTML injection, inline style/script or dynamic code", async () => {
    for (const file of ["../../src/PocketVault.Web/Client/ui/sharing-ui.js", "../../src/PocketVault.Web/Client/security/sharing-client.js"]) {
        const text = await read(file);
        assert.doesNotMatch(text, /innerHTML|outerHTML|insertAdjacentHTML|document\.write|eval\(|new Function|setAttribute\(["']style|\.style\.|console\./, file);
        assert.doesNotMatch(text, /localStorage\.setItem|sessionStorage|indexedDB|Math\.random/, file);
    }
});

test("both languages define exactly the same texts and error codes", async () => {
    const text = await read("../../src/PocketVault.Web/Client/ui/sharing-ui.js");
    const { createSharingUi } = await import("../../src/PocketVault.Web/Client/ui/sharing-ui.js");
    assert.equal(typeof createSharingUi, "function");
    const block = name => [...text.slice(text.indexOf(`    ${name}: {`)).split("\n    },")[0].matchAll(/^\s{8}([a-zA-Z]+):/gm)].map(match => match[1]);
    assert.deepEqual(block("en"), block("pt"));
    const errors = name => [...new Set([...text.slice(text.indexOf(`    ${name}: {`)).split("errors: {")[1].split("}")[0].matchAll(/"([a-z-]+)":|\b(self):/g)].map(match => match[1] ?? match[2]))].sort();
    assert.deepEqual(errors("en"), errors("pt"));
});

test("the stylesheet only uses design-system tokens for colours and is linked by the app shell", async () => {
    const css = await read("../../src/PocketVault.Web/wwwroot/css/sharing.css");
    assert.doesNotMatch(css, /#[0-9a-fA-F]{3,8}\b|rgb\(|hsl\(/);
    assert.match(await read("../../src/PocketVault.Web/Components/App.razor"), /css\/sharing\.css/);
});

test("the vault page renders the sharing controls only when the server flag is on", async () => {
    const razor = await read("../../src/PocketVault.Web/Components/Pages/Vault.razor");
    assert.match(razor, /private bool SharingEnabled => Configuration\.GetValue<bool>\("PocketVault:Sharing:Enabled"\) && !IsLocalRoute && !IsDemoRoute;/);
    assert.match(razor, /@if \(SharingEnabled\)\s*\{\s*<button[^>]*data-vault-entry-share/);
    assert.match(razor, /@if \(SharingEnabled\)\s*\{\s*<button[^>]*data-vault-shares-open/);
});
