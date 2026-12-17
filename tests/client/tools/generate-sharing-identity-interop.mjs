// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera a parte JavaScript do vetor de interoperabilidade da identidade de partilha (ADR-0100). Dados exclusivamente sintéticos.
// Regenerar invalida `csToJs`: corre depois o teste C# com POCKETVAULT_REGENERATE_SHARING_INTEROP=1 para a repor.
import { writeFileSync } from "node:fs";
import * as identities from "../../../src/PocketVault.BrowserCore/src/sharing/sharing-identity.js";

const path = new URL("../fixtures/sharing-identity-interop-v1.json", import.meta.url);
const hex = bytes => Buffer.from(bytes).toString("hex");
const ids = { a: "0f1e2d3c-4b5a-4968-8776-655443322110", b: "a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d" };
const vault = Uint8Array.from({ length: 32 }, (_, i) => (i * 7 + 3) & 0xff); // VEK sintético
const a = await identities.generateIdentity(ids.a, 3);
const b = await identities.generateIdentity(ids.b, 1);
const publicOf = i => ({ accountId: i.accountId, keyVersion: i.keyVersion, signingPublicKey: i.signing.publicKey, encapsulationPublicKey: i.encapsulation.publicKey, selfSignature: i.selfSignature });
const vaultKey = await crypto.subtle.importKey("raw", vault, "HKDF", false, ["deriveKey"]);
const wrapKey = await identities.deriveSharingWrapKey(vaultKey, ids.a);
const serialise = i => ({ accountId: i.accountId, keyVersion: i.keyVersion, signingPrivate: hex(i.signing.privateKey), signingPublic: hex(i.signing.publicKey), encapsulationPrivate: hex(i.encapsulation.privateKey), encapsulationPublic: hex(i.encapsulation.publicKey), selfSignature: hex(i.selfSignature) });
const fixture = {
    description: "Vetor sintético de interoperabilidade JS<->C# da identidade de partilha (ADR-0100). Chaves descartáveis, sem valor real.",
    vaultKey: hex(vault), a: serialise(a), b: serialise(b),
    expected: {
        fingerprintA: hex(await identities.fingerprint(publicOf(a))), contactCodeA: await identities.contactCode(publicOf(a)),
        safetyNumberAB: await identities.safetyNumber(publicOf(a), publicOf(b)), safetyNumberBA: await identities.safetyNumber(publicOf(b), publicOf(a))
    },
    jsToCs: { wrappedA: hex(await identities.wrapIdentity(a, wrapKey)) },
    csToJs: null
};
writeFileSync(path, JSON.stringify(fixture, null, 2) + "\n");
console.log("written", path.pathname);
