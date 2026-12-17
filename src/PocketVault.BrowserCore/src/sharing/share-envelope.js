// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Envolvente de partilha direta entre contas (ADR-0100), espelho de ShareEnvelope.cs: chave de elemento aleatória por
// partilha, conteúdo em AES-256-GCM com AAD ligado a todos os identificadores, chave de elemento encapsulada por HPKE,
// assinatura ECDSA P-256 (P1363) do remetente sobre o conjunto. Os identificadores seguem a ordem de bytes do Guid do .NET.
import * as hpke from "./hpke-p256.js";

export const CURRENT_FORMAT = 2;
export const ShareItemType = Object.freeze({ credential: 1, note: 2 });
const ITEM_KEY_LENGTH = 32;
const NONCE_LENGTH = 12;
const TAG_LENGTH = 16;
const encoder = new TextEncoder();
const SIGNATURE_LABEL = encoder.encode("pocketvault-share-envelope-sig-v2");

export class ShareEnvelopeError extends Error {
    constructor() { super("Share envelope is invalid."); this.name = "ShareEnvelopeError"; }
}
const fail = () => { throw new ShareEnvelopeError(); };

function concat(...parts) {
    const result = new Uint8Array(parts.reduce((sum, part) => sum + part.length, 0));
    let offset = 0;
    for (const part of parts) { result.set(part, offset); offset += part.length; }
    return result;
}

const int32Le = value => { const bytes = new Uint8Array(4); new DataView(bytes.buffer).setInt32(0, value, true); return bytes; };

const int64Le = value => { const bytes = new Uint8Array(8); new DataView(bytes.buffer).setBigInt64(0, BigInt(value), true); return bytes; };

/** Guid em texto -> bytes na ordem do `Guid.ToByteArray()` do .NET (três primeiros grupos em little-endian). */
export function guidToBytes(guid) {
    const hex = String(guid).replace(/-/g, "").toLowerCase();
    if (!/^[0-9a-f]{32}$/.test(hex)) throw new TypeError("Identifier is invalid.");
    const b = Uint8Array.from(hex.match(/../g), pair => parseInt(pair, 16));
    return Uint8Array.of(b[3], b[2], b[1], b[0], b[5], b[4], b[7], b[6], ...b.slice(8));
}

const isZeroGuid = guid => /^0{8}-?0{4}-?0{4}-?0{4}-?0{12}$/.test(String(guid));

const info = (shareId, owner, recipient) =>
    concat(encoder.encode("pocketvault-share-v1"), guidToBytes(shareId), guidToBytes(owner), guidToBytes(recipient));

const aad = (format, shareId, owner, recipient, type, version, ownerKeyVersion, recipientKeyVersion, expiresUnix) =>
    concat(Uint8Array.of(format), guidToBytes(shareId), guidToBytes(owner), guidToBytes(recipient), Uint8Array.of(type), int32Le(version),
        int32Le(ownerKeyVersion), int32Le(recipientKeyVersion), int64Le(expiresUnix));

const aadOf = e => aad(e.format, e.shareId, e.ownerAccountId, e.recipientAccountId, e.itemType, e.itemVersion, e.ownerKeyVersion, e.recipientKeyVersion, e.expiresUnix);

function signedBytes(e) {
    const parts = [SIGNATURE_LABEL, aadOf(e)];
    for (const part of [e.enc, e.wrappedItemKey, e.nonce, e.payload]) parts.push(int32Le(part.length), part);
    return concat(...parts);
}

export async function importSigningPrivateKey(privateKey, publicKey) {
    return crypto.subtle.importKey("jwk", hpke.privateJwk(privateKey, publicKey), { name: "ECDSA", namedCurve: "P-256" }, false, ["sign"]);
}

export async function importSigningPublicKey(publicKey) {
    return crypto.subtle.importKey("jwk", hpke.publicJwk(publicKey), { name: "ECDSA", namedCurve: "P-256" }, false, ["verify"]);
}

/** Sela `content` (Uint8Array) para o destinatário. `senderSigningKey` é uma CryptoKey ECDSA P-256 privada. */
export async function seal({ shareId, ownerAccountId, recipientAccountId, itemType, itemVersion, content, recipientEncapsulationPublicKey, senderSigningKey, ownerKeyVersion = 1, recipientKeyVersion = 1, expiresUnix = 0 }) {
    if (!Number.isInteger(ownerKeyVersion) || ownerKeyVersion < 1 || !Number.isInteger(recipientKeyVersion) || recipientKeyVersion < 1 || !Number.isSafeInteger(expiresUnix) || expiresUnix < 0) throw new TypeError("Share item is invalid.");
    if (isZeroGuid(shareId) || isZeroGuid(ownerAccountId) || isZeroGuid(recipientAccountId) || String(ownerAccountId).toLowerCase() === String(recipientAccountId).toLowerCase()) throw new TypeError("Share identifiers are invalid.");
    if (!Object.values(ShareItemType).includes(itemType) || !Number.isInteger(itemVersion) || itemVersion < 1) throw new TypeError("Share item is invalid.");
    const itemKey = crypto.getRandomValues(new Uint8Array(ITEM_KEY_LENGTH));
    const nonce = crypto.getRandomValues(new Uint8Array(NONCE_LENGTH));
    try {
        const associated = aad(CURRENT_FORMAT, shareId, ownerAccountId, recipientAccountId, itemType, itemVersion, ownerKeyVersion, recipientKeyVersion, expiresUnix);
        const key = await crypto.subtle.importKey("raw", itemKey, { name: "AES-GCM" }, false, ["encrypt"]);
        const payload = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: nonce, additionalData: associated, tagLength: TAG_LENGTH * 8 }, key, content));
        const wrapped = await hpke.seal(recipientEncapsulationPublicKey, info(shareId, ownerAccountId, recipientAccountId), associated, itemKey);
        const unsigned = { format: CURRENT_FORMAT, shareId, ownerAccountId, recipientAccountId, itemType, itemVersion, enc: wrapped.enc, wrappedItemKey: wrapped.ciphertext, nonce, payload, ownerKeyVersion, recipientKeyVersion, expiresUnix };
        const signature = new Uint8Array(await crypto.subtle.sign({ name: "ECDSA", hash: "SHA-256" }, senderSigningKey, signedBytes(unsigned)));
        return { ...unsigned, signature };
    } finally { itemKey.fill(0); }
}

/** Verifica só a assinatura do remetente (chave pública já verificada pelo destinatário). */
export async function verifySignature(envelope, senderSigningPublicKey) {
    try {
        if (envelope.format !== CURRENT_FORMAT || envelope.signature?.length !== 64) return false;
        return await crypto.subtle.verify({ name: "ECDSA", hash: "SHA-256" }, await importSigningPublicKey(senderSigningPublicKey), envelope.signature, signedBytes(envelope));
    } catch { return false; }
}

/** Abre a envolvente; ShareEnvelopeError perante qualquer falha, sem distinguir a causa. */
export async function open(envelope, { expectedRecipient, recipientPrivateKey, recipientPublicKey, senderSigningPublicKey, now = null }) {
    try {
        if (envelope.format !== CURRENT_FORMAT || String(envelope.recipientAccountId).toLowerCase() !== String(expectedRecipient).toLowerCase()
            || envelope.nonce.length !== NONCE_LENGTH || envelope.payload.length < TAG_LENGTH || !(envelope.expiresUnix >= 0)
            || (now !== null && envelope.expiresUnix !== 0 && envelope.expiresUnix <= Math.floor(now / 1000))) fail();
        if (!await verifySignature(envelope, senderSigningPublicKey)) fail();
        const associated = aadOf(envelope);
        const itemKey = await hpke.open(recipientPrivateKey, recipientPublicKey, envelope.enc, info(envelope.shareId, envelope.ownerAccountId, envelope.recipientAccountId), associated, envelope.wrappedItemKey);
        try {
            const key = await crypto.subtle.importKey("raw", itemKey, { name: "AES-GCM" }, false, ["decrypt"]);
            return new Uint8Array(await crypto.subtle.decrypt({ name: "AES-GCM", iv: envelope.nonce, additionalData: associated, tagLength: TAG_LENGTH * 8 }, key, envelope.payload));
        } finally { itemKey.fill(0); }
    } catch { throw new ShareEnvelopeError(); }
}
