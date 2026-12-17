// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const ANTIFORGERY_HEADER = "RequestVerificationToken";
const IDEMPOTENCY_HEADER = "Idempotency-Key";
// Espelha PocketVault.Core.Vaults.ClientCapability (um teste compara os dois): 1 = preserva membros desconhecidos.
export const CLIENT_CAPABILITY_HEADER = "X-PV-Client-Capability";
export const CLIENT_CAPABILITY = "1";
const IDENTIFIER_SIZE = 16;
// The same closed vocabulary the W2C route accepts. A client cannot address anything else.
const RECORD_TYPES = Object.freeze(["entries", "notes", "documents"]);
const MAXIMUM_PAGE_RECORDS = 100;
const MAXIMUM_RECORDS = 20_000;
const MAXIMUM_ENVELOPE_BYTES = (1024 * 1024) + 128;
const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

// Three outcomes the UI must treat differently. A conflict is never a transport
// failure: it is the authoritative answer that the local revision is stale.
export class VaultRecordTransportError extends Error {
    /// `network`: o pedido nem chegou ao servidor (sem ligação). `status`: o código HTTP recusado. Só servem para a
    /// mensagem dizer a causa ao utilizador; nunca levam dados do cofre.
    constructor({ network = false, status = null } = {}) {
        super("Encrypted vault records are unavailable.");
        this.name = "VaultRecordTransportError";
        this.network = network === true;
        this.status = Number.isInteger(status) ? status : null;
    }
}

export class VaultRecordSessionError extends Error {
    constructor() {
        super("The web session is not authorized for this vault.");
        this.name = "VaultRecordSessionError";
    }
}

export class VaultRecordConflictError extends Error {
    constructor() {
        super("The encrypted vault record was modified elsewhere.");
        this.name = "VaultRecordConflictError";
    }
}

function fail(detail) {
    throw new VaultRecordTransportError(detail);
}

function requireIdentifier(value) {
    if (!(value instanceof Uint8Array) || value.length !== IDENTIFIER_SIZE ||
        value.every(byte => byte === 0)) {
        fail();
    }

    return value;
}

// PVLT/PVHC encode GUIDs in big-endian network order and the route vocabulary is a
// .NET Guid. These two helpers are the only place the two spellings meet.
export function identifierToGuid(bytes) {
    requireIdentifier(bytes);
    const hex = Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join("");
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

export function guidToIdentifier(value) {
    if (typeof value !== "string" || !GUID_PATTERN.test(value)) {
        fail();
    }

    const hex = value.replaceAll("-", "");
    const bytes = new Uint8Array(IDENTIFIER_SIZE);
    for (let index = 0; index < IDENTIFIER_SIZE; index++) {
        bytes[index] = Number.parseInt(hex.slice(index * 2, (index * 2) + 2), 16);
    }

    return requireIdentifier(bytes);
}

/// A ordem em que o servidor pagina os registos. O armazém SQL Server ordena e compara `uniqueidentifier` por grupos
/// de bytes (os seis últimos primeiro, depois os bytes 8-9, 6-7, 4-5 e 0-3), com os três primeiros grupos em
/// little-endian: NÃO é a ordem do texto do GUID. Esta chave reproduz-a, para que a validação estrita de ordem e do cursor
/// continue a detetar duplicados, saltos e páginas fora de ordem sem recusar uma resposta legítima do servidor.
export function sqlServerGuidSortKey(guid) {
    if (typeof guid !== "string" || !GUID_PATTERN.test(guid)) {
        fail();
    }
    const [a, b, c, d, e] = guid.toLowerCase().split("-");
    const reversed = hex => hex.match(/../g).reverse().join("");
    return e + d + reversed(c) + reversed(b) + reversed(a);
}

export function compareSqlServerGuid(left, right) {
    const a = sqlServerGuidSortKey(left);
    const b = sqlServerGuidSortKey(right);
    return a < b ? -1 : a > b ? 1 : 0;
}

export function toBase64Url(bytes) {
    if (!(bytes instanceof Uint8Array) || bytes.length === 0 ||
        bytes.length > MAXIMUM_ENVELOPE_BYTES) {
        fail();
    }

    let binary = "";
    for (const byte of bytes) {
        binary += String.fromCharCode(byte);
    }

    return btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "");
}

function readBase64Url(value) {
    if (typeof value !== "string" || value.length === 0 || value.includes("=") ||
        !/^[A-Za-z0-9_-]+$/.test(value) || value.length % 4 === 1) {
        fail();
    }

    let binary;
    try {
        const normalized = value.replaceAll("-", "+").replaceAll("_", "/");
        binary = atob(normalized.padEnd(normalized.length + ((4 - normalized.length % 4) % 4), "="));
    } catch {
        fail();
    }

    const bytes = Uint8Array.from(binary, character => character.charCodeAt(0));
    if (bytes.length === 0 || bytes.length > MAXIMUM_ENVELOPE_BYTES || toBase64Url(bytes) !== value) {
        fail();
    }

    return bytes;
}

// Revisions cross the wire as canonical decimal text and live here as BigInt. The range reaches
// 2^62 and a JavaScript number is only exact to 2^53-1, so a revision written by the Desktop
// cannot be carried by a JSON number without silently losing its low bits.
const MINIMUM_REVISION = 1n;
const MAXIMUM_REVISION = 1n << 62n;

function readRevision(value) {
    if (typeof value !== "string" || !/^[1-9][0-9]{0,18}$/.test(value)) {
        fail();
    }

    const revision = BigInt(value);
    if (revision < MINIMUM_REVISION || revision > MAXIMUM_REVISION) {
        fail();
    }

    return revision;
}

function writeRevision(value) {
    if (typeof value !== "bigint") {
        fail();
    }

    return readRevision(value.toString());
}

/// A new revision is random, never a counter: a counter would tell whoever hosts the store how
/// many times each password has been changed, which is what the local vault avoids by the same
/// means. 62 bits of CSPRNG, matching VaultRecordRevision on the Desktop.
function nextRevision(previous) {
    const bytes = new Uint8Array(8);
    let candidate;
    do {
        crypto.getRandomValues(bytes);
        let raw = 0n;
        for (const byte of bytes) {
            raw = (raw << 8n) | BigInt(byte);
        }

        candidate = (raw & ((1n << 62n) - 1n)) + 1n;
    }
    while (candidate === previous);

    return candidate;
}

function requireExactObject(value, properties) {
    if (value === null || typeof value !== "object" || Array.isArray(value)) {
        fail();
    }

    const names = Object.keys(value);
    if (names.length !== properties.length || names.some(name => !properties.includes(name))) {
        fail();
    }
}

function parseRecord(value) {
    requireExactObject(value, ["recordId", "revision", "envelope"]);
    return Object.freeze({
        id: value.recordId,
        recordId: guidToIdentifier(value.recordId),
        revision: readRevision(value.revision),
        envelope: readBase64Url(value.envelope)
    });
}

function parseRecords(value) {
    if (!Array.isArray(value) || value.length > MAXIMUM_RECORDS) {
        fail();
    }

    const identifiers = new Set();
    return Object.freeze(value.map(record => {
        const parsed = parseRecord(record);
        if (identifiers.has(parsed.id)) {
            fail();
        }

        identifiers.add(parsed.id);
        return parsed;
    }));
}

function parseMutation(value) {
    requireExactObject(value, ["recordId", "revision"]);
    guidToIdentifier(value.recordId);
    return Object.freeze({ id: value.recordId, revision: readRevision(value.revision) });
}

function classify(status) {
    if (status === 401 || status === 404) {
        throw new VaultRecordSessionError();
    }

    if (status === 409) {
        throw new VaultRecordConflictError();
    }

    fail({ status });
}

// The browser owns encryption. This module carries only operational metadata and an
// already sealed envelope; no decrypted vault field is in its vocabulary at all.
export function createVaultRecordsClient(recordType, dependencies = {}) {
    if (!RECORD_TYPES.includes(recordType)) {
        fail();
    }

    const fetchImplementation = dependencies.fetch ??
        (typeof fetch === "undefined" ? null : fetch.bind(globalThis));

    async function antiforgery() {
        let response;
        try {
            response = await fetchImplementation("/api/auth/antiforgery", {
                method: "GET",
                cache: "no-store",
                credentials: "same-origin"
            });
        } catch {
            fail();
        }

        if (!response || !response.ok) {
            fail();
        }

        let token;
        try {
            token = (await response.json())?.requestToken;
        } catch {
            fail();
        }

        if (typeof token !== "string" || token.length === 0) {
            fail();
        }

        return token;
    }

    async function send(path, method, body) {
        const headers = { "Accept": "application/json" };
        if (body !== undefined) {
            headers["Content-Type"] = "application/json";
            headers[ANTIFORGERY_HEADER] = await antiforgery();
            // A fresh key per call, so two independent creates are never mistaken for one repeated. A
            // caller that wants to retry the very same write safely supplies its own key
            // generator and reuses the value across its own attempts; this module never assumes that on
            // its own, because it cannot tell a retry from a second, deliberate write.
            headers[IDEMPOTENCY_HEADER] = dependencies.idempotencyKey?.() ?? crypto.randomUUID();
            // ADR-0063 (modo observação): declara que este cliente preserva membros desconhecidos. É uma declaração,
            // não uma prova; o servidor não recusa nada por causa dela nesta fase.
            headers[CLIENT_CAPABILITY_HEADER] = CLIENT_CAPABILITY;
        }

        let response;
        try {
            response = await fetchImplementation(path, {
                method,
                cache: "no-store",
                credentials: "same-origin",
                headers,
                body: body === undefined ? undefined : JSON.stringify(body)
            });
        } catch {
            fail({ network: true });
        }

        if (!response) {
            fail();
        }

        if (!response.ok) {
            classify(response.status);
        }

        return response;
    }

    async function json(response) {
        try {
            return await response.json();
        } catch {
            fail();
        }
    }

    function collection(vaultId) {
        return `/api/vaults/${identifierToGuid(vaultId)}/records/${recordType}`;
    }

    function record(vaultId, recordId) {
        return `${collection(vaultId)}/${identifierToGuid(recordId)}`;
    }

    return Object.freeze({
        get recordType() { return recordType; },
        async list(vaultId) {
            const records = [];
            const recordIdentifiers = new Set();
            const cursors = new Set();
            let after = null;

            while (true) {
                const path = `${collection(vaultId)}?${after === null ? "" : `after=${after}&`}limit=100`;
                const response = await json(await send(path, "GET"));
                requireExactObject(response, ["records", "nextAfter"]);
                const pageRecords = parseRecords(response.records);

                if (pageRecords.length > MAXIMUM_PAGE_RECORDS ||
                    records.length + pageRecords.length > MAXIMUM_RECORDS) {
                    fail();
                }
                // Uma página seguinte tem de continuar DEPOIS do cursor anterior (na ordem do servidor).
                if (after !== null && pageRecords.length > 0 && compareSqlServerGuid(pageRecords[0].id, after) <= 0) {
                    fail();
                }
                for (let index = 0; index < pageRecords.length; index += 1) {
                    const current = pageRecords[index];
                    if (recordIdentifiers.has(current.id) ||
                        (index > 0 && compareSqlServerGuid(pageRecords[index - 1].id, current.id) >= 0)) {
                        fail();
                    }
                    recordIdentifiers.add(current.id);
                    records.push(current);
                }

                if (response.nextAfter === null) {
                    return Object.freeze(records);
                }

                const cursor = response.nextAfter;
                guidToIdentifier(cursor);
                if (pageRecords.length === 0 || pageRecords.at(-1).id !== cursor ||
                    cursors.has(cursor) || (after !== null && compareSqlServerGuid(cursor, after) <= 0)) {
                    fail();
                }
                cursors.add(cursor);
                after = cursor;
            }
        },
        async create(vaultId, recordId, envelope, contentId) {
            const body = {
                recordId: identifierToGuid(recordId),
                revision: nextRevision().toString(),
                envelope: toBase64Url(envelope),
                ...(contentId === undefined ? {} : { contentId: identifierToGuid(contentId) })
            };
            return parseMutation(await json(await send(collection(vaultId), "POST", body)));
        },
        async update(vaultId, recordId, expectedRevision, envelope, previousContentId, contentId) {
            const expected = writeRevision(expectedRevision);
            const body = {
                expectedRevision: expected.toString(),
                revision: nextRevision(expected).toString(),
                envelope: toBase64Url(envelope),
                ...(previousContentId === undefined ? {} : { previousContentId: identifierToGuid(previousContentId) }),
                ...(contentId === undefined ? {} : { contentId: identifierToGuid(contentId) })
            };
            return parseMutation(await json(await send(record(vaultId, recordId), "PUT", body)));
        },
        async remove(vaultId, recordId, expectedRevision, contentId) {
            const expected = writeRevision(expectedRevision);
            await send(record(vaultId, recordId), "DELETE", {
                expectedRevision: expected.toString(),
                revision: nextRevision(expected).toString(),
                ...(contentId === undefined ? {} : { contentId: identifierToGuid(contentId) })
            });
        }
    });
}
