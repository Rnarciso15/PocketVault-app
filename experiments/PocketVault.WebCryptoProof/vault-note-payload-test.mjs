// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { decodeVaultNotePayload } from "../../src/PocketVault.BrowserCore/src/records/vault-note-payload.js";

const encoder = new TextEncoder();
const NOTE_ID = Uint8Array.from([0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff, 0x00]);

function payload(overrides = {}) {
    return {
        id: "11223344-5566-7788-99aa-bbccddeeff00",
        title: "Synthetic Note",
        content: "# Synthetic\n\nMarkdown only.",
        category: null,
        createdUtc: 1700000000000,
        updatedUtc: 1700000001000,
        pad: " ".repeat(16),
        ...overrides
    };
}

function decode(value, id = NOTE_ID) {
    return decodeVaultNotePayload(encoder.encode(JSON.stringify(value)), id);
}

const valid = decode(payload());
assert.equal(valid.title, "Synthetic Note");
assert.equal(valid.content, "# Synthetic\n\nMarkdown only.");
assert.equal(valid.category, null);
assert.equal("revision" in valid, false);

for (const [name, action] of [
    ["unexpected property", () => decode(payload({ revision: 1 }))],
    ["wrong id", () => decode(payload({ id: "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee" }))],
    ["blank title", () => decode(payload({ title: "\u0085" }))],
    ["title limit", () => decode(payload({ title: "x".repeat(201) }))],
    ["content limit", () => decode(payload({ content: "x".repeat((256 * 1024) + 1) }))],
    ["category limit", () => decode(payload({ category: "x".repeat(101) }))],
    ["bad date", () => decode(payload({ createdUtc: 1.5 }))],
    ["bad padding", () => decode(payload({ pad: 1 }))],
    ["missing padding", () => { const value = payload(); delete value.pad; decode(value); }],
    ["invalid utf8", () => decodeVaultNotePayload(Uint8Array.of(0xc3, 0x28), NOTE_ID)]
]) {
    assert.throws(action, name);
}

NOTE_ID.fill(0);
console.log("VaultNote payload tests passed.");
