// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { webcrypto } from "node:crypto";
import * as headerModule from "../../src/PocketVault.BrowserCore/src/headers/vault-header.js";
import { prepareVaultHeaderForUnlock } from "../../src/PocketVault.BrowserCore/src/headers/vault-header.js";
import { unwrapVaultKey } from "../../src/PocketVault.BrowserCore/src/keys/wrapped-vault-key.js";

if (!globalThis.crypto) Object.defineProperty(globalThis, "crypto", { value: webcrypto });

const vaultId = Uint8Array.from({ length: 16 }, (_, index) => index + 1);

async function syntheticDerive(password, salt) {
    const input = new Uint8Array(password.length + salt.length);
    input.set(password);
    input.set(salt, password.length);
    return new Uint8Array(await crypto.subtle.digest("SHA-256", input));
}

test("new Web vault header can be unlocked with the same password and binds to its vault", async () => {
    assert.equal(typeof headerModule.createInitialVaultHeader, "function");

    const header = await headerModule.createInitialVaultHeader(
        "synthetic-account-password",
        vaultId,
        syntheticDerive
    );

    assert.equal(header.formatVersion, 2);
    assert.equal(header.schemaVersion, 1);
    assert.deepEqual(header.vaultId, vaultId);
    const prepared = prepareVaultHeaderForUnlock(header);
    const passwordBytes = new TextEncoder().encode("synthetic-account-password");
    const masterKey = await syntheticDerive(passwordBytes, header.salt, header.kdfParameters);
    const vaultKey = await unwrapVaultKey(masterKey, prepared.additionalAuthenticatedData, prepared.wrappedVaultKeyEnvelope);

    assert.equal(vaultKey.length, 32);
    assert.notDeepEqual(vaultKey, new Uint8Array(32));
    await assert.rejects(async () => {
        const wrongMasterKey = await syntheticDerive(new TextEncoder().encode("wrong synthetic password"), header.salt);
        await unwrapVaultKey(wrongMasterKey, prepared.additionalAuthenticatedData, prepared.wrappedVaultKeyEnvelope);
    });
});

test("new Web vault header refuses an empty or zero vault identity", async () => {
    assert.equal(typeof headerModule.createInitialVaultHeader, "function");
    await assert.rejects(headerModule.createInitialVaultHeader("synthetic-password", new Uint8Array(16), syntheticDerive));
});
