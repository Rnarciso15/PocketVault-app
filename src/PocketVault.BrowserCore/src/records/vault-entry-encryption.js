// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { EnvelopePurpose } from "../envelopes/envelope.js";
import { serializeUnknownMembers } from "./unknown-members.js";

const IDENTIFIER_SIZE = 16;
const ENVELOPE_HEADER_SIZE = 66;
const NONCE_SIZE = 12;
const TAG_SIZE = 16;
const MAXIMUM_CIPHERTEXT_SIZE = 1024 * 1024;
const VAULT_ENTRY_BINDING_VERSION = 1;
const LIMITS = Object.freeze({
    name: 512,
    username: 2048,
    password: 4096,
    url: 4096,
    notes: 65536,
    category: 512,
    tagCount: 128,
    tagLength: 256
});
const BUCKETS = Object.freeze([256, 512, 1024, 2048, 4096]);
const LARGEST_BUCKET = 4096;
const encoder = new TextEncoder();

function invalidEntry() {
    throw new Error("Invalid PocketVault vault entry.");
}

function requireIdentifier(value, name) {
    if (!(value instanceof Uint8Array) || value.length !== IDENTIFIER_SIZE ||
        value.every(byte => byte === 0)) {
        throw new TypeError(`${name} is invalid.`);
    }
}

function requireHeader(header) {
    if (header === null || typeof header !== "object") {
        throw new TypeError("PocketVault vault header is required.");
    }

    requireIdentifier(header.vaultId, "PocketVault VaultId");
    requireIdentifier(header.vaultKeyId, "PocketVault VaultKeyId");
}

function identifierToGuid(bytes) {
    requireIdentifier(bytes, "PocketVault EntryId");
    const hex = Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join("");
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

function isDotNetWhiteSpace(value) {
    if (value.length === 0) { return false; }
    for (const character of value) {
        const codePoint = character.codePointAt(0);
        const whitespace = (codePoint >= 0x0009 && codePoint <= 0x000D) ||
            codePoint === 0x0020 || codePoint === 0x0085 || codePoint === 0x00A0 ||
            codePoint === 0x1680 || (codePoint >= 0x2000 && codePoint <= 0x200A) ||
            codePoint === 0x2028 || codePoint === 0x2029 || codePoint === 0x202F ||
            codePoint === 0x205F || codePoint === 0x3000;
        if (!whitespace) { return false; }
    }
    return true;
}

function requireString(value, maximum) {
    if (typeof value !== "string" || value.length > maximum) {
        invalidEntry();
    }
    return value;
}

function requireExactProperties(entry) {
    const expected = ["id", "name", "username", "password", "url", "notes", "category", "tags", "isFavorite"];
    const actual = Object.keys(entry);
    if (actual.length !== expected.length || actual.some(name => !expected.includes(name))) {
        invalidEntry();
    }
}

// System.Text.Json's default JavaScriptEncoder deliberately differs from
// JSON.stringify: it escapes all non-ASCII characters and HTML-sensitive ASCII.
// VaultEntry ciphertext authenticates these exact UTF-8 bytes, so this mirrors the
// existing Desktop codec instead of choosing a browser-specific JSON format.
function escapeSystemTextJsonString(value) {
    let result = "";
    for (let index = 0; index < value.length; index++) {
        const code = value.charCodeAt(index);
        switch (code) {
            case 0x08: result += "\\b"; break;
            case 0x09: result += "\\t"; break;
            case 0x0a: result += "\\n"; break;
            case 0x0c: result += "\\f"; break;
            case 0x0d: result += "\\r"; break;
            case 0x22: case 0x26: case 0x27: case 0x2b:
            case 0x3c: case 0x3e: case 0x60:
                result += `\\u${code.toString(16).padStart(4, "0").toUpperCase()}`;
                break;
            case 0x5c: result += "\\\\"; break;
            default:
                if (code < 0x20 || code > 0x7e) {
                    result += `\\u${code.toString(16).padStart(4, "0").toUpperCase()}`;
                } else {
                    result += String.fromCharCode(code);
                }
                break;
        }
    }
    return result;
}

function serializePayload(entry, pad, unknownTail) {
    const text = value => `"${escapeSystemTextJsonString(value)}"`;
    const category = entry.category === null ? "null" : text(entry.category);
    const tags = `[${entry.tags.map(text).join(",")}]`;
    const padding = pad === null ? "null" : `"${pad}"`;
    return `{"id":"${entry.id}","name":${text(entry.name)},` +
        `"username":${text(entry.username)},"password":${text(entry.password)},` +
        `"url":${text(entry.url)},"notes":${text(entry.notes)},` +
        `"category":${category},"tags":${tags},` +
        `"isFavorite":${entry.isFavorite === true ? "true" : "false"},"pad":${padding}${unknownTail}}`;
}

function bucket(length) {
    for (const size of BUCKETS) {
        if (length <= size) { return size; }
    }
    return Math.ceil(length / LARGEST_BUCKET) * LARGEST_BUCKET;
}

function validateEntry(entryId, entry) {
    requireIdentifier(entryId, "PocketVault EntryId");
    if (entry === null || typeof entry !== "object" || Array.isArray(entry)) {
        invalidEntry();
    }
    requireExactProperties(entry);

    if (entry.id !== identifierToGuid(entryId)) { invalidEntry(); }

    const name = requireString(entry.name, LIMITS.name);
    if (name.length === 0 || isDotNetWhiteSpace(name)) { invalidEntry(); }
    requireString(entry.username, LIMITS.username);
    requireString(entry.password, LIMITS.password);
    requireString(entry.url, LIMITS.url);
    requireString(entry.notes, LIMITS.notes);
    if (entry.category !== null) { requireString(entry.category, LIMITS.category); }
    if (typeof entry.isFavorite !== "boolean") { invalidEntry(); }

    if (!Array.isArray(entry.tags) || entry.tags.length > LIMITS.tagCount) { invalidEntry(); }
    for (const tag of entry.tags) {
        requireString(tag, LIMITS.tagLength);
        // The Desktop codec rejects a null, empty or whitespace tag outright.
        if (tag.length === 0 || isDotNetWhiteSpace(tag)) { invalidEntry(); }
    }
}

// This is deliberately a VaultEntry-only serializer, not a generic VaultItem encoder.
// `unknownMembers` (ADR-0062 Fase 0) são os membros que esta versão não conhece, lidos da mesma entrada:
// escrevem-se depois de `pad`, como o System.Text.Json escreve os dados de extensão. Sem eles o resultado
// é byte a byte o de sempre. Se não for seguro preservá-los, lança EntryNotPreservableError.
export function serializeVaultEntryPayload(entryId, entry, unknownMembers = null) {
    validateEntry(entryId, entry);
    const tail = serializeUnknownMembers(unknownMembers);
    let bare = encoder.encode(serializePayload(entry, null, tail));
    const target = bucket(bare.length);
    let paddingLength = Math.max(0, target - bare.length);

    for (let attempt = 0; attempt < 4 && paddingLength > 0; attempt++) {
        const candidate = encoder.encode(serializePayload(entry, " ".repeat(paddingLength), tail));
        if (candidate.length === target) {
            bare.fill(0);
            return candidate;
        }
        if (candidate.length > target) {
            paddingLength -= candidate.length - target;
            candidate.fill(0);
            if (paddingLength <= 0) { return bare; }
            continue;
        }
        paddingLength += target - candidate.length;
        candidate.fill(0);
    }

    return bare;
}

// Exported for the frozen-vector test only as a typed VaultEntry context builder.
// It does not accept a caller-selected nonce, purpose, or arbitrary AAD.
export function createVaultEntryAssociatedData(header, entryId, ciphertextLength) {
    requireHeader(header);
    requireIdentifier(entryId, "PocketVault EntryId");
    if (!Number.isInteger(ciphertextLength) || ciphertextLength < 0 ||
        ciphertextLength > MAXIMUM_CIPHERTEXT_SIZE) {
        throw new TypeError("Vault entry ciphertext length is invalid.");
    }

    const aad = new Uint8Array(ENVELOPE_HEADER_SIZE);
    aad.set([0x50, 0x56, 0x4c, 0x54, 2, EnvelopePurpose.VaultEntry, 1, 0]);
    aad.set(header.vaultKeyId, 8);
    new DataView(aad.buffer).setUint32(24, VAULT_ENTRY_BINDING_VERSION, false);
    aad.set(entryId, 28);
    aad[44] = NONCE_SIZE;
    aad[45] = TAG_SIZE;
    new DataView(aad.buffer).setUint32(46, ciphertextLength, false);
    aad.set(header.vaultId, 50);
    return aad;
}

function serializeEnvelope(aad, nonce, ciphertextAndTag) {
    const result = new Uint8Array(ENVELOPE_HEADER_SIZE + NONCE_SIZE + ciphertextAndTag.length);
    result.set(aad, 0);
    result.set(nonce, ENVELOPE_HEADER_SIZE);
    result.set(ciphertextAndTag, ENVELOPE_HEADER_SIZE + NONCE_SIZE);
    return result;
}

// BrowserVaultSession is the only production caller. It owns the non-extractable
// CryptoKey and this operation gets its nonce internally from Web Crypto CSPRNG.
export async function encryptVaultEntryWithCryptoKey(cryptoKey, header, entryId, entry, unknownMembers = null) {
    let plaintext = null;
    let aad = null;
    let nonce = null;
    let encrypted = null;

    try {
        plaintext = serializeVaultEntryPayload(entryId, entry, unknownMembers);
        aad = createVaultEntryAssociatedData(header, entryId, plaintext.length);
        nonce = crypto.getRandomValues(new Uint8Array(NONCE_SIZE));
        encrypted = new Uint8Array(await crypto.subtle.encrypt({
            name: "AES-GCM",
            iv: nonce,
            additionalData: aad,
            tagLength: TAG_SIZE * 8
        }, cryptoKey, plaintext));

        if (encrypted.length !== plaintext.length + TAG_SIZE) {
            throw new Error("Invalid PocketVault vault entry encryption result.");
        }

        return serializeEnvelope(aad, nonce, encrypted);
    } finally {
        if (plaintext instanceof Uint8Array) { plaintext.fill(0); }
        if (aad instanceof Uint8Array) { aad.fill(0); }
        if (nonce instanceof Uint8Array) { nonce.fill(0); }
        if (encrypted instanceof Uint8Array) { encrypted.fill(0); }
    }
}
