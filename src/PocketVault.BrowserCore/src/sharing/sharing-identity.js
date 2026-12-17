// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Identidade criptográfica de partilha de uma conta (ADR-0100 §4): um par ECDSA P-256 (assinatura) e um par ECDH P-256
// (encapsulamento HPKE), gerados NO CLIENTE. As chaves privadas só existem em memória ou cifradas (AES-256-GCM) com uma
// chave derivada do cofre; o servidor guarda as públicas, a auto-certificação e, no máximo, o blob já cifrado.
import * as hpke from "./hpke-p256.js";
const { fromBase64Url, generateEncapsulationKeyPair, privateJwk, publicJwk } = hpke;
import { guidToBytes } from "./share-envelope.js";

const encoder = new TextEncoder();
const SELF_LABEL = encoder.encode("pocketvault-sharing-identity-v1");
const FINGERPRINT_LABEL = encoder.encode("pocketvault-identity-fingerprint-v1");
const WRAP_LABEL = encoder.encode("pocketvault-sharing-identity-wrap-v1");
const NONCE_LENGTH = 12;
const TAG_LENGTH = 16;
export const WRAPPED_IDENTITY_LENGTH = NONCE_LENGTH + 64 + TAG_LENGTH;

export class SharingIdentityError extends Error {
    constructor() { super("Sharing identity is unavailable."); this.name = "SharingIdentityError"; }
}
const fail = () => { throw new SharingIdentityError(); };

function concat(...parts) {
    const result = new Uint8Array(parts.reduce((sum, part) => sum + part.length, 0));
    let offset = 0;
    for (const part of parts) { result.set(part, offset); offset += part.length; }
    return result;
}
const int32Le = value => { const bytes = new Uint8Array(4); new DataView(bytes.buffer).setInt32(0, value, true); return bytes; };
export const toHex = bytes => Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join("");

/** Mesmos bytes que `SharingService.SelfSignedBytes` no servidor. */
export function selfSignedBytes(accountId, signingPublicKey, encapsulationPublicKey, keyVersion) {
    return concat(SELF_LABEL, guidToBytes(accountId), int32Le(keyVersion), signingPublicKey, encapsulationPublicKey);
}

async function generateSigningKeyPair() {
    const pair = await crypto.subtle.generateKey({ name: "ECDSA", namedCurve: "P-256" }, true, ["sign", "verify"]);
    const jwk = await crypto.subtle.exportKey("jwk", pair.privateKey);
    return { privateKey: fromBase64Url(jwk.d), publicKey: concat(Uint8Array.of(4), fromBase64Url(jwk.x), fromBase64Url(jwk.y)) };
}

async function signWith(privateKey, publicKey, data) {
    const key = await crypto.subtle.importKey("jwk", privateJwk(privateKey, publicKey), { name: "ECDSA", namedCurve: "P-256" }, false, ["sign"]);
    return new Uint8Array(await crypto.subtle.sign({ name: "ECDSA", hash: "SHA-256" }, key, data));
}

/** Gera uma identidade nova (versão da chave dada) e a sua auto-certificação. As privadas ficam em Uint8Array: zerar após usar. */
export async function generateIdentity(accountId, keyVersion = 1) {
    if (!Number.isInteger(keyVersion) || keyVersion < 1) throw new TypeError("Key version is invalid.");
    const signing = await generateSigningKeyPair();
    const encapsulation = await generateEncapsulationKeyPair();
    const selfSignature = await signWith(signing.privateKey, signing.publicKey, selfSignedBytes(accountId, signing.publicKey, encapsulation.publicKey, keyVersion));
    return { accountId, keyVersion, signing, encapsulation, selfSignature };
}

export function wipeIdentity(identity) {
    identity.signing.privateKey.fill(0);
    identity.encapsulation.privateKey.fill(0);
}

/** Verifica a auto-certificação de uma identidade pública. NÃO prova que pertence à pessoa certa: isso exige o número de segurança. */
export async function verifySelfCertification({ accountId, signingPublicKey, encapsulationPublicKey, keyVersion, selfSignature }) {
    try {
        const key = await crypto.subtle.importKey("jwk", publicJwk(signingPublicKey), { name: "ECDSA", namedCurve: "P-256" }, false, ["verify"]);
        return await crypto.subtle.verify({ name: "ECDSA", hash: "SHA-256" }, key, selfSignature, selfSignedBytes(accountId, signingPublicKey, encapsulationPublicKey, keyVersion));
    } catch { return false; }
}

// ---- impressão digital, número de segurança e código de contacto ------------------------------------------------------------

/** SHA-256 sobre a codificação canónica de uma identidade pública (conta, versão e as duas chaves). */
export async function fingerprint({ accountId, signingPublicKey, encapsulationPublicKey, keyVersion }) {
    return new Uint8Array(await crypto.subtle.digest("SHA-256", concat(FINGERPRINT_LABEL, guidToBytes(accountId), int32Le(keyVersion), signingPublicKey, encapsulationPublicKey)));
}

/** 30 dígitos por identidade: seis grupos de cinco, cada um de 5 bytes da impressão digital (módulo 100000). */
function digits(fp) {
    const groups = [];
    for (let index = 0; index < 6; index++) {
        let value = 0n;
        for (let byte = 0; byte < 5; byte++) value = (value << 8n) | BigInt(fp[index * 5 + byte]);
        groups.push((value % 100000n).toString().padStart(5, "0"));
    }
    return groups;
}

const compareBytes = (a, b) => { for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return a[i] - b[i]; return 0; };

/** Número de segurança do par: 60 dígitos (12 grupos), iguais para as duas contas, ordenados pelo identificador da conta. */
export async function safetyNumber(own, other) {
    const [ownFp, otherFp] = await Promise.all([fingerprint(own), fingerprint(other)]);
    const ordered = compareBytes(guidToBytes(own.accountId), guidToBytes(other.accountId)) <= 0 ? [ownFp, otherFp] : [otherFp, ownFp];
    return ordered.flatMap(digits).join(" ");
}

/** Código que a pessoa envia por outro canal: `pv1.<conta>.<16 bytes da impressão digital em hexadecimal>`. */
export async function contactCode(identity) {
    return `pv1.${String(identity.accountId).toLowerCase()}.${toHex((await fingerprint(identity)).slice(0, 16))}`;
}

export function parseContactCode(text) {
    const match = /^pv1\.([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.([0-9a-f]{32})$/.exec(String(text).trim().toLowerCase());
    return match ? { accountId: match[1], fingerprintPrefix: match[2] } : null;
}

/** Compara em tempo constante-ish o código recebido com a identidade devolvida pelo servidor. */
export async function contactCodeMatches(code, identity) {
    const parsed = parseContactCode(code);
    if (!parsed || parsed.accountId !== String(identity.accountId).toLowerCase()) return false;
    const actual = toHex((await fingerprint(identity)).slice(0, 16));
    let difference = 0;
    for (let i = 0; i < actual.length; i++) difference |= actual.charCodeAt(i) ^ parsed.fingerprintPrefix.charCodeAt(i);
    return difference === 0;
}

// ---- proteção das chaves privadas em repouso --------------------------------------------------------------------------------

const wrapAad = (accountId, keyVersion) => concat(WRAP_LABEL, guidToBytes(accountId), int32Le(keyVersion));

/** Cifra as duas chaves privadas (64 bytes) com a chave de embrulho derivada do cofre (AES-256-GCM, CryptoKey). */
export async function wrapIdentity(identity, wrapKey) {
    const nonce = crypto.getRandomValues(new Uint8Array(NONCE_LENGTH));
    const plaintext = concat(identity.signing.privateKey, identity.encapsulation.privateKey);
    try {
        const sealed = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: nonce, additionalData: wrapAad(identity.accountId, identity.keyVersion), tagLength: TAG_LENGTH * 8 }, wrapKey, plaintext));
        return concat(nonce, sealed);
    } finally { plaintext.fill(0); }
}

/** Recupera as privadas e confirma que correspondem às públicas publicadas; SharingIdentityError perante qualquer divergência. */
export async function unwrapIdentity(blob, wrapKey, publicIdentity) {
    try {
        if (!(blob instanceof Uint8Array) || blob.length !== WRAPPED_IDENTITY_LENGTH) fail();
        const plaintext = new Uint8Array(await crypto.subtle.decrypt({ name: "AES-GCM", iv: blob.slice(0, NONCE_LENGTH), additionalData: wrapAad(publicIdentity.accountId, publicIdentity.keyVersion), tagLength: TAG_LENGTH * 8 }, wrapKey, blob.slice(NONCE_LENGTH)));
        const identity = {
            accountId: publicIdentity.accountId, keyVersion: publicIdentity.keyVersion, selfSignature: publicIdentity.selfSignature,
            signing: { privateKey: plaintext.slice(0, 32), publicKey: publicIdentity.signingPublicKey },
            encapsulation: { privateKey: plaintext.slice(32, 64), publicKey: publicIdentity.encapsulationPublicKey }
        };
        plaintext.fill(0);
        // As privadas têm de produzir as públicas publicadas: assinar e verificar um desafio com a chave de assinatura…
        const challenge = crypto.getRandomValues(new Uint8Array(16));
        const signature = await signWith(identity.signing.privateKey, identity.signing.publicKey, challenge);
        const verifier = await crypto.subtle.importKey("jwk", publicJwk(identity.signing.publicKey), { name: "ECDSA", namedCurve: "P-256" }, false, ["verify"]);
        if (!await crypto.subtle.verify({ name: "ECDSA", hash: "SHA-256" }, verifier, signature, challenge)) { wipeIdentity(identity); fail(); }
        // …e fechar e abrir uma mensagem HPKE com a de encapsulamento.
        const probe = await hpke.seal(identity.encapsulation.publicKey, new Uint8Array(0), new Uint8Array(0), challenge);
        const opened = await hpke.open(identity.encapsulation.privateKey, identity.encapsulation.publicKey, probe.enc, new Uint8Array(0), new Uint8Array(0), probe.ciphertext);
        if (opened.length !== challenge.length || opened.some((byte, index) => byte !== challenge[index])) { wipeIdentity(identity); fail(); }
        return identity;
    } catch { throw new SharingIdentityError(); }
}

// ---- confiança por contacto (deteção de substituição de chaves) --------------------------------------------------------------

/** Estados: unverified (sem fixação), verified (impressão digital fixada e igual), changed (fixada e diferente: bloquear). */
export const TrustState = Object.freeze({ unverified: "unverified", verified: "verified", changed: "changed" });

/**
 * Fixa (pin) a impressão digital de cada contacto depois de verificada fora da aplicação. `store` é um objeto
 * `{ get(accountId), set(accountId, record), delete(accountId) }` síncrono ou assíncrono. Uma mudança de chave nunca é
 * aceite em silêncio: o estado passa a `changed` e novas partilhas ficam bloqueadas até nova verificação explícita.
 */
export function createContactTrust(store) {
    return {
        async evaluate(identity) {
            const pinned = await store.get(String(identity.accountId).toLowerCase());
            if (!pinned) return { state: TrustState.unverified };
            const current = toHex(await fingerprint(identity));
            return current === pinned.fingerprint ? { state: TrustState.verified, pinned } : { state: TrustState.changed, pinned };
        },
        async verify(identity) {
            const record = { fingerprint: toHex(await fingerprint(identity)), keyVersion: identity.keyVersion, verifiedAt: new Date().toISOString() };
            await store.set(String(identity.accountId).toLowerCase(), record);
            return record;
        },
        async forget(accountId) { await store.delete(String(accountId).toLowerCase()); },
        /** Só `verified` autoriza partilhar sem aviso; `unverified` exige confirmação explícita; `changed` bloqueia. */
        canShare(state, { acknowledgeUnverified = false } = {}) {
            return state === TrustState.verified || (state === TrustState.unverified && acknowledgeUnverified === true);
        }
    };
}

/** Armazém por conta em `localStorage` (sem segredos: só impressões digitais); cai para memória se o armazenamento estiver indisponível. */
export function createLocalContactStore(ownAccountId, storage = globalThis.localStorage) {
    const prefix = `pocketvault.contacts.${String(ownAccountId).toLowerCase()}.`;
    const memory = new Map();
    const safe = (action, fallback) => { try { return action(); } catch { return fallback; } };
    return {
        get: id => { const raw = safe(() => storage?.getItem(prefix + id), null); if (raw) { try { return JSON.parse(raw); } catch { return null; } } return memory.get(id) ?? null; },
        set: (id, value) => { memory.set(id, value); safe(() => storage?.setItem(prefix + id, JSON.stringify(value))); },
        delete: id => { memory.delete(id); safe(() => storage?.removeItem(prefix + id)); }
    };
}

// ---- derivação da chave de embrulho (separação de domínio) ------------------------------------------------------------------

const WRAP_KEY_INFO_LABEL = encoder.encode("pocketvault-sharing-identity-wrapkey-v1");
const WRAP_KEY_SALT = new Uint8Array(32);

/**
 * Deriva a chave que protege as chaves privadas de partilha a partir da chave HKDF do cofre (nunca a do AES-GCM de entradas/notas/documentos).
 * O rótulo próprio e o identificador da conta garantem que esta chave nunca coincide com as de conteúdo do cofre (cuja `info` começa por
 * outro rótulo) nem com a de outra conta. Resultado: CryptoKey AES-256-GCM não extraível, só para cifrar/decifrar.
 */
export async function deriveSharingWrapKey(vaultKeyForDerivation, accountId) {
    return crypto.subtle.deriveKey(
        { name: "HKDF", hash: "SHA-256", salt: WRAP_KEY_SALT, info: concat(WRAP_KEY_INFO_LABEL, guidToBytes(accountId)) },
        vaultKeyForDerivation, { name: "AES-GCM", length: 256 }, false, ["encrypt", "decrypt"]);
}
