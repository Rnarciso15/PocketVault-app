// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { deriveMasterKey } from "../../src/PocketVault.Web/Client/security/argon2id-loader.js";
import { kdfAssetErrorMessage } from "../../src/PocketVault.Web/Client/security/kdf-asset-error.js";

test("se o recurso WASM do Argon2id falhar (p. ex. 403), o erro é identificável e a mensagem é clara", async () => {
    const original = globalThis.fetch;
    globalThis.fetch = async () => ({ ok: false, status: 403 });
    try {
        await assert.rejects(() => deriveMasterKey(new Uint8Array(8).fill(1), new Uint8Array(16), { memoryKiB: 65536, iterations: 1, parallelism: 1 }), error => {
            assert.equal(error.name, "KdfAssetLoadError");
            assert.match(kdfAssetErrorMessage(error), /módulo de segurança/);
            assert.doesNotMatch(kdfAssetErrorMessage(error), /403|wasm/i, "sem detalhes técnicos para o utilizador");
            return true;
        });
    } finally { globalThis.fetch = original; }
    assert.equal(kdfAssetErrorMessage(new Error("outro")), null);
});

test("o desbloqueio usa a mensagem do módulo em falta tanto no cofre local como na conta", async () => {
    const page = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.match(page, /kdfAssetErrorMessage\(error\)/);
});
