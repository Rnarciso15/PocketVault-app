// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// PoC (ADR-0103, proposta): lado JavaScript do kit de recuperação Web. Só WebCrypto; reutiliza o código REAL do BrowserCore
// (parseEnvelope, createVaultHeaderContext, unwrapVaultKey). Não é código de produção.
import { parseEnvelope } from "../../../src/PocketVault.BrowserCore/src/envelopes/envelope.js";
import { createVaultHeaderContext } from "../../../src/PocketVault.BrowserCore/src/headers/vault-header-context.js";
import { unwrapVaultKey } from "../../../src/PocketVault.BrowserCore/src/keys/wrapped-vault-key.js";

const subtle = globalThis.crypto.subtle;
const enc = new TextEncoder();
const ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
const N = BigInt("0xFFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551");

export const hex = b => Array.from(b, x => x.toString(16).padStart(2, "0")).join("");
export const fromHex = h => Uint8Array.from(h.match(/../g) ?? [], x => parseInt(x, 16));
export const guid = g => fromHex(g.replaceAll("-", ""));           // bytes em ordem textual (== Guid big-endian do C#)
export const concat = (...p) => { const r = new Uint8Array(p.reduce((s, a) => s + a.length, 0)); let o = 0; for (const a of p) { r.set(a, o); o += a.length; } return r; };
const u32 = v => { const b = new Uint8Array(4); new DataView(b.buffer).setUint32(0, v, false); return b; };
const i32 = v => { const b = new Uint8Array(4); new DataView(b.buffer).setInt32(0, v, false); return b; };
const i16 = v => { const b = new Uint8Array(2); new DataView(b.buffer).setInt16(0, v, false); return b; };
const u64 = v => { const b = new Uint8Array(8); new DataView(b.buffer).setBigUint64(0, BigInt(v), false); return b; };

// ---- Código do kit (PVKR1-XXXX-…) ------------------------------------------------------------------------------
export function formatCode(key) {
    let acc = 0, bits = 0, out = "";
    for (const v of key) { acc = (acc << 8) | v; bits += 8; while (bits >= 5) { bits -= 5; out += ALPHABET[(acc >> bits) & 31]; } acc &= (1 << bits) - 1; }
    if (bits > 0) out += ALPHABET[(acc << (5 - bits)) & 31];
    return "PVKR1-" + out.match(/.{1,4}/g).join("-");
}
export function parseCode(text) {
    if (text.length > 256 || !/^pvkr1/i.test(text)) return null;
    let acc = 0, bits = 0, symbols = 0; const out = [];
    for (const ch of text.slice(5)) {
        if ("- \t\r\n".includes(ch)) continue;
        const v = ALPHABET.indexOf(ch.toUpperCase()); if (v < 0 || symbols >= 52) return null;
        symbols++; acc = (acc << 5) | v; bits += 5;
        if (bits >= 8) { bits -= 8; out.push((acc >> bits) & 255); acc &= (1 << bits) - 1; }
    }
    return symbols === 52 && out.length === 32 && bits === 4 && acc === 0 ? Uint8Array.from(out) : null;
}

// ---- HKDF-SHA256 (RFC 5869) por HMAC, para suportar Extract/Expand separados ------------------------------------
async function hmac(key, data) {
    const k = await subtle.importKey("raw", key, { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
    return new Uint8Array(await subtle.sign("HMAC", k, data));
}
export async function hkdfExpand(prk, info, length) {
    let t = new Uint8Array(0); const out = [];
    for (let i = 1; out.length < length; i++) { t = await hmac(prk, concat(t, info, Uint8Array.of(i))); out.push(...t); }
    return Uint8Array.from(out.slice(0, length));
}
export async function hkdf(ikm, salt, info, length) {
    const prk = await hmac(salt && salt.length ? salt : new Uint8Array(32), ikm);
    return hkdfExpand(prk, info, length);
}

// ---- Prova de posse: escalar → par ECDSA P-256 -------------------------------------------------------------------
export async function deriveScalar(kitKey, vaultId, recoveryId) {
    const seed = await hkdf(kitKey, null, concat(enc.encode("PocketVault/web-kit/proof-seed/v1"), vaultId, recoveryId), 32);
    for (let c = 0; c < 256; c++) {
        const cand = await hkdfExpand(seed, concat(enc.encode("PocketVault/web-kit/proof-scalar/v1"), Uint8Array.of(c)), 32);
        const v = BigInt("0x" + hex(cand));
        if (v > 0n && v < N) return cand;
    }
    throw new Error("scalar derivation failed");
}
const PKCS8_PREFIX = fromHex("3041020100301306072a8648ce3d020106082a8648ce3d030107042730250201010420"); // sem chave pública
export async function importSigningKey(scalar) {
    return subtle.importKey("pkcs8", concat(PKCS8_PREFIX, scalar), { name: "ECDSA", namedCurve: "P-256" }, true, ["sign"]);
}
export async function publicKeyFromScalar(scalar) {
    const jwk = await subtle.exportKey("jwk", await importSigningKey(scalar));
    const b64 = s => Uint8Array.from(atob(s.replace(/-/g, "+").replace(/_/g, "/")), c => c.charCodeAt(0));
    return concat(Uint8Array.of(4), b64(jwk.x), b64(jwk.y));
}
export async function sign(scalar, message) {
    return new Uint8Array(await subtle.sign({ name: "ECDSA", hash: "SHA-256" }, await importSigningKey(scalar), message)); // P1363
}
export async function verify(publicKey, message, signature) {
    const k = await subtle.importKey("raw", publicKey, { name: "ECDSA", namedCurve: "P-256" }, false, ["verify"]);
    return subtle.verify({ name: "ECDSA", hash: "SHA-256" }, k, signature, message);
}

// ---- Mensagem canónica, hashes ------------------------------------------------------------------------------------
export const ProofAction = Object.freeze({ ReplaceKit: 1, RecoverHeader: 2 });
export function proofMessage(action, nonce, vaultId, headerGeneration, activeRecoveryId, activeKitGeneration, newHeaderHash, newKitHash) {
    return concat(enc.encode("PocketVault/web-kit/proof-message/v1"), Uint8Array.of(action), nonce, vaultId, i32(headerGeneration),
        activeRecoveryId, u64(activeKitGeneration), newHeaderHash, newKitHash);
}
const sha256 = async d => new Uint8Array(await subtle.digest("SHA-256", d));
export const headerHash = h => sha256(concat(enc.encode("PocketVault/web-kit/header-hash/v1"), Uint8Array.of(h.formatVersion), u32(h.schemaVersion),
    h.vaultId, i16(h.kdfAlgorithm), i32(h.kdfMemoryKiB), i32(h.kdfIterations), i32(h.kdfParallelism), h.salt, h.vaultKeyId, i32(h.wrappedVaultKey.length), h.wrappedVaultKey));
export const kitHash = (descriptor, proofPublicKey) => sha256(concat(enc.encode("PocketVault/web-kit/kit-hash/v1"), descriptor, proofPublicKey));

// ---- PVLT v2 + PVKR v1 (serialização; o nonce é injetável SÓ para vetores) ---------------------------------------------
function pvltAad(purpose, keyId, bindingVersion, recordId, vaultId, ciphertextLength) {
    return concat(enc.encode("PVLT"), Uint8Array.of(2, purpose, 1, 0), keyId, u32(bindingVersion), recordId, Uint8Array.of(12, 16),
        u32(ciphertextLength), vaultId);
}
async function aesGcmSeal(key, nonce, plaintext, aad) {
    const k = await subtle.importKey("raw", key, "AES-GCM", false, ["encrypt"]);
    return new Uint8Array(await subtle.encrypt({ name: "AES-GCM", iv: nonce, additionalData: aad, tagLength: 128 }, k, plaintext)); // ct‖tag
}
export const pvkrAad = (gen, vaultId, vaultKeyId, recoveryId) => concat(enc.encode("PVKR"), Uint8Array.of(1), u64(gen), vaultId, vaultKeyId, recoveryId); // 61 B (o comprimento 126 NÃO entra no AAD)
export async function buildDescriptor({ kitKey, vek, vaultId, vaultKeyId, recoveryId, generation, nonce }) {
    const aad61 = pvkrAad(generation, vaultId, vaultKeyId, recoveryId);
    const aad = concat(pvltAad(13, vaultKeyId, 1, recoveryId, vaultId, 32), aad61);
    const sealed = await aesGcmSeal(kitKey, nonce, vek, aad);
    const envelope = concat(pvltAad(13, vaultKeyId, 1, recoveryId, vaultId, 32), nonce, sealed);
    return concat(aad61, u32(126), envelope); // 61 B de AAD + comprimento (126) + envelope PVLT = 191 B
}
export async function openDescriptor(descriptor, kitKey) {
    const aad61 = descriptor.slice(0, 61);
    const envelope = parseEnvelope(descriptor.slice(65), { purpose: 13, bindingVersion: 1 }); // código real do BrowserCore
    return unwrapVaultKey(kitKey, aad61, envelope);
}
export async function wrapHeader(header, masterKey, vek, nonce) {
    const context = createVaultHeaderContext(header); // código real do BrowserCore
    const aad = concat(pvltAad(1, header.vaultKeyId, 1, header.vaultId, header.vaultId, 32), context);
    const sealed = await aesGcmSeal(masterKey, nonce, vek, aad);
    return concat(pvltAad(1, header.vaultKeyId, 1, header.vaultId, header.vaultId, 32), nonce, sealed);
}
export async function openHeader(header, masterKey) {
    const envelope = parseEnvelope(header.wrappedVaultKey, { purpose: 1, bindingVersion: 1 });
    return unwrapVaultKey(masterKey, createVaultHeaderContext(header), envelope);
}
