// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createAutofillService } from "../src/worker/autofill-service.js";

const extensionId = "abcdefghijklmnopabcdefghijklmnop";
const entryId = "123e4567-e89b-12d3-a456-426614174000";

function setup({ pageUrl = "https://example.com/login", unlocked = true, listPage, onCredential } = {}) {
    let tab = { id: 7, url: pageUrl };
    let generation = 3;
    const sent = [];
    const service = createAutofillService({
        tabs: { async query() { return [tab]; } },
        scripting: { async executeScript() { throw new Error("copy must not inject a content script"); } },
        runtime: { id: extensionId },
        getGeneration: () => generation,
        getVaultStatus: async () => ({ vaultStatus: unlocked ? "UNLOCKED" : "LOCKED", generation }),
        listVaults: async () => [{ vaultId: "vault-a" }],
        listVaultEntryPage: async (vaultId, cursor, options) => listPage ? listPage(vaultId, cursor, options) : {
            entries: [{ entryId, envelope: "opaque-envelope" }], nextAfter: null, responseBytes: 128
        },
        sendOffscreen: async (type, fields) => {
            sent.push({ type, fields });
            if (type === "PREPARE_CREDENTIAL_PASSWORD_COPY") {
                onCredential?.({ tab, setTab: value => { tab = value; }, setGeneration: value => { generation = value; } });
                return { type: "CREDENTIAL_COPY_PREPARED", operationId: fields.operationId, generation: fields.generation };
            }
            if (type === "COMMIT_CREDENTIAL_PASSWORD_COPY") return { type: "CREDENTIAL_COPIED", operationId: fields.operationId, generation: fields.generation };
            if (type === "CANCEL_CREDENTIAL_PASSWORD_COPY") return { type: "VAULT_LOCKED", state: "LOCKED", generation: fields.generation };
            throw new Error("unexpected offscreen operation");
        },
        limits: { maxPages: 8, maxBytes: 4096, deadlineMs: 1000, maxConcurrent: 2 }
    });
    return { service, sent, setTab(value) { tab = value; }, setGeneration(value) { generation = value; } };
}

test("password copy delegates one selected HTTPS credential to offscreen without returning plaintext", async () => {
    const context = setup();
    assert.equal(typeof context.service.copyCredentialPassword, "function", "explicit copy operation exists");
    const result = await context.service.copyCredentialPassword("vault-a", entryId);
    assert.equal(result.state, "COPIED");
    assert.equal(Object.hasOwn(result, "password"), false, "plaintext never returns to popup or worker response");
    assert.deepEqual(context.sent.map(item => item.type), ["PREPARE_CREDENTIAL_PASSWORD_COPY", "COMMIT_CREDENTIAL_PASSWORD_COPY"]);
    assert.equal(context.sent[0].fields.entryId, entryId);
    assert.equal("password" in context.sent[0].fields, false);
    assert.equal("password" in context.sent[1].fields, false);
});

test("password copy refuses locked or non-HTTPS contexts before reading entries", async () => {
    const locked = setup({ unlocked: false });
    const unsupported = setup({ pageUrl: "http://example.com/login" });
    assert.equal((await locked.service.copyCredentialPassword("vault-a", entryId)).state, "LOCKED");
    assert.equal((await unsupported.service.copyCredentialPassword("vault-a", entryId)).state, "UNSUPPORTED_PAGE");
    assert.deepEqual(locked.sent, []);
    assert.deepEqual(unsupported.sent, []);
});

test("password copy invalidates if the active tab changes before clipboard commit", async () => {
    const context = setup({ onCredential: state => state.setTab({ id: 8, url: "https://example.com/login" }) });
    const result = await context.service.copyCredentialPassword("vault-a", entryId);
    assert.equal(result.state, "STALE");
    assert.equal(Object.hasOwn(result, "password"), false);
    assert.equal(context.sent.some(item => item.type === "COMMIT_CREDENTIAL_PASSWORD_COPY"), false);
});

test("password copy invalidates if the vault generation changes before clipboard commit", async () => {
    const context = setup({ onCredential: state => state.setGeneration(4) });
    const result = await context.service.copyCredentialPassword("vault-a", entryId);
    assert.equal(result.state, "STALE");
    assert.equal(Object.hasOwn(result, "password"), false);
    assert.equal(context.sent.some(item => item.type === "COMMIT_CREDENTIAL_PASSWORD_COPY"), false);
});

test("password copy preserves explicit subdomain consent at the final BrowserCore lookup", async () => {
    const context = setup();
    const result = await context.service.copyCredentialPassword("vault-a", entryId, true);
    assert.equal(result.state, "COPIED");
    assert.equal(context.sent[0].fields.allowSubdomains, true);
});
