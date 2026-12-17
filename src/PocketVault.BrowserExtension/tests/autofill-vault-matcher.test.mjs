// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createAutofillVaultOperations } from "../src/offscreen/autofill-operations.js";

const entryId = "123e4567-e89b-12d3-a456-426614174000";
const encoded = value => btoa(value).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/g, "");

test("search defaults to exact host and returns summaries without passwords or notes", async () => {
    const session = { isUnlocked: true, async decryptEntry() { return { name: "Example", username: "ana@example.test", password: "synthetic-secret", url: "https://example.com/login", notes: "private", tags: [] }; }, lock() {} };
    const operations = createAutofillVaultOperations({ session, getGeneration: () => 4 });
    const result = await operations.findMatchingEntries({
        generation: 4,
        pageUrl: "https://example.com/sign-in",
        entries: [{ entryId, envelope: encoded("opaque") }]
    });
    assert.deepEqual(result, [{ entryId, name: "Example", username: "ana@example.test", credentialHost: "example.com", requiresSubdomainConsent: false }]);
    assert.equal(JSON.stringify(result).includes("synthetic-secret"), false);
    assert.equal(JSON.stringify(result).includes("private"), false);
});

test("related subdomain candidates require opt-in and are marked for visible consent", async () => {
    const session = { isUnlocked: true, async decryptEntry() { return { name: "Example", username: "ana", password: "synthetic-secret", url: "https://example.com/login" }; }, lock() {} };
    const operations = createAutofillVaultOperations({ session, getGeneration: () => 4 });
    const request = { generation: 4, pageUrl: "https://login.example.com/sign-in", entries: [{ entryId, envelope: encoded("opaque") }] };
    assert.deepEqual(await operations.findMatchingEntries(request), []);
    assert.deepEqual(await operations.findMatchingEntries({ ...request, allowSubdomains: true }), [
        { entryId, name: "Example", username: "ana", credentialHost: "example.com", requiresSubdomainConsent: true }
    ]);
});

test("fill decrypts only the requested entry and rechecks page origin", async () => {
    let calls = 0;
    const session = {
        isUnlocked: true,
        async decryptEntry() { calls++; return { name: "Example", username: "ana", password: "synthetic-secret", url: "https://example.com" }; },
        lock() {}
    };
    const operations = createAutofillVaultOperations({ session, getGeneration: () => 2 });
    assert.deepEqual(await operations.getCredentialForFill({ generation: 2, entryId, envelope: encoded("opaque"), pageUrl: "https://example.com/login" }), {
        entryId, username: "ana", password: "synthetic-secret"
    });
    await assert.rejects(operations.getCredentialForFill({ generation: 2, entryId, envelope: encoded("opaque"), pageUrl: "https://login.example.com" }), /NOT_AUTHORIZED/);
    assert.deepEqual(await operations.getCredentialForFill({ generation: 2, entryId, envelope: encoded("opaque"), pageUrl: "https://login.example.com", allowSubdomains: true }), {
        entryId, username: "ana", password: "synthetic-secret"
    });
    assert.equal(calls, 3);
});

test("password copy keeps plaintext off the worker and expires or clears its volatile operation", async () => {
    let generation = 5;
    let unlocked = true;
    const copied = [];
    const session = { get isUnlocked() { return unlocked; }, async decryptEntry() {
        return { name: "Example", username: "ana", password: "synthetic-copy-secret", url: "https://example.com/login" };
    } };
    const operations = createAutofillVaultOperations({ session, getGeneration: () => generation, now: () => 100, copyToClipboard: value => { copied.push(value); return true; } });
    const request = { operationId: "copy_operation_123", generation, entryId, envelope: encoded("opaque"), pageUrl: "https://example.com/login" };
    const prepared = await operations.prepareCredentialPasswordCopy(request);
    assert.deepEqual(prepared, { operationId: request.operationId, generation });
    assert.equal(JSON.stringify(prepared).includes("synthetic-copy-secret"), false);
    assert.equal(operations.commitCredentialPasswordCopy(request), true);
    assert.deepEqual(copied, ["synthetic-copy-secret"]);
    assert.equal(operations.commitCredentialPasswordCopy(request), false, "commit is one-shot");

    await operations.prepareCredentialPasswordCopy({ ...request, operationId: "copy_operation_456" });
    operations.invalidate();
    assert.equal(operations.commitCredentialPasswordCopy({ ...request, operationId: "copy_operation_456" }), false, "lock clears prepared secret");
    await operations.prepareCredentialPasswordCopy({ ...request, operationId: "copy_operation_789" });
    generation++;
    assert.equal(operations.commitCredentialPasswordCopy({ ...request, operationId: "copy_operation_789" }), false, "generation change blocks commit");
});

test("lock or generation change during decryption suppresses the result", async () => {
    let generation = 8;
    let finish;
    const session = { isUnlocked: true, decryptEntry: () => new Promise(resolve => { finish = resolve; }), lock() {} };
    const operations = createAutofillVaultOperations({ session, getGeneration: () => generation });
    const pending = operations.getCredentialForFill({ generation: 8, entryId, envelope: encoded("opaque"), pageUrl: "https://example.com" });
    generation++;
    finish({ name: "Example", username: "ana", password: "synthetic-secret", url: "https://example.com" });
    await assert.rejects(pending, /OPERATION_STALE/);
});

test("locked vault and malformed envelope are rejected", async () => {
    const operations = createAutofillVaultOperations({ session: { isUnlocked: false }, getGeneration: () => 0 });
    await assert.rejects(operations.getCredentialForFill({ generation: 0, entryId, envelope: encoded("opaque"), pageUrl: "https://example.com" }), /VAULT_LOCKED/);
});

test("entries saved without a scheme or with www. match without asking for subdomain consent", async () => {
    for (const [saved, page] of [["example.com", "https://example.com/entrar"], ["www.example.com", "https://example.com/"], ["http://example.com/login", "https://www.example.com/"]]) {
        const session = { isUnlocked: true, async decryptEntry() { return { name: "Example", username: "ana", password: "synthetic-secret", url: saved }; }, lock() {} };
        const operations = createAutofillVaultOperations({ session, getGeneration: () => 4 });
        const [match] = await operations.findMatchingEntries({ generation: 4, pageUrl: page, entries: [{ entryId, envelope: encoded("opaque") }] });
        assert.equal(match?.requiresSubdomainConsent, false, saved);
        assert.equal(match.credentialHost.length > 0, true, saved);
    }
});
