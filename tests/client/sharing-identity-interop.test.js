// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import * as identities from "../../src/PocketVault.BrowserCore/src/sharing/sharing-identity.js";

const fixture = JSON.parse(readFileSync(new URL("./fixtures/sharing-identity-interop-v1.json", import.meta.url), "utf8"));
const bytes = hex => Uint8Array.from(Buffer.from(hex, "hex"));
const publicOf = i => ({ accountId: i.accountId, keyVersion: i.keyVersion, signingPublicKey: bytes(i.signingPublic), encapsulationPublicKey: bytes(i.encapsulationPublic), selfSignature: bytes(i.selfSignature) });
const wrapKey = async () => identities.deriveSharingWrapKey(await crypto.subtle.importKey("raw", bytes(fixture.vaultKey), "HKDF", false, ["deriveKey"]), fixture.a.accountId);

test("the identity blob wrapped by C# is recovered by JavaScript with the same derived key", async () => {
    assert.ok(fixture.csToJs, "run the C# interop test with POCKETVAULT_REGENERATE_SHARING_INTEROP=1 to produce csToJs");
    const recovered = await identities.unwrapIdentity(bytes(fixture.csToJs.wrappedA), await wrapKey(), publicOf(fixture.a));
    assert.deepEqual(Buffer.from(recovered.signing.privateKey).toString("hex"), fixture.a.signingPrivate);
    assert.deepEqual(Buffer.from(recovered.encapsulation.privateKey).toString("hex"), fixture.a.encapsulationPrivate);
});

test("the JavaScript values the C# side checks are stable for the committed vector", async () => {
    const a = publicOf(fixture.a), b = publicOf(fixture.b);
    assert.equal(Buffer.from(await identities.fingerprint(a)).toString("hex"), fixture.expected.fingerprintA);
    assert.equal(await identities.contactCode(a), fixture.expected.contactCodeA);
    assert.equal(await identities.safetyNumber(a, b), fixture.expected.safetyNumberAB);
    assert.equal(await identities.safetyNumber(b, a), fixture.expected.safetyNumberBA);
    assert.equal(await identities.verifySelfCertification(a), true);
});
