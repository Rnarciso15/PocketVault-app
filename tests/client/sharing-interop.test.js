// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Interoperabilidade JS<->C# (ADR-0100): vetor sintético em tests/client/fixtures; o C# valida a metade `jsToCs`.
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import * as envelope from "../../src/PocketVault.BrowserCore/src/sharing/share-envelope.js";

const fixture = JSON.parse(await readFile(new URL("./fixtures/sharing-interop-v1.json", import.meta.url), "utf8"));
const hex = text => Uint8Array.from(text.match(/../g) ?? [], pair => parseInt(pair, 16));
const toEnvelope = (part, ownerAccountId = fixture.ids.owner) => ({
    format: part.format, shareId: part.shareId, ownerAccountId, recipientAccountId: fixture.ids.recipient, itemType: part.itemType, itemVersion: part.itemVersion, ownerKeyVersion: part.ownerKeyVersion, recipientKeyVersion: part.recipientKeyVersion, expiresUnix: part.expiresUnix,
    enc: hex(part.enc), wrappedItemKey: hex(part.wrappedItemKey), nonce: hex(part.nonce), payload: hex(part.payload), signature: hex(part.signature)
});
const options = (overrides = {}) => ({
    expectedRecipient: fixture.ids.recipient, recipientPrivateKey: hex(fixture.recipient.encapsulationPrivate),
    recipientPublicKey: hex(fixture.recipient.encapsulationPublic), senderSigningPublicKey: hex(fixture.owner.signingPublic), ...overrides
});
const flip = (bytes, index = 0) => { const copy = bytes.slice(); copy[index] ^= 1; return copy; };

test("an envelope sealed by C# opens in JavaScript with the exact binary layout", async () => {
    assert.ok(fixture.csToJs, "run the C# interop test with POCKETVAULT_REGENERATE_SHARING_INTEROP=1 to produce csToJs");
    const e = toEnvelope(fixture.csToJs);
    assert.equal(e.format, 2);
    assert.equal(e.enc.length, 65);
    assert.equal(e.wrappedItemKey.length, 48);
    assert.equal(e.nonce.length, 12);
    assert.equal(e.signature.length, 64);
    assert.equal(new TextDecoder().decode(await envelope.open(e, options())), fixture.plaintext);
});

test("an envelope sealed by JavaScript matches the committed vector that C# opens", async () => {
    const e = toEnvelope(fixture.jsToCs);
    assert.equal(new TextDecoder().decode(await envelope.open(e, options())), fixture.plaintext);
});

test("tampered, mis-addressed or incompatible-version envelopes from either side are rejected", async () => {
    for (const side of ["jsToCs", "csToJs"]) {
        const e = toEnvelope(fixture[side]);
        const bad = [
            { ...e, payload: flip(e.payload) }, { ...e, wrappedItemKey: flip(e.wrappedItemKey) }, { ...e, enc: flip(e.enc, 5) }, { ...e, nonce: flip(e.nonce) },
            { ...e, signature: flip(e.signature) }, { ...e, format: 3 }, { ...e, format: 1 }, { ...e, format: 0 }, { ...e, itemVersion: e.itemVersion + 1 }, { ...e, ownerKeyVersion: e.ownerKeyVersion + 1 }, { ...e, recipientKeyVersion: e.recipientKeyVersion + 1 }, { ...e, expiresUnix: e.expiresUnix + 86400 }, { ...e, expiresUnix: 0 }, { ...e, itemType: 2 },
            { ...e, shareId: "00000000-0000-4000-8000-000000000001" }, { ...e, ownerAccountId: "00000000-0000-4000-8000-000000000002" }
        ];
        for (const candidate of bad) await assert.rejects(() => envelope.open(candidate, options()), envelope.ShareEnvelopeError, `${side} must reject`);
        await assert.rejects(() => envelope.open(e, options({ expectedRecipient: "00000000-0000-4000-8000-000000000003" })), envelope.ShareEnvelopeError);
    }
});

test("the fixture holds only synthetic data", () => {
    assert.match(fixture.plaintext, /NOT-A-REAL-SECRET/);
    assert.match(fixture.description, /sintético/);
});
