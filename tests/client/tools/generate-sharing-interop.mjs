// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera a parte JavaScript do vetor de interoperabilidade da partilha (ADR-0100). Dados exclusivamente sintéticos.
// Regenerar as chaves invalida `csToJs`: corre depois o teste C# com POCKETVAULT_REGENERATE_SHARING_INTEROP=1 para a repor.
import { writeFileSync } from "node:fs";
import * as envelope from "../../../src/PocketVault.BrowserCore/src/sharing/share-envelope.js";
import * as identityModule from "../../../src/PocketVault.BrowserCore/src/sharing/sharing-identity.js";

const path = new URL("../fixtures/sharing-interop-v1.json", import.meta.url);
const hex = bytes => Buffer.from(bytes).toString("hex");
const ids = {
    shareJs: "5a1c0f3e-7b2d-4c8a-9e61-0d4f2a7b9c11", shareCs: "c3d4e5f6-1a2b-4c3d-8e4f-5a6b7c8d9e0f",
    owner: "0f1e2d3c-4b5a-4968-8776-655443322110", recipient: "a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d"
};
const owner = await identityModule.generateIdentity(ids.owner);
const recipient = await identityModule.generateIdentity(ids.recipient);
const plaintext = "synthetic-credential: user=alice@example.test; secret=NOT-A-REAL-SECRET";
const signingKey = await envelope.importSigningPrivateKey(owner.signing.privateKey, owner.signing.publicKey);
const sealed = await envelope.seal({
    shareId: ids.shareJs, ownerAccountId: ids.owner, recipientAccountId: ids.recipient, itemType: envelope.ShareItemType.credential, itemVersion: 7, ownerKeyVersion: 3, recipientKeyVersion: 4, expiresUnix: 4102444800,
    content: new TextEncoder().encode(plaintext), recipientEncapsulationPublicKey: recipient.encapsulation.publicKey, senderSigningKey: signingKey
});
const serialise = (e, shareId) => ({ format: e.format, shareId, itemType: e.itemType, itemVersion: e.itemVersion, ownerKeyVersion: e.ownerKeyVersion, recipientKeyVersion: e.recipientKeyVersion, expiresUnix: e.expiresUnix, enc: hex(e.enc), wrappedItemKey: hex(e.wrappedItemKey), nonce: hex(e.nonce), payload: hex(e.payload), signature: hex(e.signature) });
const fixture = {
    description: "Vetor sintético de interoperabilidade JS<->C# da partilha (ADR-0100, formato 2). Chaves descartáveis, sem valor real.",
    ids, plaintext,
    owner: { signingPrivate: hex(owner.signing.privateKey), signingPublic: hex(owner.signing.publicKey) },
    recipient: { encapsulationPrivate: hex(recipient.encapsulation.privateKey), encapsulationPublic: hex(recipient.encapsulation.publicKey) },
    jsToCs: serialise(sealed, ids.shareJs),
    csToJs: null // as chaves mudam a cada geração: o teste C# volta a produzir esta metade
};
writeFileSync(path, JSON.stringify(fixture, null, 2) + "\n");
console.log("written", path.pathname);
