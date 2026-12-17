// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const IDENTIFIER_SIZE = 16;
const MAXIMUM_TITLE_LENGTH = 200;
const MAXIMUM_CONTENT_LENGTH = 256 * 1024;
const MAXIMUM_CATEGORY_LENGTH = 100;
const MINIMUM_UNIX_MILLISECONDS = -62135596800000;
const MAXIMUM_UNIX_MILLISECONDS = 253402300799999;
const decoder = new TextDecoder("utf-8", { fatal: true });

function invalidPayload() { return new Error("Invalid PocketVault vault note payload."); }

function requireBytes(value, name, length = null) {
    if (!(value instanceof Uint8Array) || (length !== null && value.length !== length)) {
        throw new TypeError(`${name} is invalid.`);
    }
}

function identifierToGuid(bytes) {
    requireBytes(bytes, "PocketVault NoteId", IDENTIFIER_SIZE);
    if (bytes.every(byte => byte === 0)) { throw invalidPayload(); }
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
    if (typeof value !== "string" || value.length > maximum) { throw invalidPayload(); }
    return value;
}

function requireExactProperties(payload) {
    const expected = ["id", "title", "content", "category", "createdUtc", "updatedUtc", "pad"];
    const actual = Object.keys(payload);
    if (actual.length !== expected.length || actual.some(name => !expected.includes(name))) {
        throw invalidPayload();
    }
}

function requireUnixMilliseconds(value) {
    if (!Number.isSafeInteger(value) || value < MINIMUM_UNIX_MILLISECONDS || value > MAXIMUM_UNIX_MILLISECONDS) {
        throw invalidPayload();
    }
    return value;
}

// Mirrors the existing Desktop VaultNotePayloadCodec. revision is SQLite record
// metadata, not encrypted note payload and deliberately absent from this Web model.
export function decodeVaultNotePayload(plaintext, expectedNoteId) {
    requireBytes(plaintext, "PocketVault vault note plaintext");
    requireBytes(expectedNoteId, "PocketVault expected NoteId", IDENTIFIER_SIZE);
    if (plaintext.length === 0) { throw invalidPayload(); }

    let json;
    let payload;
    try {
        json = decoder.decode(plaintext);
        payload = JSON.parse(json);
    } catch {
        throw invalidPayload();
    } finally {
        json = null;
    }

    if (payload === null || typeof payload !== "object" || Array.isArray(payload)) {
        throw invalidPayload();
    }
    requireExactProperties(payload);

    const id = identifierToGuid(expectedNoteId);
    if (typeof payload.id !== "string" || payload.id.toLowerCase() !== id) { throw invalidPayload(); }

    const title = requireString(payload.title, MAXIMUM_TITLE_LENGTH);
    if (isDotNetWhiteSpace(title)) { throw invalidPayload(); }
    const content = requireString(payload.content, MAXIMUM_CONTENT_LENGTH);

    let category = null;
    if (payload.category !== null) {
        category = requireString(payload.category, MAXIMUM_CATEGORY_LENGTH);
    }

    if (payload.pad !== null && typeof payload.pad !== "string") { throw invalidPayload(); }

    return Object.freeze({
        id,
        title,
        content,
        category,
        createdUtc: requireUnixMilliseconds(payload.createdUtc),
        updatedUtc: requireUnixMilliseconds(payload.updatedUtc)
    });
}
