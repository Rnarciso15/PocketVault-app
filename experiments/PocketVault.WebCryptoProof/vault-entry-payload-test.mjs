// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";

const {
    decodeVaultEntryPayload
} = await import(
    "../../src/PocketVault.BrowserCore/src/records/vault-entry-payload.js"
);

const encoder = new TextEncoder();

const ENTRY_ID = Uint8Array.from([
    0x11, 0x22, 0x33, 0x44,
    0x55, 0x66,
    0x77, 0x88,
    0x99, 0xaa,
    0xbb, 0xcc, 0xdd, 0xee, 0xff, 0x00
]);

function payload(overrides = {}) {
    return {
        id: "11223344-5566-7788-99aa-bbccddeeff00",
        name: "Browser interoperability",
        username: "synthetic@example.test",
        password: "Synthetic-Password-123!",
        url: "https://example.test",
        notes: "PocketVault browser interoperability fixture",
        category: "Interop",
        tags: ["browser", "synthetic"],
        isFavorite: true,
        pad: "   ",
        ...overrides
    };
}

function decode(value, entryId = ENTRY_ID) {
    return decodeVaultEntryPayload(
        encoder.encode(JSON.stringify(value)),
        entryId
    );
}

function expectReject(name, action) {
    assert.throws(action);
    console.log(`PASS reject: ${name}`);
}

const valid = decode(payload());

assert.equal(
    valid.id,
    "11223344-5566-7788-99aa-bbccddeeff00"
);

assert.equal(
    valid.name,
    "Browser interoperability"
);

assert.equal(
    valid.username,
    "synthetic@example.test"
);

assert.equal(
    valid.password,
    "Synthetic-Password-123!"
);

assert.equal(
    valid.url,
    "https://example.test"
);

assert.equal(
    valid.notes,
    "PocketVault browser interoperability fixture"
);

assert.equal(valid.category, "Interop");

assert.deepEqual(
    valid.tags,
    ["browser", "synthetic"]
);

assert.equal(valid.isFavorite, true);

console.log(
    "PASS: valid PocketVault VaultEntry payload."
);

const optional = payload();

delete optional.category;
delete optional.tags;
delete optional.pad;

const optionalDecoded = decode(optional);

assert.equal(optionalDecoded.category, null);
assert.deepEqual(optionalDecoded.tags, []);

console.log(
    "PASS: Desktop-compatible optional fields."
);

const withoutFavorite = payload();
delete withoutFavorite.isFavorite;

const defaultFavorite = decode(withoutFavorite);

assert.equal(
    defaultFavorite.isFavorite,
    false
);

console.log(
    "PASS: missing isFavorite defaults to false like Desktop."
);

const additive = decode(
    payload({
        futureProperty: {
            version: 2
        }
    })
);

assert.equal(
    additive.name,
    "Browser interoperability"
);

console.log(
    "PASS: unknown additive properties are ignored."
);

expectReject(
    "invalid UTF-8",
    () => decodeVaultEntryPayload(
        Uint8Array.from([0xc3, 0x28]),
        ENTRY_ID
    )
);

expectReject(
    "invalid JSON",
    () => decodeVaultEntryPayload(
        encoder.encode("{"),
        ENTRY_ID
    )
);

expectReject(
    "JSON root is array",
    () => decodeVaultEntryPayload(
        encoder.encode("[]"),
        ENTRY_ID
    )
);

expectReject(
    "wrong EntryId",
    () => decode(
        payload({
            id: "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"
        })
    )
);

expectReject(
    "empty expected EntryId",
    () => decode(
        payload(),
        new Uint8Array(16)
    )
);

expectReject(
    "missing name",
    () => {
        const value = payload();
        delete value.name;
        decode(value);
    }
);

expectReject(
    "blank name",
    () => decode(
        payload({
            name: "   "
        })
    )
);

expectReject(
    "U+0085 whitespace-only name like Desktop",
    () => decode(
        payload({
            name: "\u0085"
        })
    )
);

const bomName = decode(
    payload({
        name: "\uFEFF"
    })
);

assert.equal(
    bomName.name,
    "\uFEFF"
);

console.log(
    "PASS: U+FEFF name is accepted like Desktop."
);

expectReject(
    "U+0085 whitespace-only tag like Desktop",
    () => decode(
        payload({
            tags: ["\u0085"]
        })
    )
);

const bomTag = decode(
    payload({
        tags: ["\uFEFF"]
    })
);

assert.deepEqual(
    bomTag.tags,
    ["\uFEFF"]
);

console.log(
    "PASS: U+FEFF tag is accepted like Desktop."
);

expectReject(
    "name over limit",
    () => decode(
        payload({
            name: "x".repeat(513)
        })
    )
);

expectReject(
    "username over limit",
    () => decode(
        payload({
            username: "x".repeat(2049)
        })
    )
);

expectReject(
    "password over limit",
    () => decode(
        payload({
            password: "x".repeat(4097)
        })
    )
);

expectReject(
    "url over limit",
    () => decode(
        payload({
            url: "x".repeat(4097)
        })
    )
);

expectReject(
    "notes over limit",
    () => decode(
        payload({
            notes: "x".repeat(65537)
        })
    )
);

expectReject(
    "category over limit",
    () => decode(
        payload({
            category: "x".repeat(513)
        })
    )
);

expectReject(
    "too many tags",
    () => decode(
        payload({
            tags: Array.from(
                { length: 129 },
                (_, index) => `tag-${index}`
            )
        })
    )
);

expectReject(
    "blank tag",
    () => decode(
        payload({
            tags: ["browser", "   "]
        })
    )
);

expectReject(
    "tag over limit",
    () => decode(
        payload({
            tags: ["x".repeat(257)]
        })
    )
);

expectReject(
    "null favorite",
    () => decode(
        payload({
            isFavorite: null
        })
    )
);

expectReject(
    "invalid favorite type",
    () => decode(
        payload({
            isFavorite: "true"
        })
    )
);

console.log(
    "PASS: production VaultEntry payload decoder is fail-closed."
);
