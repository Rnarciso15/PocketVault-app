// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { EnvelopePurpose } from "../envelopes/envelope.js";

const IDENTIFIER_SIZE = 16;
const VAULT_KEY_SIZE = 32;
const ENVELOPE_HEADER_SIZE = 66;
const NONCE_SIZE = 12;
const TAG_SIZE = 16;
const MAXIMUM_CIPHERTEXT_SIZE = 1024 * 1024;
const VAULT_NOTE_BINDING_VERSION = 1;
const MINIMUM_UNIX_MILLISECONDS = -62135596800000;
const MAXIMUM_UNIX_MILLISECONDS = 253402300799999;
const MAXIMUM_TITLE_LENGTH = 200;
const MAXIMUM_CONTENT_LENGTH = 256 * 1024;
const MAXIMUM_CATEGORY_LENGTH = 100;
const BUCKETS = Object.freeze([512, 1024, 2048, 4096, 8192, 16384, 32768, 65536]);
const LARGEST_BUCKET = 65536;
const encoder = new TextEncoder();

function invalidNote() {
    throw new Error("Invalid PocketVault vault note.");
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
    requireIdentifier(bytes, "PocketVault NoteId");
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
        invalidNote();
    }
    return value;
}

function requireUnixMilliseconds(value) {
    if (!Number.isSafeInteger(value) || value < MINIMUM_UNIX_MILLISECONDS ||
        value > MAXIMUM_UNIX_MILLISECONDS) {
        invalidNote();
    }
    return value;
}

function requireExactProperties(note) {
    const expected = ["id", "title", "content", "category", "createdUtc", "updatedUtc"];
    const actual = Object.keys(note);
    if (actual.length !== expected.length || actual.some(name => !expected.includes(name))) {
        invalidNote();
    }
}

// System.Text.Json's default JavaScriptEncoder deliberately differs from
// JSON.stringify: it escapes all non-ASCII characters and HTML-sensitive ASCII.
// VaultNote ciphertext authenticates these exact UTF-8 bytes, so this mirrors the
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

function serializePayload(note, pad) {
    const category = note.category === null ? "null" : `\"${escapeSystemTextJsonString(note.category)}\"`;
    const padding = pad === null ? "null" : `\"${pad}\"`;
    return `{"id":"${note.id}","title":"${escapeSystemTextJsonString(note.title)}",` +
        `"content":"${escapeSystemTextJsonString(note.content)}","category":${category},` +
        `"createdUtc":${note.createdUtc},"updatedUtc":${note.updatedUtc},"pad":${padding}}`;
}

function bucket(length) {
    for (const size of BUCKETS) {
        if (length <= size) { return size; }
    }
    return Math.ceil(length / LARGEST_BUCKET) * LARGEST_BUCKET;
}

function validateNote(noteId, note) {
    requireIdentifier(noteId, "PocketVault NoteId");
    if (note === null || typeof note !== "object" || Array.isArray(note)) {
        invalidNote();
    }
    requireExactProperties(note);

    const id = identifierToGuid(noteId);
    if (note.id !== id) { invalidNote(); }

    const title = requireString(note.title, MAXIMUM_TITLE_LENGTH);
    if (isDotNetWhiteSpace(title)) { invalidNote(); }
    requireString(note.content, MAXIMUM_CONTENT_LENGTH);
    if (note.category !== null) { requireString(note.category, MAXIMUM_CATEGORY_LENGTH); }
    requireUnixMilliseconds(note.createdUtc);
    requireUnixMilliseconds(note.updatedUtc);
}

// This is deliberately a VaultNote-only serializer, not a generic VaultItem encoder.
export function serializeVaultNotePayload(noteId, note) {
    validateNote(noteId, note);
    let bare = encoder.encode(serializePayload(note, null));
    const target = bucket(bare.length);
    let paddingLength = Math.max(0, target - bare.length);

    for (let attempt = 0; attempt < 4 && paddingLength > 0; attempt++) {
        const candidate = encoder.encode(serializePayload(note, " ".repeat(paddingLength)));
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

// Exported for the frozen-vector test only as a typed VaultNote context builder.
// It does not accept a caller-selected nonce, purpose, or arbitrary AAD.
export function createVaultNoteAssociatedData(header, noteId, ciphertextLength) {
    requireHeader(header);
    requireIdentifier(noteId, "PocketVault NoteId");
    if (!Number.isInteger(ciphertextLength) || ciphertextLength < 0 ||
        ciphertextLength > MAXIMUM_CIPHERTEXT_SIZE) {
        throw new TypeError("Vault note ciphertext length is invalid.");
    }

    const aad = new Uint8Array(ENVELOPE_HEADER_SIZE);
    aad.set([0x50, 0x56, 0x4c, 0x54, 2, EnvelopePurpose.VaultNote, 1, 0]);
    aad.set(header.vaultKeyId, 8);
    new DataView(aad.buffer).setUint32(24, VAULT_NOTE_BINDING_VERSION, false);
    aad.set(noteId, 28);
    aad[44] = NONCE_SIZE;
    aad[45] = TAG_SIZE;
    new DataView(aad.buffer).setUint32(46, ciphertextLength, false);
    aad.set(header.vaultId, 50);
    return aad;
}

function serializeEnvelope(aad, nonce, ciphertextAndTag) {
    const ciphertextLength = ciphertextAndTag.length - TAG_SIZE;
    const result = new Uint8Array(ENVELOPE_HEADER_SIZE + NONCE_SIZE + ciphertextAndTag.length);
    result.set(aad, 0);
    result.set(nonce, ENVELOPE_HEADER_SIZE);
    result.set(ciphertextAndTag, ENVELOPE_HEADER_SIZE + NONCE_SIZE);
    return result;
}

// BrowserVaultSession is the only production caller. It owns the non-extractable
// CryptoKey and this operation gets its nonce internally from Web Crypto CSPRNG.
export async function encryptVaultNoteWithCryptoKey(cryptoKey, header, noteId, note) {
    let plaintext = null;
    let aad = null;
    let nonce = null;
    let encrypted = null;

    try {
        plaintext = serializeVaultNotePayload(noteId, note);
        aad = createVaultNoteAssociatedData(header, noteId, plaintext.length);
        nonce = crypto.getRandomValues(new Uint8Array(NONCE_SIZE));
        encrypted = new Uint8Array(await crypto.subtle.encrypt({
            name: "AES-GCM",
            iv: nonce,
            additionalData: aad,
            tagLength: TAG_SIZE * 8
        }, cryptoKey, plaintext));

        if (encrypted.length !== plaintext.length + TAG_SIZE) {
            throw new Error("Invalid PocketVault vault note encryption result.");
        }

        return serializeEnvelope(aad, nonce, encrypted);
    } finally {
        if (plaintext instanceof Uint8Array) { plaintext.fill(0); }
        if (aad instanceof Uint8Array) { aad.fill(0); }
        if (nonce instanceof Uint8Array) { nonce.fill(0); }
        if (encrypted instanceof Uint8Array) { encrypted.fill(0); }
    }
}
