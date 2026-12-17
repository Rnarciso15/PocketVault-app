// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { readFile } from "node:fs/promises";
import { bytesToGigabytes, gigabytesToBytes } from "../../src/PocketVault.Web/Client/admin/invites.js";

const source = () => readFile(new URL("../../src/PocketVault.Web/Client/admin/invites.js", import.meta.url), "utf8");

test("storage ceilings convert between GB (1 GB = 1 000 000 000 bytes) and bytes without drifting", () => {
    assert.equal(gigabytesToBytes(50), 50_000_000_000);
    assert.equal(bytesToGigabytes(50_000_000_000), 50);
    assert.equal(gigabytesToBytes("0.5"), 500_000_000);
    assert.equal(bytesToGigabytes(66), 0);
});

test("the admin limit controls expose the academic maximums", async () => {
    const text = await source();
    assert.match(text, /max:\s*25/);
    assert.match(text, /max:\s*15/);
});

test("the one-time link is never persisted, never rendered as HTML and the code stays out of storage", async () => {
    const text = await source();
    assert.doesNotMatch(text, /innerHTML|insertAdjacentHTML|localStorage|sessionStorage|indexedDB|console\./);
    assert.match(text, /link = null/);
});

test("invitation, revoke and resend calls use the administrative API with idempotency only for creation", async () => {
    const text = await source();
    assert.match(text, /request\("\/beta\/invites", "POST", body, true\)/);
    assert.match(text, /\/revoke`, "POST", \{\}\)/);
    assert.match(text, /\/resend`, "POST", \{ delivery: "email", email \}, true\)/);
});
