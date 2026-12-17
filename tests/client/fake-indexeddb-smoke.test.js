// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";

const requireWebPackage = createRequire(new URL("../../src/PocketVault.Web/package.json", import.meta.url));

test("test-only fake IndexedDB opens a disposable database", async () => {
    const { indexedDB } = requireWebPackage("fake-indexeddb");
    const name = `PocketVault.Test.${crypto.randomUUID()}`;
    const request = indexedDB.open(name, 1);
    request.onupgradeneeded = () => request.result.createObjectStore("probe");
    const db = await new Promise((resolve, reject) => {
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
    });
    assert.ok(db.objectStoreNames.contains("probe"));
    db.close();
    await new Promise((resolve, reject) => {
        const deletion = indexedDB.deleteDatabase(name);
        deletion.onsuccess = resolve;
        deletion.onerror = () => reject(deletion.error);
    });
});
