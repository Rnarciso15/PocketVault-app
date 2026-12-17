// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// I3 (revisão .NET de 2026-11-18): quando /api/vault/replica responde 413 `replica-too-large`, o cliente lê o snapshot paginado
// (sync-snapshots) em vez de falhar. Dados sintéticos; o fetch é uma dupla sem rede.
import test from "node:test";
import assert from "node:assert/strict";
import {
    BrowserEncryptedReplicaError,
    EncryptedReplicaFallbackError,
    EncryptedReplicaSessionError,
    fetchEncryptedVaultSnapshot,
    isReplicaSnapshotMissing
} from "../../src/PocketVault.Web/Client/security/encrypted-vault-replica-transport.js";

const b64 = bytes => Buffer.from(bytes).toString("base64url");
const bytesOf = (start, length = 16) => Uint8Array.from({ length }, (_, index) => (start + index) % 250 + 1);
const guidOf = bytes => {
    const hex = Buffer.from(bytes).toString("hex");
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
};

const VAULT = bytesOf(1);
const header = () => ({
    formatVersion: 2, schemaVersion: 1, vaultId: b64(VAULT), kdfAlgorithm: 1,
    kdfMemoryKiB: 262144, kdfIterations: 3, kdfParallelism: 4,
    salt: b64(bytesOf(17)), vaultKeyId: b64(bytesOf(33)), wrappedVaultKey: b64(Uint8Array.of(1, 2, 3, 4))
});
const tooLarge = (overrides = {}) => ({ status: 413, body: { type: "about:blank", title: "x", status: 413, error: "replica-too-large", header: header(), ...overrides } });
const record = (recordType, seed, revision = "7") => ({ recordType, recordId: guidOf(bytesOf(seed)), revision, envelope: b64(Uint8Array.of(seed, 9, 9, 9)) });

function response(status, body, headers = {}) {
    return { ok: status >= 200 && status < 300, status, headers: { get: name => headers[name] ?? headers[name.toLowerCase()] ?? null }, json: async () => body };
}

/** Servidor sintético: respostas por rota; guarda os pedidos. */
function server({ replica = tooLarge(), pages = [[]], create = { status: 200 }, onPage = null, antiforgery = { status: 200 } } = {}) {
    const requests = [];
    const fetchImplementation = async (path, options = {}) => {
        requests.push({ path, options });
        if (path === "/api/vault/replica") return response(replica.status, replica.body, replica.headers);
        if (path === "/api/auth/antiforgery") return antiforgery.status === 200 ? response(200, { requestToken: "synthetic-token" }) : response(antiforgery.status, {});
        if (path === `/api/vaults/${guidOf(VAULT)}/sync-snapshots` && options.method === "POST") {
            return create.status === 200
                ? response(200, { snapshotId: "11111111-1111-1111-1111-111111111111", storeVersion: "5", expiresUtc: "2026-11-18T12:00:00Z" })
                : response(create.status, {});
        }
        const match = /^\/api\/vaults\/([^/]+)\/sync-snapshots\/11111111-1111-1111-1111-111111111111\?offset=(\d+)$/.exec(path);
        if (match && match[1] === guidOf(VAULT)) {
            const offset = Number(match[2]);
            const override = onPage?.(offset, requests);
            if (override) return override;
            let index = 0, seen = 0;
            while (index < pages.length && seen + pages[index].length <= offset) { seen += pages[index].length; index += 1; }
            const page = pages[index] ?? [];
            return response(200, { storeVersion: "5", snapshotId: "11111111-1111-1111-1111-111111111111", records: page, hasMore: index < pages.length - 1 });
        }
        return response(404, {});
    };
    return { fetchImplementation, requests };
}

const noSleep = async () => {};

test("413 replica-too-large reads the paginated snapshot and returns the same shape as the single replica", async () => {
    const entry1 = record("entries", 50), entry2 = record("entries", 60), note = record("notes", 70), doc = record("documents", 80);
    const { fetchImplementation, requests } = server({ pages: [[entry1, note], [doc, entry2]] });

    const snapshot = await fetchEncryptedVaultSnapshot(fetchImplementation, { sleep: noSleep });

    assert.equal(snapshot.version, 2);
    assert.deepEqual(Array.from(snapshot.header.vaultId), Array.from(VAULT));
    assert.equal(snapshot.header.kdfParameters.memoryKiB, 262144);
    assert.equal(snapshot.entries.length, 2);
    assert.deepEqual(Array.from(snapshot.entries[0].entryId), Array.from(bytesOf(50)));
    assert.deepEqual(Array.from(snapshot.entries[1].envelope), [60, 9, 9, 9]);
    assert.equal(snapshot.notes.length, 1);
    assert.deepEqual(Array.from(snapshot.notes[0].noteId), Array.from(bytesOf(70)));
    assert.equal(snapshot.updatedUtc, null);
    assert.ok(Object.isFrozen(snapshot));
    assert.ok(snapshot.entries[0].entryId instanceof Uint8Array);

    const paths = requests.map(request => request.path);
    assert.deepEqual(paths.slice(0, 3), ["/api/vault/replica", "/api/auth/antiforgery", `/api/vaults/${guidOf(VAULT)}/sync-snapshots`]);
    assert.ok(paths.includes(`/api/vaults/${guidOf(VAULT)}/sync-snapshots/11111111-1111-1111-1111-111111111111?offset=0`));
    assert.ok(paths.includes(`/api/vaults/${guidOf(VAULT)}/sync-snapshots/11111111-1111-1111-1111-111111111111?offset=2`));
    const create = requests.find(request => request.options.method === "POST");
    assert.equal(create.options.headers.RequestVerificationToken, "synthetic-token");
    assert.equal(create.options.credentials, "same-origin");
    assert.equal(create.options.cache, "no-store");
    for (const request of requests) assert.equal(request.options.credentials, "same-origin");
});

test("a single-response replica is untouched and never touches the paginated routes", async () => {
    const replica = { status: 200, body: { version: 2, header: header(), entries: [{ entryId: b64(bytesOf(50)), envelope: b64(Uint8Array.of(5)) }], notes: [] }, headers: { "Last-Modified": "Wed, 18 Nov 2026 10:00:00 GMT" } };
    const { fetchImplementation, requests } = server({ replica });

    const snapshot = await fetchEncryptedVaultSnapshot(fetchImplementation, { sleep: noSleep });

    assert.equal(snapshot.entries.length, 1);
    assert.equal(snapshot.updatedUtc, Date.parse("Wed, 18 Nov 2026 10:00:00 GMT"));
    assert.deepEqual(requests.map(request => request.path), ["/api/vault/replica"]);
});

test("other statuses keep their previous meaning (500 unavailable, 401 session ended, 413 with another error)", async () => {
    await assert.rejects(fetchEncryptedVaultSnapshot(server({ replica: { status: 500, body: {} } }).fetchImplementation, { sleep: noSleep }),
        error => error instanceof BrowserEncryptedReplicaError);
    await assert.rejects(fetchEncryptedVaultSnapshot(server({ replica: { status: 401, body: {} } }).fetchImplementation, { sleep: noSleep }),
        error => error instanceof EncryptedReplicaSessionError);
    const other = server({ replica: tooLarge({ error: "something-else" }) });
    await assert.rejects(fetchEncryptedVaultSnapshot(other.fetchImplementation, { sleep: noSleep }), error => error instanceof BrowserEncryptedReplicaError);
    assert.deepEqual(other.requests.map(request => request.path), ["/api/vault/replica"]);
});

test("a rate-limited page waits for Retry-After and retries the same page", async () => {
    const waits = [];
    let limited = 0;
    const { fetchImplementation } = server({
        pages: [[record("entries", 50)]],
        onPage: offset => (offset === 0 && limited++ < 2) ? response(429, {}, { "Retry-After": "7" }) : null
    });

    const snapshot = await fetchEncryptedVaultSnapshot(fetchImplementation, { sleep: async ms => { waits.push(ms); } });

    assert.equal(snapshot.entries.length, 1);
    assert.deepEqual(waits, [7000, 7000]);
});

test("every fallback failure is the dedicated error so the page shows a clear message instead of a generic one", async () => {
    const cases = {
        "snapshot cannot be created": server({ create: { status: 503 } }),
        "anti-forgery unavailable": server({ antiforgery: { status: 500 } }),
        "413 without the header": server({ replica: tooLarge({ header: undefined }) }),
        "snapshot expired": server({ pages: [[record("entries", 50)]], onPage: () => response(404, {}) }),
        "page errors": server({ pages: [[record("entries", 50)]], onPage: () => response(500, {}) }),
        "unknown record type": server({ pages: [[record("passwords", 50)]] }),
        "duplicated record": server({ pages: [[record("entries", 50), record("entries", 50)]] }),
        "malformed envelope": server({ pages: [[{ ...record("entries", 50), envelope: "not base64!" }]] }),
        "malformed record id": server({ pages: [[{ ...record("entries", 50), recordId: "not-a-guid" }]] }),
        "extra property": server({ pages: [[{ ...record("entries", 50), plaintext: "x" }]] }),
        "has more but no records": server({ onPage: () => response(200, { storeVersion: "5", snapshotId: "11111111-1111-1111-1111-111111111111", records: [], hasMore: true }) })
    };
    for (const [name, harness] of Object.entries(cases)) {
        await assert.rejects(fetchEncryptedVaultSnapshot(harness.fetchImplementation, { sleep: noSleep }),
            error => error instanceof EncryptedReplicaFallbackError && error.name === "EncryptedReplicaFallbackError", name);
        // Falha depressa: nenhum caso pode entrar num ciclo de páginas.
        assert.ok(harness.requests.length < 10, `${name}: ${harness.requests.length} pedidos`);
    }
});

test("a session that ends during the fallback is a session error, not a fallback failure", async () => {
    const { fetchImplementation } = server({ pages: [[record("entries", 50)]], onPage: () => response(401, {}) });
    await assert.rejects(fetchEncryptedVaultSnapshot(fetchImplementation, { sleep: noSleep }), error => error instanceof EncryptedReplicaSessionError);
    const { fetchImplementation: createDenied } = server({ create: { status: 401 } });
    await assert.rejects(fetchEncryptedVaultSnapshot(createDenied, { sleep: noSleep }), error => error instanceof EncryptedReplicaSessionError);
});

test("the fallback gives up after a bounded number of rate-limit retries", async () => {
    const waits = [];
    const { fetchImplementation } = server({ pages: [[record("entries", 50)]], onPage: () => response(429, {}, { "Retry-After": "1" }) });
    await assert.rejects(fetchEncryptedVaultSnapshot(fetchImplementation, { sleep: async ms => { waits.push(ms); } }),
        error => error instanceof EncryptedReplicaFallbackError);
    assert.ok(waits.length >= 1 && waits.length <= 20);
});

test("a fallback failure is never mistaken for a missing vault that the page would try to create", () => {
    assert.equal(isReplicaSnapshotMissing(new EncryptedReplicaFallbackError()), false);
    assert.equal(isReplicaSnapshotMissing(new EncryptedReplicaSessionError()), false);
    assert.equal(isReplicaSnapshotMissing(new BrowserEncryptedReplicaError()), true);
});

test("the vault page uses the replica rule for a missing vault and shows a clear pt-PT message when the fallback fails", async () => {
    const { readFile } = await import("node:fs/promises");
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.ok(source.includes("deps.isSnapshotMissing ?? isReplicaSnapshotMissing"));
    assert.ok(source.includes('error?.name === "EncryptedReplicaFallbackError" ? LARGE_VAULT_READ_FAILED'));
    assert.match(source, /const LARGE_VAULT_READ_FAILED = "O cofre é grande e não foi possível lê-lo por partes agora\./);
});

test("a busy replica (503 replica-busy) is retried after Retry-After and a persistent one ends as unavailable", async () => {
    const waits = [];
    let busy = 2;
    const replica = { status: 200, body: { version: 2, header: header(), entries: [], notes: [] } };
    const requests = [];
    const fetchImplementation = async path => {
        requests.push(path);
        return busy-- > 0 ? response(503, { error: "replica-busy" }, { "Retry-After": "2" }) : response(replica.status, replica.body);
    };

    const snapshot = await fetchEncryptedVaultSnapshot(fetchImplementation, { sleep: async ms => { waits.push(ms); } });

    assert.equal(snapshot.entries.length, 0);
    assert.deepEqual(waits, [2000, 2000]);
    assert.equal(requests.length, 3);

    const always = async () => response(503, { error: "replica-busy" }, { "Retry-After": "2" });
    const slept = [];
    await assert.rejects(fetchEncryptedVaultSnapshot(always, { sleep: async ms => { slept.push(ms); } }), error => error instanceof BrowserEncryptedReplicaError);
    assert.equal(slept.length, 3);

    // Um 503 que não é «ocupado» (falha do armazenamento) não se repete.
    let calls = 0;
    await assert.rejects(fetchEncryptedVaultSnapshot(async () => { calls += 1; return response(503, { title: "Vault data is unavailable." }); }, { sleep: noSleep }),
        error => error instanceof BrowserEncryptedReplicaError);
    assert.equal(calls, 1);
});
