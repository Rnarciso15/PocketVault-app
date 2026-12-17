// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { extractUnknownMembers } from "./unknown-members.js";

const IDENTIFIER_SIZE = 16;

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

const utf8Decoder = new TextDecoder(
    "utf-8",
    { fatal: true }
);

function invalidPayload() {
    return new Error(
        "Invalid PocketVault vault entry payload."
    );
}

function requireBytes(value, name, length = null) {
    if (!(value instanceof Uint8Array)) {
        throw new TypeError(
            `${name} must be a Uint8Array.`
        );
    }

    if (length !== null && value.length !== length) {
        throw new TypeError(
            `${name} must be exactly ${length} bytes.`
        );
    }
}

function identifierToGuid(bytes) {
    requireBytes(
        bytes,
        "PocketVault EntryId",
        IDENTIFIER_SIZE
    );

    let nonZero = false;

    for (const byte of bytes) {
        if (byte !== 0) {
            nonZero = true;
            break;
        }
    }

    if (!nonZero) {
        throw invalidPayload();
    }

    const hex = Array.from(
        bytes,
        byte => byte.toString(16).padStart(2, "0")
    ).join("");

    return (
        `${hex.slice(0, 8)}-` +
        `${hex.slice(8, 12)}-` +
        `${hex.slice(12, 16)}-` +
        `${hex.slice(16, 20)}-` +
        `${hex.slice(20)}`
    );
}

function requireString(value, limit) {
    if (
        typeof value !== "string" ||
        value.length > limit
    ) {
        throw invalidPayload();
    }

    return value;
}

function isDotNetWhiteSpace(value) {
    if (value.length === 0) {
        return false;
    }

    for (const character of value) {
        const codePoint = character.codePointAt(0);

        const isWhiteSpace =
            (codePoint >= 0x0009 && codePoint <= 0x000D) ||
            codePoint === 0x0020 ||
            codePoint === 0x0085 ||
            codePoint === 0x00A0 ||
            codePoint === 0x1680 ||
            (codePoint >= 0x2000 && codePoint <= 0x200A) ||
            codePoint === 0x2028 ||
            codePoint === 0x2029 ||
            codePoint === 0x202F ||
            codePoint === 0x205F ||
            codePoint === 0x3000;

        if (!isWhiteSpace) {
            return false;
        }
    }

    return true;
}

function requireTags(value) {
    if (value === null || value === undefined) {
        return Object.freeze([]);
    }

    if (
        !Array.isArray(value) ||
        value.length > LIMITS.tagCount
    ) {
        throw invalidPayload();
    }

    const tags = value.map(tag => {
        if (
            typeof tag !== "string" ||
            isDotNetWhiteSpace(tag) ||
            tag.length > LIMITS.tagLength
        ) {
            throw invalidPayload();
        }

        return tag;
    });

    return Object.freeze(tags);
}

export function decodeVaultEntryPayload(
    plaintext,
    expectedEntryId
) {
    requireBytes(
        plaintext,
        "PocketVault vault entry plaintext"
    );

    requireBytes(
        expectedEntryId,
        "PocketVault expected EntryId",
        IDENTIFIER_SIZE
    );

    if (plaintext.length === 0) {
        throw invalidPayload();
    }

    let json;

    try {
        json = utf8Decoder.decode(plaintext);
    } catch {
        throw invalidPayload();
    }

    let payload;
    let unknownMembers = null;

    try {
        payload = JSON.parse(json);
        // ADR-0062 Fase 0: membros que esta versão não conhece guardam-se como texto bruto, para uma
        // regravação os devolver intactos em vez de os apagar em silêncio.
        unknownMembers = extractUnknownMembers(json);
    } catch {
        throw invalidPayload();
    } finally {
        json = null;
    }

    if (
        payload === null ||
        typeof payload !== "object" ||
        Array.isArray(payload)
    ) {
        throw invalidPayload();
    }

    const expectedId =
        identifierToGuid(expectedEntryId);

    if (
        typeof payload.id !== "string" ||
        payload.id.toLowerCase() !== expectedId
    ) {
        throw invalidPayload();
    }

    const name =
        requireString(payload.name, LIMITS.name);

    if (isDotNetWhiteSpace(name)) {
        throw invalidPayload();
    }

    const username =
        requireString(
            payload.username,
            LIMITS.username
        );

    const password =
        requireString(
            payload.password,
            LIMITS.password
        );

    const url =
        requireString(
            payload.url,
            LIMITS.url
        );

    const notes =
        requireString(
            payload.notes,
            LIMITS.notes
        );

    let category = null;

    if (
        payload.category !== null &&
        payload.category !== undefined
    ) {
        category = requireString(
            payload.category,
            LIMITS.category
        );
    }

    const tags = requireTags(payload.tags);

    let isFavorite = false;

    if (payload.isFavorite !== undefined) {
        if (typeof payload.isFavorite !== "boolean") {
            throw invalidPayload();
        }

        isFavorite = payload.isFavorite;
    }

    const entry = {
        id: expectedId,
        name,
        username,
        password,
        url,
        notes,
        category,
        tags,
        isFavorite
    };

    // Não enumerável: cópias (`{ ...entry }`), comparações e a validação estrita da entrada não o veem.
    if (unknownMembers !== null) {
        Object.defineProperty(entry, "unknownMembers", { value: unknownMembers, enumerable: false });
    }

    return Object.freeze(entry);
}
