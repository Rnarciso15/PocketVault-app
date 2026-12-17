// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// HPKE (RFC 9180), modo base, DHKEM(P-256, HKDF-SHA256) + HKDF-SHA256 + AES-GCM (ADR-0100).
// Composição das primitivas WebCrypto (ECDH, HMAC/HKDF, AES-GCM) com a key schedule da RFC, espelho de
// HpkeP256.cs. Validado contra o vetor do Apêndice A.3 da RFC 9180 (hpke-p256.test.js). Uma mensagem por
// contexto (sequência 0): cada partilha usa um contexto novo, logo nunca há reutilização de nonce.
const encoder = new TextEncoder();
const VERSION = encoder.encode("HPKE-v1");
const KEM_ID = 0x0010;
const KDF_ID = 0x0001;
export const PUBLIC_KEY_LENGTH = 65;
export const PRIVATE_KEY_LENGTH = 32;
export const TAG_LENGTH = 16;
const NONCE_LENGTH = 12;
const HASH_LENGTH = 32;

export class HpkeError extends Error {
    constructor() { super("HPKE operation failed."); this.name = "HpkeError"; }
}

function fail() { throw new HpkeError(); }

function concat(...parts) {
    const total = parts.reduce((sum, part) => sum + part.length, 0);
    const result = new Uint8Array(total);
    let offset = 0;
    for (const part of parts) { result.set(part, offset); offset += part.length; }
    return result;
}

function i2osp2(value) { return Uint8Array.of((value >> 8) & 0xff, value & 0xff); }

const KEM_SUITE = concat(encoder.encode("KEM"), i2osp2(KEM_ID));
const hpkeSuite = aes256 => concat(encoder.encode("HPKE"), i2osp2(KEM_ID), i2osp2(KDF_ID), i2osp2(aes256 ? 2 : 1));

async function hmac(keyBytes, data) {
    // Uma chave HMAC vazia é equivalente a HashLen zeros (RFC 5869): o WebCrypto não aceita comprimento zero.
    const key = await crypto.subtle.importKey("raw", keyBytes.length === 0 ? new Uint8Array(HASH_LENGTH) : keyBytes, { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
    return new Uint8Array(await crypto.subtle.sign("HMAC", key, data));
}

const labeledExtract = (suite, salt, label, ikm) => hmac(salt, concat(VERSION, suite, encoder.encode(label), ikm));

// Só comprimentos <= 32 (um bloco): a chave AES (16/32), o nonce (12) e o segredo partilhado (32).
async function labeledExpand(suite, prk, label, info, length) {
    if (length > HASH_LENGTH) fail();
    const labeledInfo = concat(i2osp2(length), VERSION, suite, encoder.encode(label), info);
    const block = await hmac(prk, concat(labeledInfo, Uint8Array.of(1)));
    return block.slice(0, length);
}

async function keySchedule(sharedSecret, info, aes256) {
    const suite = hpkeSuite(aes256);
    const pskIdHash = await labeledExtract(suite, new Uint8Array(0), "psk_id_hash", new Uint8Array(0));
    const infoHash = await labeledExtract(suite, new Uint8Array(0), "info_hash", info);
    const context = concat(Uint8Array.of(0), pskIdHash, infoHash);
    const secret = await labeledExtract(suite, sharedSecret, "secret", new Uint8Array(0));
    const key = await labeledExpand(suite, secret, "key", context, aes256 ? 32 : 16);
    const nonce = await labeledExpand(suite, secret, "base_nonce", context, NONCE_LENGTH);
    return { key, nonce };
}

async function extractAndExpand(dh, enc, recipientPublic) {
    const prk = await labeledExtract(KEM_SUITE, new Uint8Array(0), "eae_prk", dh);
    return labeledExpand(KEM_SUITE, prk, "shared_secret", concat(enc, recipientPublic), HASH_LENGTH);
}

function requirePoint(bytes) {
    if (!(bytes instanceof Uint8Array) || bytes.length !== PUBLIC_KEY_LENGTH || bytes[0] !== 0x04) fail();
}

function base64Url(bytes) {
    return btoa(String.fromCharCode(...bytes)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

export function publicJwk(publicKey) {
    requirePoint(publicKey);
    return { kty: "EC", crv: "P-256", x: base64Url(publicKey.slice(1, 33)), y: base64Url(publicKey.slice(33, 65)) };
}

export function privateJwk(privateKey, publicKey) {
    if (!(privateKey instanceof Uint8Array) || privateKey.length !== PRIVATE_KEY_LENGTH) fail();
    return { ...publicJwk(publicKey), d: base64Url(privateKey) };
}

async function agree(privateCryptoKey, otherPublic) {
    // importKey valida que o ponto está na curva; um ponto inválido lança e é convertido em HpkeError.
    const other = await crypto.subtle.importKey("jwk", publicJwk(otherPublic), { name: "ECDH", namedCurve: "P-256" }, false, []);
    return new Uint8Array(await crypto.subtle.deriveBits({ name: "ECDH", public: other }, privateCryptoKey, 256));
}

async function aesKey(raw, usage) {
    return crypto.subtle.importKey("raw", raw, { name: "AES-GCM" }, false, [usage]);
}

/** Gera um par de chaves de encapsulamento (privada 32 bytes, pública 65 bytes não comprimida). */
export async function generateEncapsulationKeyPair() {
    const pair = await crypto.subtle.generateKey({ name: "ECDH", namedCurve: "P-256" }, true, ["deriveBits"]);
    const jwk = await crypto.subtle.exportKey("jwk", pair.privateKey);
    return { privateKey: fromBase64Url(jwk.d), publicKey: concat(Uint8Array.of(4), fromBase64Url(jwk.x), fromBase64Url(jwk.y)) };
}

export function fromBase64Url(text) {
    const padded = text.replace(/-/g, "+").replace(/_/g, "/") + "=".repeat((4 - (text.length % 4)) % 4);
    return Uint8Array.from(atob(padded), char => char.charCodeAt(0));
}

/**
 * Cifra `plaintext` para a chave pública do destinatário. `ephemeral` só serve o vetor da RFC (par fixado);
 * em produção é sempre gerado de novo.
 */
export async function seal(recipientPublicKey, info, aad, plaintext, { aes256 = true, ephemeral = null } = {}) {
    try {
        requirePoint(recipientPublicKey);
        const pair = ephemeral ?? await generateEncapsulationKeyPair();
        const ephemeralKey = await crypto.subtle.importKey("jwk", privateJwk(pair.privateKey, pair.publicKey), { name: "ECDH", namedCurve: "P-256" }, false, ["deriveBits"]);
        const dh = await agree(ephemeralKey, recipientPublicKey);
        const sharedSecret = await extractAndExpand(dh, pair.publicKey, recipientPublicKey);
        const { key, nonce } = await keySchedule(sharedSecret, info, aes256);
        try {
            const ciphertext = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: nonce, additionalData: aad, tagLength: TAG_LENGTH * 8 }, await aesKey(key, "encrypt"), plaintext));
            return { enc: pair.publicKey, ciphertext };
        } finally { key.fill(0); sharedSecret.fill(0); dh.fill(0); }
    } catch { fail(); }
}

/** Abre uma mensagem; HpkeError se a chave, a etiqueta, o `info` ou os dados associados não coincidirem. */
export async function open(recipientPrivateKey, recipientPublicKey, enc, info, aad, ciphertext, { aes256 = true } = {}) {
    try {
        requirePoint(enc);
        if (!(ciphertext instanceof Uint8Array) || ciphertext.length < TAG_LENGTH) fail();
        const own = await crypto.subtle.importKey("jwk", privateJwk(recipientPrivateKey, recipientPublicKey), { name: "ECDH", namedCurve: "P-256" }, false, ["deriveBits"]);
        const dh = await agree(own, enc);
        const sharedSecret = await extractAndExpand(dh, enc, recipientPublicKey);
        const { key, nonce } = await keySchedule(sharedSecret, info, aes256);
        try {
            return new Uint8Array(await crypto.subtle.decrypt({ name: "AES-GCM", iv: nonce, additionalData: aad, tagLength: TAG_LENGTH * 8 }, await aesKey(key, "decrypt"), ciphertext));
        } finally { key.fill(0); sharedSecret.fill(0); dh.fill(0); }
    } catch { fail(); }
}
