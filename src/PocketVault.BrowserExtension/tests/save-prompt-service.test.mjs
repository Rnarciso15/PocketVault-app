// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createSavePromptService, SAVE_PROMPT_TTL_MS } from "../src/save-prompt/save-prompt-service.js";
import { createNeverList } from "../src/save-prompt/never-list.js";
import { savePromptSite } from "../src/save-prompt/site.js";
import { normalizeServiceHost } from "../../../branding/services/service-icon.js";
import { createCredentialWriter } from "../src/worker/save-prompt-wiring.js";
import { createEntryUpload, ENTRY_WRITE_SCOPE } from "../src/auth/entry-upload.js";

const runtime = { id: "ext-id", getURL: path => `chrome-extension://ext-id/${path}` };
const SECRET = "Synthetic-Secret-1";
const BAR_URL = runtime.getURL("save-prompt/bar.html");
const LOGIN = "https://login.example.com";
const WWW = "https://www.example.com";
const claimFrom = parentOrigin => ({ type: "SAVE_PROMPT_CLAIM", parentOrigin });
const CLAIM = claimFrom(LOGIN);

function contentSender({ tabId = 7, url = "https://login.example.com/signin", frameId = 0, documentId = "doc-1", id = runtime.id } = {}) {
    return { id, url, frameId, documentId, tab: { id: tabId, url } };
}
function barSender({ tabId = 7, documentId = "bar-1", url = BAR_URL, frameId = 3, ...rest } = {}) {
    return { id: runtime.id, url, frameId, documentId, tab: { id: tabId, url: "https://www.example.com/home" }, ...rest };
}
function memoryStorage() {
    const data = {};
    const writes = [];
    return {
        writes, data,
        local: {
            async get(key) { return { [key]: data[key] }; },
            async set(values) { writes.push(JSON.stringify(values)); Object.assign(data, structuredClone(values)); }
        }
    };
}
const OK_WRITER = Object.freeze({ async save() { return { ok: true }; } });
function harness({ context = {}, matches = [], writer = OK_WRITER, storage = memoryStorage(), isExcludedOrigin, isEnabled } = {}) {
    let clock = 1_000;
    const timers = new Map();
    let nextTimer = 1;
    let lastNonce = null;
    const listeners = { updated: [], removed: [] };
    const neverList = createNeverList({ storage });
    const compareCalls = [];
    const service = createSavePromptService({
        runtime,
        tabs: { onUpdated: { addListener: fn => listeners.updated.push(fn) }, onRemoved: { addListener: fn => listeners.removed.push(fn) } },
        neverList,
        getContext: async () => ({ mode: "WEB", authenticated: true, unlocked: true, vaultId: "vault-1", generation: 4, ...context }),
        // `context` é lido em cada chamada: os testes mudam-no entre a captura e a decisão.
        findExisting: async request => { compareCalls.push({ ...request }); return { matches }; },
        writer,
        isExcludedOrigin,
        ...(isEnabled ? { isEnabled } : {}),
        now: () => clock,
        setTimeout: (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + ms }); return id; },
        clearTimeout: id => timers.delete(id)
    });
    return {
        service, storage, neverList, compareCalls, listeners,
        advance(ms) { clock += ms; for (const [id, timer] of [...timers]) if (timer.at <= clock) { timers.delete(id); timer.fn(); } },
        // Simula o iframe legítimo: a reclamação leva o nonce que o worker devolveu em `show: true`.
        // `send` com `nonce` explícito (ou `null`) é enviado tal e qual.
        async send(message, sender) {
            const outgoing = message?.type === "SAVE_PROMPT_CLAIM" && !("nonce" in message) && lastNonce ? { ...message, nonce: lastNonce } : message;
            const response = await service.handleMessage(outgoing?.nonce === null ? (({ nonce, ...rest }) => rest)(outgoing) : outgoing, sender);
            if (response?.show === true && typeof response.nonce === "string") lastNonce = response.nonce;
            return response;
        }
    };
}
const candidate = (overrides = {}) => ({ type: "SAVE_CANDIDATE", kind: "login", username: "ana@example.test", password: SECRET, ...overrides });

test("update carries server revision through the prompt and conflicts never create another entry", async () => {
    for (const concurrentChange of [false, true]) {
        const vaultId = "11111111-1111-4111-8111-111111111111", entryId = "22222222-2222-4222-8222-222222222222";
        let serverRevision = concurrentChange ? "2" : "1";
        const calls = [];
        const upload = createEntryUpload({ serverOrigin: "https://vault.example.test", getScope: async () => ENTRY_WRITE_SCOPE,
            account: { getAccessToken: async () => "synthetic-token" }, uuid: () => entryId,
            fetch: async (url, options) => {
                calls.push({ url, options });
                const request = JSON.parse(options.body);
                if (request.expectedRevision !== serverRevision) return { status: 409 };
                serverRevision = request.revision;
                return { status: 200 };
            } });
        const writer = createCredentialWriter({ upload, sendOffscreen: async () => ({ type: "SAVE_CANDIDATE_ENCRYPTED", entryId, envelope: "Q0lQSEVS" }) });
        const h = harness({ context: { vaultId }, writer, matches: [{ entryId, name: "Example", envelope: "UFJFVklPVVM", revision: "1", sameUsername: true, samePassword: false }] });
        await captureAndShow(h);
        const message = { type: "SAVE_PROMPT_DECISION", decision: "UPDATE" };
        const result = await h.send(message, barSender());
        assert.equal(result.state, concurrentChange ? "FAILED_RETRY" : "UPDATED");
        assert.equal(calls.length, 1);
        assert.equal(calls[0].options.method, "PUT");
        assert.equal(JSON.parse(calls[0].options.body).expectedRevision, "1");
        assert.equal(serverRevision, "2");
        // Em conflito o pedido fica retido (só em memória) para «Tentar novamente»; nunca cria outra entrada (só PUT).
        assert.equal(h.service.hasRetainedPassword(), concurrentChange);
        await h.send(message, barSender());
        assert.equal(calls.length, concurrentChange ? 2 : 1);
        assert.ok(calls.every(call => call.options.method === "PUT"));
    }
});

async function captureAndShow(h, { navigate = true } = {}) {
    assert.equal((await h.send(candidate(), contentSender())).state, "CAPTURED");
    const shown = navigate
        ? await h.send({ type: "SAVE_PROMPT_QUERY" }, contentSender({ url: "https://www.example.com/home", documentId: "doc-2" }))
        : await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    assert.equal(shown.show, true);
    return h.send(claimFrom(navigate ? WWW : LOGIN), barSender());
}

test("site key uses the top-frame URL and the icon catalogue normalisation (parity)", () => {
    for (const url of ["https://www.Example.com./login", "https://accounts.google.com/x", "https://github.com", "https://sub.domain.example.co.uk/a?b#c", "https://192.168.1.10/"]) {
        assert.equal(savePromptSite(url).key, normalizeServiceHost(url));
    }
    assert.equal(savePromptSite("http://localhost:5173/login").key, "localhost");
    assert.equal(savePromptSite("http://127.0.0.1:8080/").key, "127.0.0.1");
    for (const url of ["http://example.com/", "file:///C:/x.html", "ftp://example.com", "https://user:pw@example.com/", "javascript:alert(1)", "chrome-extension://ext-id/popup/index.html", "", null]) {
        assert.equal(savePromptSite(url), null, String(url));
    }
    assert.equal(savePromptSite("https://login.example.com/").site, savePromptSite("https://www.example.com/").site);
    assert.notEqual(savePromptSite("https://example.com/").site, savePromptSite("https://example.org/").site);
});

test("captures only from the extension's own top-frame content script on a safe page", async () => {
    const h = harness();
    for (const sender of [
        contentSender({ id: "other-extension" }),
        contentSender({ frameId: 2 }),
        contentSender({ url: "http://example.com/login" }),
        contentSender({ url: "file:///C:/login.html" }),
        { id: runtime.id, url: runtime.getURL("popup/index.html") },
        barSender(),
        null
    ]) assert.equal((await h.send(candidate(), sender)).ok, false);
    assert.equal(h.service.pendingCount(), 0);
});

test("MUTATION GUARD: rejects messages carrying a page-chosen domain or extra fields", async () => {
    const h = harness();
    for (const message of [
        candidate({ host: "bank.example" }), candidate({ url: "https://bank.example/" }), candidate({ origin: "https://bank.example" }),
        candidate({ kind: "payment" }), candidate({ password: "" }), candidate({ password: "x".repeat(4097) }), candidate({ username: 7 }),
        { type: "SAVE_CANDIDATE", kind: "login", username: "ana" }
    ]) assert.equal((await h.send(message, contentSender())).ok, false);
    assert.equal(h.service.pendingCount(), 0);
});

test("MUTATION GUARD: the saved domain is the sender's top-frame host, never page data", async () => {
    const h = harness();
    const view = await captureAndShow(h);
    assert.equal(view.ok, true);
    assert.equal(view.host, "login.example.com");
    assert.equal(view.suggestedName, "login.example.com");
});

test("view sent to the bar never contains the password", async () => {
    const h = harness();
    const view = await captureAndShow(h);
    assert.equal(JSON.stringify(view).includes(SECRET), false);
    assert.deepEqual(Object.keys(view).sort(), ["canUpdate", "host", "kind", "ok", "state", "suggestedName", "username"]);
});

test("SPA path: settled from the same document shows the prompt", async () => {
    const h = harness();
    const view = await captureAndShow(h, { navigate: false });
    assert.equal(view.state, "OFFER");
});

test("navigation to another registrable domain discards the candidate", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    const shown = await h.send({ type: "SAVE_PROMPT_QUERY" }, contentSender({ url: "https://evil.example.org/", documentId: "doc-2" }));
    assert.equal(shown.show, false);
    assert.equal(h.service.pendingCount(), 0);
    await h.send(candidate(), contentSender());
    h.listeners.updated.forEach(fn => fn(7, { url: "https://other.example.net/" }));
    assert.equal(h.service.pendingCount(), 0);
});

test("tab close and lock invalidate drop the password", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    assert.equal(h.service.hasRetainedPassword(), true);
    h.listeners.removed.forEach(fn => fn(7));
    assert.equal(h.service.hasRetainedPassword(), false);
    await h.send(candidate(), contentSender());
    h.service.invalidate();
    assert.equal(h.service.hasRetainedPassword(), false);
    assert.equal(h.service.pendingCount(), 0);
});

test("candidate expires after the short TTL", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    h.advance(SAVE_PROMPT_TTL_MS - 1);
    assert.equal(h.service.pendingCount(), 1);
    h.advance(1);
    assert.equal(h.service.pendingCount(), 0);
    assert.equal(h.service.hasRetainedPassword(), false);
    assert.ok(SAVE_PROMPT_TTL_MS <= 120_000);
});

test("locked vault: no password is retained and the bar only informs", async () => {
    const h = harness({ context: { unlocked: false, vaultId: null } });
    assert.equal((await h.send(candidate(), contentSender())).state, "CAPTURED");
    assert.equal(h.service.hasRetainedPassword(), false);
    const view = await (async () => {
        await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
        return h.send(CLAIM, barSender());
    })();
    assert.equal(view.state, "LOCKED_NOTICE");
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, barSender())).state, "FAILED");
});

test("not in Cloud mode or signed out: nothing is captured", async () => {
    for (const context of [{ mode: "DESKTOP" }, { authenticated: false }]) {
        const h = harness({ context });
        assert.equal((await h.send(candidate(), contentSender())).state, "IGNORED");
        assert.equal(h.service.pendingCount(), 0);
    }
});

test("never list is respected before retaining anything and stores only the normalised host", async () => {
    const storage = memoryStorage();
    const h = harness({ storage });
    await captureAndShow(h);
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "NEVER" }, barSender())).state, "NEVER_SAVED");
    assert.deepEqual(await h.neverList.list(), ["login.example.com"]);
    assert.equal((await h.send(candidate(), contentSender())).state, "IGNORED");
    assert.equal((await h.send(candidate(), contentSender({ url: "https://www.login.example.com/x" }))).state, "IGNORED");
    assert.equal((await h.send(candidate(), contentSender({ url: "https://example.com/x" }))).state, "CAPTURED", "sem herança para outros hosts");
    assert.equal(storage.writes.some(write => write.includes(SECRET) || write.includes("ana@example.test")), false);
});

test("MUTATION GUARD: the password never reaches extension storage on any decision", async () => {
    for (const decision of ["SAVE", "UPDATE", "NOT_NOW", "NEVER", "CLOSE"]) {
        const storage = memoryStorage();
        const h = harness({ storage, matches: [{ entryId: "00000000-0000-4000-8000-000000000001", name: "Example", sameUsername: true, samePassword: false }] });
        await captureAndShow(h);
        await h.send({ type: "SAVE_PROMPT_DECISION", decision }, barSender());
        assert.equal(storage.writes.some(write => write.includes(SECRET)), false, decision);
        assert.equal(h.service.hasRetainedPassword(), false, decision);
    }
});

test("MUTATION GUARD: without a vault writer nothing is captured or retained", async () => {
    const h = harness({ writer: null });
    assert.equal((await h.send(candidate(), contentSender())).state, "IGNORED");
    assert.equal(h.service.pendingCount(), 0);
    assert.equal(h.service.hasRetainedPassword(), false);
    assert.equal((await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender())).show, false);
});

test("MUTATION GUARD: the PocketVault server origin never produces a candidate", async () => {
    const h = harness({ isExcludedOrigin: origin => origin === "https://vault.example.test" });
    const sender = contentSender({ url: "https://vault.example.test/login" });
    assert.equal((await h.send(candidate(), sender)).state, "IGNORED");
    assert.equal(h.service.hasRetainedPassword(), false);
    assert.equal((await h.send(candidate(), contentSender())).state, "CAPTURED");
});

test("a decision is refused once the vault is locked or another vault is open", async () => {
    for (const change of [{ unlocked: false }, { vaultId: "vault-2" }, { generation: 5 }, { authenticated: false }]) {
        const calls = [];
        const context = {};
        const h = harness({ context, writer: { async save(request) { calls.push(request); return { ok: true }; } } });
        await captureAndShow(h);
        Object.assign(context, change);
        assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, barSender())).state, "FAILED", JSON.stringify(change));
        assert.equal(calls.length, 0, "MUTATION GUARD: o cofre só é escrito desbloqueado e na mesma sessão");
        assert.equal(h.service.hasRetainedPassword(), false);
    }
});

test("save with a writer passes the derived origin, edits and password once, then clears", async () => {
    const calls = [];
    const writer = { async save(request) { calls.push({ ...request }); return { ok: true }; } };
    const h = harness({ writer });
    await captureAndShow(h);
    const result = await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE", edits: { name: "Exemplo", username: "ana", folder: "Pessoal" } }, barSender());
    assert.equal(result.state, "SAVED");
    assert.deepEqual(calls, [{ vaultId: "vault-1", entryId: null, existingEnvelope: null, url: "https://login.example.com/", name: "Exemplo", username: "ana", password: SECRET, category: "Pessoal" }]);
    assert.equal(JSON.stringify(result).includes(SECRET), false);
});

test("same user and same password already saved: no prompt", async () => {
    const h = harness({ matches: [{ entryId: "00000000-0000-4000-8000-000000000001", name: "Example", sameUsername: true, samePassword: true }] });
    await h.send(candidate(), contentSender());
    assert.equal((await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender())).show, false);
    assert.equal(h.service.pendingCount(), 0);
});

test("same user with a different password offers update and update targets that entry", async () => {
    const calls = [];
    const writer = { async save(request) { calls.push([request.entryId, request.existingEnvelope]); return { ok: true }; } };
    const h = harness({ writer, matches: [{ entryId: "00000000-0000-4000-8000-000000000001", name: "Example", sameUsername: true, samePassword: false, envelope: "RU5W" }] });
    const view = await captureAndShow(h);
    assert.equal(view.canUpdate, true);
    assert.equal(h.compareCalls[0].pageUrl, "https://login.example.com/signin");
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "UPDATE" }, barSender())).state, "UPDATED");
    assert.deepEqual(calls, [["00000000-0000-4000-8000-000000000001", "RU5W"]]);
});

test("update is refused when there is no matching entry", async () => {
    const h = harness();
    const view = await captureAndShow(h);
    assert.equal(view.canUpdate, false);
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "UPDATE" }, barSender())).ok, false);
});

test("claims and decisions are accepted only from the extension bar in the same tab", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    for (const sender of [
        contentSender(), barSender({ tabId: 8 }), barSender({ url: `${BAR_URL}?x=1` }), barSender({ url: "https://www.example.com/save-prompt/bar.html" }),
        { ...barSender(), id: "other-extension" }, barSender({ frameId: 0 })
    ]) assert.equal((await h.send(CLAIM, sender)).ok, false);
    assert.equal((await h.send(CLAIM, barSender())).ok, true);
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, contentSender())).ok, false);
});

test("MUTATION GUARD: o dominio de confianca e o registavel (eTLD+1), tambem em sufixos publicos e privados", () => {
    assert.equal(savePromptSite("https://a.example.co.uk/").site, "example.co.uk");
    assert.equal(savePromptSite("https://login.example.co.uk/").site, savePromptSite("https://www.example.co.uk/").site);
    assert.notEqual(savePromptSite("https://evil.co.uk/").site, savePromptSite("https://bank.co.uk/").site);
    assert.notEqual(savePromptSite("https://alice.github.io/").site, savePromptSite("https://bob.github.io/").site);
    assert.equal(savePromptSite("http://localhost:3000/").site, "localhost");
    assert.equal(savePromptSite("https://192.168.1.10/").site, "192.168.1.10");
});

test("MUTATION GUARD: so o documento da barra que reclamou o pedido pode decidir (nem antes, nem outro)", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, barSender({ documentId: "bar-1" }))).ok, false, "antes de reclamar");
    assert.equal((await h.send(CLAIM, barSender({ documentId: "bar-1" }))).ok, true);
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, barSender({ documentId: "bar-other" }))).ok, false, "outro documento");
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, barSender({ documentId: "bar-1" }))).state, "SAVED");
});
test("a second bar document cannot claim the prompt again (single-use nonce) and does not discard the first claim", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    assert.equal((await h.send(CLAIM, barSender({ documentId: "bar-1" }))).ok, true);
    assert.equal((await h.send(CLAIM, barSender({ documentId: "bar-2" }))).ok, false);
    assert.equal(h.service.pendingCount(), 1, "uma reclamação sem nonce não apaga o pedido do iframe legítimo");
});

test("tampering or Esc reported by the content script discards the candidate", async () => {
    for (const type of ["SAVE_PROMPT_TAMPERED", "SAVE_PROMPT_DISMISS", "SAVE_CANDIDATE_DISCARD"]) {
        const h = harness();
        await h.send(candidate(), contentSender());
        await h.send({ type }, contentSender({ tabId: 9 }));
        assert.equal(h.service.pendingCount(), 1, "outro separador não interfere");
        await h.send({ type }, contentSender());
        assert.equal(h.service.pendingCount(), 0, type);
    }
});

test("edits are validated strictly", async () => {
    const h = harness({ writer: { async save() { return { ok: true }; } } });
    for (const edits of [{ name: "x".repeat(513) }, { username: 5 }, { folder: "f".repeat(513) }, { name: "a", extra: 1 }, "x", [1]]) {
        await captureAndShow(h);
        assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE", edits }, barSender())).ok, false);
        await h.send({ type: "SAVE_PROMPT_DECISION", decision: "CLOSE" }, barSender());
    }
    await captureAndShow(h);
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "NOT_NOW", extra: true }, barSender())).ok, false);
});

test("a newer submission in the same tab replaces the older candidate; global cap holds", async () => {
    const h = harness();
    await h.send(candidate({ password: "Synthetic-A" }), contentSender());
    await h.send(candidate({ password: "Synthetic-B" }), contentSender());
    assert.equal(h.service.pendingCount(), 1);
    for (let tabId = 20; tabId < 40; tabId++) await h.send(candidate(), contentSender({ tabId }));
    assert.ok(h.service.pendingCount() <= 8);
});

test("errors from the vault comparison fail closed without leaking", async () => {
    const service = createSavePromptService({
        runtime, tabs: {}, neverList: createNeverList({ storage: memoryStorage() }),
        getContext: async () => ({ mode: "WEB", authenticated: true, unlocked: true, vaultId: "vault-1", generation: 1 }),
        findExisting: async () => { throw new Error(SECRET); }, writer: OK_WRITER
    });
    await service.handleMessage(candidate(), contentSender());
    const result = await service.handleMessage({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    assert.equal(result.show, false);
    assert.equal(JSON.stringify(result).includes(SECRET), false);
    assert.equal(service.pendingCount(), 0);
});

test("unknown message types are not handled by the service", () => {
    const h = harness();
    assert.equal(h.service.handles({ type: "GET_STATUS" }), false);
    assert.equal(h.service.handles({ type: "SAVE_CANDIDATE" }), true);
});

test("never list validates hosts and supports removal", async () => {
    const storage = memoryStorage();
    const list = createNeverList({ storage });
    await list.add("example.com");
    await list.add("example.com");
    await assert.rejects(list.add("https://evil.example/"));
    await assert.rejects(list.add("<script>"));
    await assert.rejects(list.add(""));
    assert.deepEqual(await list.list(), ["example.com"]);
    assert.equal(await list.has("example.com"), true);
    await list.remove("example.com");
    assert.deepEqual(await list.list(), []);
    storage.data.savePromptNeverSites = ["ok.example", 7, "bad host", "x".repeat(300)];
    assert.deepEqual(await list.list(), ["ok.example"], "valores corrompidos são ignorados");
});

test("MUTATION GUARD (I1): com a opcao desligada nada e capturado, mostrado nem reclamado, mesmo em separadores ja abertos", async () => {
    const state = { enabled: true };
    const h = harness({ isEnabled: async () => state.enabled });
    await h.send(candidate(), contentSender());
    await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    state.enabled = false;
    assert.equal((await h.send(CLAIM, barSender())).ok, false, "CLAIM");
    assert.equal((await h.send(candidate(), contentSender({ tabId: 9 }))).ok, false, "SAVE_CANDIDATE");
    assert.equal((await h.send({ type: "SAVE_PROMPT_QUERY" }, contentSender())).ok, false, "QUERY");
    assert.equal((await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender())).ok, false, "SETTLED");
    assert.equal(h.service.hasRetainedPassword(), false, "a reclamacao recusada descarta o pedido");
    state.enabled = true;
    assert.equal((await h.send(candidate(), contentSender())).state, "CAPTURED");
});

test("MUTATION GUARD (I1): permission revogada depois da reclamacao impede guardar e descarta a password", async () => {
    const state = { enabled: true };
    let saves = 0;
    const h = harness({ isEnabled: async () => state.enabled, writer: { async save() { saves++; return { ok: true }; } } });
    await captureAndShow(h);
    assert.equal(h.service.hasRetainedPassword(), true);

    state.enabled = false;
    const result = await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, barSender());

    assert.equal(result.ok, false);
    assert.equal(saves, 0);
    assert.equal(h.service.pendingCount(), 0);
    assert.equal(h.service.hasRetainedPassword(), false);
});

test("MUTATION GUARD (I1): se isEnabled falha, a funcionalidade conta como desligada", async () => {
    const h = harness({ isEnabled: async () => { throw new Error("sem API"); } });
    assert.equal((await h.send(candidate(), contentSender())).ok, false);
    assert.equal(h.service.pendingCount(), 0);
});

test("MUTATION GUARD (I2): a reclamacao tem de vir de uma barra embutida na origem do documento que fez o pedido", async () => {
    for (const parentOrigin of ["https://evil.example", "https://www.example.com", "http://login.example.com", undefined, null, 7, ""]) {
        const h = harness();
        await h.send(candidate(), contentSender());
        await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
        assert.equal((await h.send({ type: "SAVE_PROMPT_CLAIM", parentOrigin }, barSender())).ok, false, String(parentOrigin));
        assert.equal(h.service.pendingCount(), 0, "falha fechada: o pedido e descartado");
    }
    const h = harness();
    await h.send(candidate(), contentSender());
    await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    assert.equal((await h.send({ ...CLAIM, extra: 1 }, barSender())).ok, false, "campos extra");
});

test("MUTATION GUARD (I2): o pai da barra tem de ser o frame de topo e o documento que fez o pedido, quando o browser o indica", async () => {
    for (const extra of [{ parentFrameId: 2 }, { parentDocumentId: "outro-documento" }]) {
        const h = harness();
        await h.send(candidate(), contentSender());
        await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
        assert.equal((await h.send(CLAIM, barSender(extra))).ok, false, JSON.stringify(extra));
    }
    const h = harness();
    await h.send(candidate(), contentSender());
    await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    assert.equal((await h.send(CLAIM, barSender({ parentFrameId: 0, parentDocumentId: "doc-1" }))).ok, true);
});

test("MUTATION GUARD (M5): a reclamacao sem documentId da barra e recusada", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    const sender = barSender();
    delete sender.documentId;
    assert.equal((await h.send(CLAIM, sender)).ok, false);
    assert.equal((await h.send(CLAIM, barSender({ documentId: 5 }))).ok, false);
});

test("I2: uma nova navegacao do mesmo site repoe a reclamacao em vez de deixar o pedido orfao", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    assert.equal((await h.send({ type: "SAVE_PROMPT_QUERY" }, contentSender({ url: "https://www.example.com/a", documentId: "doc-2" }))).show, true);
    assert.equal((await h.send(claimFrom(WWW), barSender({ documentId: "bar-1" }))).ok, true);
    assert.equal((await h.send({ type: "SAVE_PROMPT_QUERY" }, contentSender({ url: "https://www.example.com/a", documentId: "doc-2" }))).show, false, "o mesmo documento nao repete o pedido");
    const again = await h.send({ type: "SAVE_PROMPT_QUERY" }, contentSender({ url: "https://login.example.com/b", documentId: "doc-3" }));
    assert.equal(again.show, true);
    assert.equal((await h.send(claimFrom(WWW), barSender({ documentId: "bar-2" }))).ok, false, "a origem do novo documento e outra");
    await h.send(candidate(), contentSender());
    await h.send({ type: "SAVE_PROMPT_QUERY" }, contentSender({ url: "https://www.example.com/a", documentId: "doc-2" }));
    await h.send(claimFrom(WWW), barSender({ documentId: "bar-1" }));
    await h.send({ type: "SAVE_PROMPT_QUERY" }, contentSender({ url: "https://login.example.com/b", documentId: "doc-3" }));
    assert.equal((await h.send(claimFrom(LOGIN), barSender({ documentId: "bar-2" }))).ok, true);
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, barSender({ documentId: "bar-1" }))).ok, false, "a barra antiga ja nao decide");
    assert.equal((await h.send({ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }, barSender({ documentId: "bar-2" }))).state, "SAVED");
});

const EXISTING = [{ entryId: "00000000-0000-4000-8000-000000000001", name: "Example", sameUsername: true, samePassword: false, envelope: "RU5W" }];
async function updateWith(edits) {
    const calls = [];
    const h = harness({ writer: { async save(request) { calls.push({ ...request }); return { ok: true }; } }, matches: EXISTING });
    await captureAndShow(h);
    const result = await h.send({ type: "SAVE_PROMPT_DECISION", decision: "UPDATE", ...(edits ? { edits } : {}) }, barSender());
    return { calls, result };
}

test("MUTATION GUARD (I3): «Atualizar» com utilizador, nome ou pasta editados cria uma entrada nova em vez de sobrescrever a existente", async () => {
    for (const edits of [{ username: "outro@example.test" }, { folder: "Pessoal" }, { name: "Outro nome" }]) {
        const { calls, result } = await updateWith(edits);
        assert.equal(result.state, "SAVED", JSON.stringify(edits));
        assert.equal(calls.length, 1);
        assert.equal(calls[0].entryId, null, `${JSON.stringify(edits)}: nao regrava a entrada existente`);
        assert.equal(calls[0].existingEnvelope, null);
        assert.equal(calls[0].username, edits.username ?? "ana@example.test", "as edicoes nao se perdem");
        assert.equal(calls[0].category, edits.folder ?? "");
    }
});

test("I3: «Atualizar» com as edicoes por defeito continua a atualizar a entrada existente", async () => {
    for (const edits of [undefined, { name: "Example", username: "ana@example.test", folder: "" }, { name: "", username: "ana@example.test", folder: "" }]) {
        const { calls, result } = await updateWith(edits);
        assert.equal(result.state, "UPDATED", JSON.stringify(edits));
        assert.equal(calls[0].entryId, "00000000-0000-4000-8000-000000000001");
        assert.equal(calls[0].existingEnvelope, "RU5W");
        assert.equal(calls[0].username, "ana@example.test");
    }
});

test("NONCE: um iframe embutido pela página (sem o nonce) é recusado sem descartar o pedido legítimo", async () => {
    const h = harness();
    await h.send(candidate(), contentSender());
    const shown = await h.send({ type: "SAVE_PROMPT_SETTLED" }, contentSender());
    assert.equal(shown.show, true);
    assert.match(shown.nonce, /^[0-9a-f]{32}$/);
    assert.equal((await h.send({ ...CLAIM, nonce: null }, barSender({ documentId: "page-made" }))).ok, false);
    assert.equal((await h.send({ ...CLAIM, nonce: "0".repeat(32) }, barSender({ documentId: "page-made" }))).ok, false);
    assert.equal(h.service.pendingCount(), 1, "o pedido sobrevive às tentativas sem nonce");
    assert.equal((await h.send({ ...CLAIM, nonce: shown.nonce }, barSender({ documentId: "real-bar" }))).state, "OFFER");
    assert.equal((await h.send({ ...CLAIM, nonce: shown.nonce }, barSender({ documentId: "late" }))).ok, false, "o nonce é de uso único");
});

test("RETRY: falha de escrita mantém o pedido para «Tentar novamente»; à terceira falha descarta; se a credencial já foi guardada não duplica", async () => {
    let writes = 0;
    const failing = { async save() { writes++; return { ok: false }; } };
    const h = harness({ writer: failing });
    await captureAndShow(h);
    const save = { type: "SAVE_PROMPT_DECISION", decision: "SAVE" };
    assert.equal((await h.send(save, barSender())).state, "FAILED_RETRY");
    assert.equal(h.service.hasRetainedPassword(), true);
    assert.equal((await h.send(save, barSender())).state, "FAILED_RETRY");
    assert.equal((await h.send(save, barSender())).state, "FAILED");
    assert.equal(writes, 3);
    assert.equal(h.service.hasRetainedPassword(), false);
    assert.equal(h.service.pendingCount(), 0);

    // Escrita ambígua: a primeira tentativa chegou ao servidor; a procura da repetição vê a credencial e conclui sem escrever outra vez.
    const matches = [];
    let calls = 0;
    const flaky = { async save() { calls++; matches.push({ entryId: "33333333-3333-4333-8333-333333333333", name: "x", sameUsername: true, samePassword: true }); return { ok: false }; } };
    const h2 = harness({ writer: flaky, matches });
    await captureAndShow(h2);
    assert.equal((await h2.send(save, barSender())).state, "FAILED_RETRY");
    assert.equal((await h2.send(save, barSender())).state, "SAVED");
    assert.equal(calls, 1, "a repetição não escreve outra vez");
    assert.equal(h2.service.hasRetainedPassword(), false);
});
