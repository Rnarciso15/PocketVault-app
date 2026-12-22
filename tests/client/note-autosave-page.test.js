// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gravação automática das notas na página do cofre (vault-page.js) sobre um DOM genérico: cada seletor devolve um
// elemento próprio e o editor fica em Markdown cru (a textarea). Só dados sintéticos; a «cifra» é um marcador.
import assert from "node:assert/strict";
import test from "node:test";
import { createVaultPageCoordinator } from "../../src/PocketVault.Web/Client/security/vault-page.js";

function createDom() {
    const element = (doc, tag = "div") => {
        const listeners = new Map();
        const attributes = new Map();
        const found = new Map();
        const node = {
            tagName: tag.toUpperCase(), ownerDocument: doc, dataset: {}, className: "", hidden: false, disabled: false, value: "", textContent: "",
            childNodes: [], children: [], style: {},
            classList: { add() {}, remove() {}, toggle() {}, contains: () => false },
            setAttribute(name, value) { attributes.set(name, String(value)); },
            getAttribute: name => attributes.get(name) ?? null,
            hasAttribute: name => attributes.has(name),
            removeAttribute(name) { attributes.delete(name); },
            toggleAttribute() {},
            addEventListener(type, handler) { listeners.set(type, [...(listeners.get(type) ?? []), handler]); },
            removeEventListener() {},
            dispatch(type, init = {}) {
                const event = { type, target: node, preventDefault() {}, stopPropagation() {}, ...init };
                for (const handler of listeners.get(type) ?? []) handler(event);
            },
            querySelector(selector) { if (!found.has(selector)) found.set(selector, element(doc)); return found.get(selector); },
            querySelectorAll: () => [], closest: () => null, contains: () => false, matches: () => false,
            append() {}, appendChild() {}, prepend() {}, replaceChildren() {}, replaceWith() {}, insertBefore() {}, remove() {},
            cloneNode: () => element(doc, tag), focus() { doc.activeElement = node; }, blur() {}, scrollIntoView() {}, setSelectionRange() {},
            showModal() {}, close() {}, reset() {}, getBoundingClientRect: () => ({ width: 0, height: 0 })
        };
        return node;
    };
    const doc = { activeElement: null, visibilityState: "visible" };
    doc.createElement = tag => element(doc, tag);
    doc.createElementNS = (_, tag) => element(doc, tag);
    doc.createTextNode = text => ({ nodeType: 3, textContent: String(text) });
    doc.createDocumentFragment = () => element(doc, "fragment");
    doc.addEventListener = () => {};
    doc.removeEventListener = () => {};
    doc.querySelector = () => null;
    doc.querySelectorAll = () => [];
    doc.body = element(doc, "body");
    doc.documentElement = element(doc, "html");
    return { doc, root: element(doc) };
}

const flush = async () => { for (let i = 0; i < 8; i++) await new Promise(resolve => setImmediate(resolve)); };

async function openVault({ failWrites = false } = {}) {
    const { root } = createDom();
    let now = 0;
    let nextTimer = 1;
    const timers = new Map();
    const writes = [];
    let unlocked = false;
    const notesClient = {
        list: async () => [],
        create: async (_, recordId, envelope) => {
            if (failWrites) throw new Error("rede");
            writes.push({ kind: "create", recordId: [...recordId], content: envelope.content });
            return { id: "x", revision: 1n };
        },
        update: async (_, recordId, revision, envelope) => {
            if (failWrites) throw new Error("rede");
            writes.push({ kind: "update", recordId: [...recordId], revision, content: envelope.content });
            return { id: "x", revision: revision + 1n };
        }
    };
    const asked = [];
    const page = createVaultPageCoordinator(root, {
        createSession: () => ({
            get isUnlocked() { return unlocked; }, unlock: async () => { unlocked = true; }, lock: () => { unlocked = false; }, dispose() {},
            encryptNote: async (_, plain) => ({ content: plain.content, title: plain.title })
        }),
        fetchSnapshot: async () => ({ header: { vaultId: new Uint8Array(16).fill(0x11) }, entries: [], notes: [], documents: [], updatedUtc: 0 }),
        account: { readVaultSession: async () => ({ authenticated: true }), readInitialVaultId: async () => { throw Object.assign(new Error(), { status: 409 }); } },
        notesClient, entriesClient: { list: async () => [] }, documentsClient: { list: async () => [] }, documentContentClient: {},
        setTimeout: (handler, delay = 0) => { timers.set(nextTimer, { at: now + delay, handler }); return nextTimer++; },
        clearTimeout: handle => { timers.delete(handle); },
        confirmDiscard: message => { asked.push(message); return false; },
        onboarding: { maybeShow: () => false, open() {}, dismissForLock() {}, close() {}, dispose() {} }
    });
    await page.ready;
    const q = selector => root.querySelector(selector);
    q("[data-vault-password]").value = "palavra-sintetica";
    await page.unlock();
    await flush();
    assert.equal(page.isUnlocked, true, `o cofre sintético tem de abrir: ${page.accountState} ${q("[data-vault-status]").textContent}`);
    q("[data-vault-nav=notes]").dispatch("click");
    await flush();
    q("[data-vault-new]").dispatch("click");
    await flush();
    const title = q("[data-vault-note-form-title]");
    const content = q("[data-vault-note-form-content]");
    return {
        page, writes, asked, q, title, content,
        status: q("[data-vault-note-editor-status]"),
        screen: q("[data-vault-note-form]"),
        type(field, value) { field.value = value; field.dispatch("input"); },
        async tick(ms) {
            now += ms;
            for (const [handle, timer] of [...timers]) if (timer.at <= now && timers.delete(handle)) timer.handler();
            await flush();
        }
    };
}

test("a nota nova grava-se 1,5 s depois de parar, mantém o editor aberto e a seguinte é uma atualização", async t => {
    const ctx = await openVault();
    t.after(() => ctx.page.dispose());
    ctx.type(ctx.title, "Nota sintética");
    ctx.type(ctx.content, "# um");
    await ctx.tick(1499);
    assert.equal(ctx.writes.length, 0);
    await ctx.tick(1);
    assert.deepEqual(ctx.writes.map(write => write.kind), ["create"]);
    assert.equal(ctx.screen.hidden, false, "o editor continua aberto");
    assert.equal(ctx.screen.getAttribute("data-save-state"), "saved");

    ctx.type(ctx.content, "# um\n\n- [ ] dois");
    assert.equal(ctx.status.textContent, "Por guardar");
    await ctx.tick(1500);
    assert.deepEqual(ctx.writes.map(write => write.kind), ["create", "update"]);
    assert.deepEqual(ctx.writes[1].recordId, ctx.writes[0].recordId);
    assert.equal(ctx.writes[1].revision, 1n);
    assert.equal(ctx.writes[1].content, "# um\n\n- [ ] dois", "o Markdown vai tal e qual");
});

test("sem título não há gravação automática", async t => {
    const ctx = await openVault();
    t.after(() => ctx.page.dispose());
    ctx.type(ctx.content, "texto");
    await ctx.tick(5000);
    assert.equal(ctx.writes.length, 0);
});

test("sair antes da pausa grava primeiro e fecha sem perguntar", async t => {
    const ctx = await openVault();
    t.after(() => ctx.page.dispose());
    ctx.type(ctx.title, "Nota sintética");
    ctx.type(ctx.content, "por guardar");
    ctx.q("[data-vault-note-form-cancel]").dispatch("click");
    await ctx.tick(0);
    await ctx.tick(1000);
    assert.equal(ctx.writes.length, 1);
    assert.equal(ctx.asked.length, 0);
    assert.equal(ctx.screen.hidden, true);
    assert.equal(ctx.content.value, "", "o texto sai do DOM ao fechar");
});

test("se a gravação falha, o texto fica no editor, há erro visível e sair pergunta", async t => {
    const ctx = await openVault({ failWrites: true });
    t.after(() => ctx.page.dispose());
    ctx.type(ctx.title, "Nota sintética");
    ctx.type(ctx.content, "texto que não se pode perder");
    await ctx.tick(1500);
    assert.equal(ctx.screen.getAttribute("data-save-state"), "error");
    assert.notEqual(ctx.q("[data-vault-note-form-error]").textContent, "");
    assert.equal(ctx.content.value, "texto que não se pode perder");
    ctx.q("[data-vault-note-form-cancel]").dispatch("click");
    await ctx.tick(1000);
    assert.equal(ctx.asked.length, 1);
    assert.equal(ctx.screen.hidden, false, "sem confirmação não se descarta");
});

test("bloquear limpa a folha e cancela a gravação pendente", async t => {
    const ctx = await openVault();
    t.after(() => ctx.page.dispose());
    ctx.type(ctx.title, "Nota sintética");
    ctx.type(ctx.content, "segredo sintético");
    ctx.page.lock();
    await ctx.tick(5000);
    assert.equal(ctx.writes.length, 0);
    assert.equal(ctx.content.value, "");
    assert.equal(ctx.title.value, "");
});

test("password principal errada num cofre que existe: mostra o erro e nunca o ecrã de criar o cofre", async t => {
    const { root } = createDom();
    const page = createVaultPageCoordinator(root, {
        createSession: () => ({ isUnlocked: false, unlock: async () => { throw new Error("password errada"); }, lock() {}, dispose() {} }),
        fetchSnapshot: async () => ({ header: { vaultId: new Uint8Array(16).fill(0x11) }, entries: [], notes: [], documents: [], updatedUtc: 0 }),
        account: { readVaultSession: async () => ({ authenticated: true }), readInitialVaultId: async () => { throw Object.assign(new Error(), { status: 409 }); } },
        onboarding: { maybeShow: () => false, open() {}, dismissForLock() {}, close() {}, dispose() {} }
    });
    t.after(() => page.dispose());
    await page.ready;
    const q = selector => root.querySelector(selector);
    q("[data-vault-password]").value = "errada-sintetica";
    await page.unlock();
    await flush();
    assert.equal(page.isUnlocked, false);
    assert.equal(q("[data-vault-local-create]").hidden, true, "o cofre existe: não se pede para o criar");
    assert.equal(q("[data-vault-locked]").hidden, false);
    assert.match(q("[data-vault-status]").textContent, /Não foi possível desbloquear/);
    assert.equal(q("[data-vault-password]").getAttribute("aria-invalid"), "true");
});
