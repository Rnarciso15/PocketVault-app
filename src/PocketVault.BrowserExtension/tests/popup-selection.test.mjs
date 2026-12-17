// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { mock, test } from "node:test";

function deferred() {
    let resolve;
    const promise = new Promise((done) => { resolve = done; });
    return { promise, resolve };
}

class Element {
    constructor() { this.listeners = new Map(); this.attributes = new Map(); this.children = []; this.value = ""; this.hidden = false; this.disabled = false; this.textContent = ""; }
    setAttribute(name, value) { this.attributes.set(name, value); }
    getAttribute(name) { return this.attributes.get(name); }
    contains(element) { return element === this || this.children.includes(element); }
    addEventListener(type, listener) { this.listeners.set(type, listener); }
    append(child) { this.children.push(child); if (!this.value) this.value = child.value; }
    replaceChildren() { this.children = []; this.value = ""; }
    focus() {}
    click() { return this.listeners.get("click")?.({ preventDefault() {} }); }
    submit() { return this.listeners.get("submit")?.({ preventDefault() {} }); }
    change() { return this.listeners.get("change")?.({ preventDefault() {} }); }
}

async function loadPopup(sendMessage, browserApis = {}) {
    const elements = new Map();
    for (const id of ["#account-status", "#vault-status", "#login", "#logout", "#vault-list", "#prepare", "#unlock-form", "#master-password", "#lock", "#message", "#cancel", "#nav-credentials", "#nav-generator", "#nav-settings", "#settings-shortcut", "#view-credentials", "#view-generator", "#view-settings", "#signed-out-state", "#authenticated-state", "#vault-locked-view", "#vault-unlocked-view", "#copy-password", "#generated-password", "#generator-status", "#unlock", "#unlock-progress", "#unlock-progress-text", "#cancel"]) {
        elements.set(id, new Element());
    }
    elements.get("#unlock-progress").hidden = true;
    elements.get("#unlock-form").hidden = true;
    elements.get("#signed-out-state").hidden = true;
    elements.get("#authenticated-state").hidden = true;
    for (const id of ["#password-field", "#password-reveal", "#password-reveal-show", "#password-reveal-hide", "#vault-list-label", "#vault-summary"]) elements.set(id, new Element());
    elements.get("#password-field").children = [elements.get("#master-password"), elements.get("#password-reveal")];
    const documentListeners = new Map();
    globalThis.document = { querySelector: (selector) => elements.get(selector), createElement: () => new Element(),
        addEventListener: (name, listener) => documentListeners.set(name, listener), listeners: documentListeners };
    globalThis.chrome = { runtime: { sendMessage }, permissions: { contains: async () => false, request: async () => true }, identity: { launchWebAuthFlow: async () => "https://extension.test/callback?code=synthetic" }, ...browserApis };
    await import(`../src/popup/index.js?test=${crypto.randomUUID()}`);
    await new Promise((resolve) => setImmediate(resolve));
    return elements;
}

test("password reveal is transient and remasks on leaving the field or hiding the popup", async () => {
    const elements = await loadPopup(async message => unlockResponses(message));
    await elements.get("#prepare").click();
    const input = elements.get("#master-password");
    const toggle = elements.get("#password-reveal");
    input.value = "synthetic-only";
    await toggle.click();
    assert.equal(input.type, "text");
    assert.equal(input.value, "synthetic-only");
    assert.equal(toggle.getAttribute("aria-pressed"), "true");
    assert.equal(toggle.getAttribute("aria-label"), "Mostrar a password principal");
    elements.get("#password-field").listeners.get("focusout")({ relatedTarget: toggle });
    assert.equal(input.type, "text");
    elements.get("#password-field").listeners.get("focusout")({ relatedTarget: null });
    assert.equal(input.type, "password");
    await toggle.click();
    document.visibilityState = "hidden";
    document.listeners.get("visibilitychange")();
    assert.equal(input.type, "password");
    assert.equal(toggle.getAttribute("aria-pressed"), "false");
});

for (const action of ["cancel", "submit", "change"]) {
    test(`password reveal resets when unlock ends by ${action}`, async () => {
        const elements = await loadPopup(async message => unlockResponses(message));
        await elements.get("#prepare").click();
        const input = elements.get("#master-password");
        input.value = "synthetic-only";
        await elements.get("#password-reveal").click();
        assert.equal(input.type, "text");
        if (action === "cancel") await elements.get("#cancel").click();
        if (action === "submit") await elements.get("#unlock-form").submit();
        if (action === "change") await elements.get("#vault-list").change();
        assert.equal(input.type, "password");
        assert.equal(input.value, "");
        assert.equal(elements.get("#password-reveal").getAttribute("aria-pressed"), "false");
    });
}

function unlockResponses(message) {
    if (message.type === "GET_STATUS") return { ok: true, accountStatus: "AUTHENTICATED", generation: 0 };
    if (message.type === "GET_VAULT_STATUS") return { ok: true, vaultStatus: "LOCKED", generation: 0 };
    if (message.type === "LIST_VAULTS") return { ok: true, vaults: [{ vaultId: "synthetic-vault" }] };
    if (message.type === "PREPARE_VAULT_UNLOCK") return { ok: true, type: "VAULT_PREPARED", operationId: "synthetic-operation", generation: 0 };
    return { ok: true, generation: 1 };
}

for (const count of [0, 1, 2]) {
    test(`vault presentation uses friendly names for ${count} available vaults`, async () => {
        const ids = ["synthetic-first-vault", "synthetic-second-vault"].slice(0, count);
        const sent = [];
        const elements = await loadPopup(async message => {
            sent.push(message);
            if (message.type === "LIST_VAULTS") return { ok: true, vaults: ids.map(vaultId => ({ vaultId })) };
            return unlockResponses(message);
        });
        const select = elements.get("#vault-list");
        assert.deepEqual(select.children.map(x => x.value), ids);
        assert.deepEqual(select.children.map(x => x.textContent), count === 1 ? ["Cofre pessoal"] : ids.map((_, index) => `Cofre ${index + 1}`));
        assert.equal(select.hidden, count !== 2);
        assert.equal(elements.get("#vault-list-label").hidden, count !== 2);
        assert.equal(elements.get("#vault-summary").hidden, count === 2);
        assert.equal(elements.get("#prepare").disabled, count === 0);
        if (count < 2) assert.equal(elements.get("#vault-summary").textContent,
            count ? "Cofre pessoal" : "Não há cofres disponíveis nesta conta.");
        if (count === 2) {
            select.value = ids[1];
            await select.change();
            await elements.get("#prepare").click();
            assert.equal(sent.find(x => x.type === "PREPARE_VAULT_UNLOCK").vaultId, ids[1]);
        }
    });
}

test("vault listing failure clears selection and presents an unavailable state", async () => {
    const elements = await loadPopup(async message => {
        if (message.type === "LIST_VAULTS") throw new Error("Synthetic listing failure");
        return unlockResponses(message);
    });
    assert.equal(elements.get("#vault-list").value, "");
    assert.equal(elements.get("#vault-list").hidden, true);
    assert.equal(elements.get("#vault-summary").hidden, false);
    assert.equal(elements.get("#vault-summary").textContent, "Não foi possível carregar os cofres.");
    assert.equal(elements.get("#prepare").disabled, true);
});

for (const failure of ["refused", "unavailable"]) {
    test(`failed unlock (${failure}) clears the password and, with a single vault, prepares again by itself`, async () => {
        const sent = [];
        const elements = await loadPopup(async (message) => {
            sent.push(message.type);
            if (message.type === "VAULT_UNLOCK") {
                if (failure === "unavailable") throw new Error("Synthetic transport failure");
                return { ok: false };
            }
            return unlockResponses(message);
        });
        elements.get("#master-password").value = "synthetic-only";
        await elements.get("#unlock-form").submit();
        await new Promise((resolve) => setImmediate(resolve));
        assert.equal(elements.get("#master-password").value, "");
        assert.equal(sent.filter(type => type === "PREPARE_VAULT_UNLOCK").length, 2, "uma preparação nova depois da falha");
        assert.equal(elements.get("#unlock-form").hidden, false);
        assert.equal(elements.get("#master-password").disabled, false);
        assert.equal(elements.get("#prepare").hidden, true);
        assert.match(elements.get("#message").textContent, /Não foi possível desbloquear/);
    });

    test(`failed unlock (${failure}) with several vaults keeps the explicit prepare step`, async () => {
        const elements = await loadPopup(async (message) => {
            if (message.type === "VAULT_UNLOCK") {
                if (failure === "unavailable") throw new Error("Synthetic transport failure");
                return { ok: false };
            }
            if (message.type === "LIST_VAULTS") return { ok: true, vaults: [{ vaultId: "vault-a" }, { vaultId: "vault-b" }] };
            return unlockResponses(message);
        });
        await elements.get("#prepare").click();
        elements.get("#master-password").value = "synthetic-only";
        await elements.get("#unlock-form").submit();
        assert.equal(elements.get("#master-password").value, "");
        assert.equal(elements.get("#unlock-form").hidden, true);
        assert.equal(elements.get("#prepare").disabled, false);
        assert.equal(elements.get("#prepare").hidden, false);
        await elements.get("#prepare").click();
        assert.equal(elements.get("#unlock-form").hidden, false);
    });
}

test("locking after unlock permits another unlock", async () => {
    const elements = await loadPopup(async (message) => message.type === "VAULT_UNLOCK"
        ? { ok: true, type: "VAULT_UNLOCKED" } : unlockResponses(message));
    await elements.get("#prepare").click();
    await elements.get("#unlock-form").submit();
    await elements.get("#lock").click();
    assert.equal(elements.get("#prepare").disabled, false);
    await elements.get("#prepare").click();
    assert.equal(elements.get("#unlock-form").hidden, false);
});

test("cancel invalidates a pending unlock before its late successful response", async () => {
    const pending = deferred();
    const elements = await loadPopup(async (message) => message.type === "VAULT_UNLOCK"
        ? pending.promise : unlockResponses(message));
    await elements.get("#prepare").click();
    const unlocking = elements.get("#unlock-form").submit();
    await elements.get("#cancel").click();
    pending.resolve({ ok: true, type: "VAULT_UNLOCKED" });
    await unlocking;
    assert.equal(elements.get("#vault-unlocked-view").hidden, true);
    assert.equal(elements.get("#unlock-form").hidden, true);
    assert.equal(elements.get("#prepare").disabled, false);
});

test("popup navigation switches between credentials, generator, and settings views", async () => {
    const sendMessage = (message) => {
        if (message.type === "GET_STATUS") return Promise.resolve({ ok: true, accountStatus: "SIGNED_OUT", generation: 0 });
        if (message.type === "GET_VAULT_STATUS") return Promise.resolve({ ok: true, vaultStatus: "LOCKED", generation: 0 });
        if (message.type === "GET_VAULT_MODE") return Promise.resolve({ ok: true, mode: "WEB", available: { web: true, desktop: false } });
        return Promise.resolve({ ok: false });
    };
    const elements = await loadPopup(sendMessage);

    await elements.get("#nav-generator").click();
    assert.equal(elements.get("#view-credentials").hidden, true);
    assert.equal(elements.get("#view-generator").hidden, false);
    assert.equal(elements.get("#view-settings").hidden, true);

    await elements.get("#nav-settings").click();
    assert.equal(elements.get("#view-generator").hidden, true);
    assert.equal(elements.get("#view-settings").hidden, false);

    await elements.get("#nav-credentials").click();
    assert.equal(elements.get("#view-credentials").hidden, false);
    assert.equal(elements.get("#view-settings").hidden, true);
});

test("signed-out and authenticated panels switch without a hidden signed-out ancestor", async () => {
    const signedOutMarkup = await loadPopup((message) => {
        if (message.type === "GET_STATUS") return Promise.resolve({ ok: true, accountStatus: "SIGNED_OUT", generation: 0 });
        if (message.type === "GET_VAULT_STATUS") return Promise.resolve({ ok: true, vaultStatus: "LOCKED", generation: 0 });
        return Promise.resolve({ ok: false });
    });
    assert.equal(signedOutMarkup.get("#signed-out-state").hidden, false);
    assert.equal(signedOutMarkup.get("#authenticated-state").hidden, true);

    const authenticatedMarkup = await loadPopup((message) => {
        if (message.type === "GET_STATUS") return Promise.resolve({ ok: true, accountStatus: "AUTHENTICATED", generation: 0 });
        if (message.type === "GET_VAULT_STATUS") return Promise.resolve({ ok: true, vaultStatus: "LOCKED", generation: 0 });
        if (message.type === "LIST_VAULTS") return Promise.resolve({ ok: true, vaults: [{ vaultId: "synthetic-vault" }] });
        return Promise.resolve({ ok: false });
    });
    assert.equal(authenticatedMarkup.get("#signed-out-state").hidden, true);
    assert.equal(authenticatedMarkup.get("#authenticated-state").hidden, false);
});

test("sign-in completion renders a safe locked state and reads the current vault state", async () => {
    const source = await readFile(new URL("../src/popup/index.js", import.meta.url), "utf8");
    const completionStart = source.indexOf('request("AUTH_COMPLETE"');
    const completionEnd = source.indexOf("} catch {", completionStart);
    assert.notEqual(completionStart, -1);
    assert.notEqual(completionEnd, -1);
    const signInCompletion = source.slice(completionStart, completionEnd);

    assert.match(signInCompletion, /setAccount\("AUTHENTICATED"\)/);
    assert.match(signInCompletion, /setVaultStatus\("LOCKED"\)/);
    assert.match(signInCompletion, /request\("GET_VAULT_STATUS"\)/);
    assert.match(signInCompletion, /setVaultStatus\(vault\.vaultStatus\)/);
});

test("generated-password copy requests clipboard permission on the user action", async () => {
    const permissionRequests = [];
    const copiedValues = [];
    const elements = await loadPopup(() => Promise.resolve({ ok: false }), {
        permissions: {
            contains: async () => false,
            request: async (permission) => { permissionRequests.push(permission); return true; }
        }
    });
    Object.defineProperty(globalThis, "navigator", {
        configurable: true,
        value: { clipboard: { writeText: async (value) => copiedValues.push(value) } }
    });
    elements.get("#generated-password").value = "synthetic-generated-password";

    await elements.get("#copy-password").click();

    assert.deepEqual(permissionRequests, [{ permissions: ["clipboardWrite"] }]);
    assert.deepEqual(copiedValues, ["synthetic-generated-password"]);
    assert.match(elements.get("#generator-status").textContent, /copiada/i);
});

test("vault change invalidates a pending prepare before the late response can show password input", async () => {
    const calls = [];
    const pendingPrepare = deferred();
    const sendMessage = (message) => {
        calls.push(message);
        if (message.type === "GET_STATUS") return Promise.resolve({ ok: true, accountStatus: "AUTHENTICATED", generation: 0 });
        if (message.type === "GET_VAULT_STATUS") return Promise.resolve({ ok: true, vaultStatus: "LOCKED", generation: 0 });
        if (message.type === "LIST_VAULTS") return Promise.resolve({ ok: true, vaults: [{ vaultId: "vault-a" }, { vaultId: "vault-b" }] });
        if (message.type === "PREPARE_VAULT_UNLOCK") return pendingPrepare.promise;
        if (message.type === "LOCK") return Promise.resolve({ ok: true, generation: 1 });
        throw new Error(`Unexpected request: ${message.type}`);
    };
    const elements = await loadPopup(sendMessage);

    const preparing = elements.get("#prepare").click();
    elements.get("#vault-list").value = "vault-b";
    elements.get("#vault-list").change();
    pendingPrepare.resolve({ ok: true, type: "VAULT_PREPARED", operationId: "operation-1", generation: 0, expiresAt: Date.now() + 60_000 });
    await preparing;

    assert.equal(calls.some((message) => message.type === "LOCK"), true);
    assert.equal(elements.get("#unlock-form").hidden, true);
    assert.equal(elements.get("#master-password").value, "");
});

test("vault change keeps a late successful unlock locked", async () => {
    const calls = [];
    const pendingUnlock = deferred();
    const sendMessage = (message) => {
        calls.push(message);
        if (message.type === "GET_STATUS") return Promise.resolve({ ok: true, accountStatus: "AUTHENTICATED", generation: 0 });
        if (message.type === "GET_VAULT_STATUS") return Promise.resolve({ ok: true, vaultStatus: "LOCKED", generation: 0 });
        if (message.type === "LIST_VAULTS") return Promise.resolve({ ok: true, vaults: [{ vaultId: "vault-a" }, { vaultId: "vault-b" }] });
        if (message.type === "PREPARE_VAULT_UNLOCK") return Promise.resolve({ ok: true, type: "VAULT_PREPARED", operationId: "operation-1", generation: 0, expiresAt: Date.now() + 60_000 });
        if (message.type === "VAULT_UNLOCK") return pendingUnlock.promise;
        if (message.type === "LOCK") return Promise.resolve({ ok: true, generation: 1 });
        throw new Error(`Unexpected request: ${message.type}`);
    };
    const elements = await loadPopup(sendMessage);

    await elements.get("#prepare").click();
    const password = elements.get("#master-password");
    password.value = "synthetic-password";
    const unlocking = elements.get("#unlock-form").submit();
    elements.get("#vault-list").value = "vault-b";
    elements.get("#vault-list").change();
    pendingUnlock.resolve({ ok: true, type: "VAULT_UNLOCKED", generation: 0 });
    await unlocking;

    assert.equal(calls.some((message) => message.type === "LOCK"), true);
    assert.equal(elements.get("#vault-status").textContent, "Bloqueado");
    assert.equal(elements.get("#lock").hidden, true);
    assert.equal(password.value, "");
});

test("expired or revoked API token returns the popup to signed out", async () => {
    const statusCalls = { count: 0 };
    const sendMessage = (message) => {
        if (message.type === "GET_STATUS") {
            statusCalls.count++;
            return Promise.resolve({ ok: true, accountStatus: statusCalls.count === 1 ? "AUTHENTICATED" : "SIGNED_OUT", generation: statusCalls.count === 1 ? 0 : 1 });
        }
        if (message.type === "GET_VAULT_STATUS") return Promise.resolve({ ok: true, vaultStatus: "LOCKED", generation: 1 });
        if (message.type === "LIST_VAULTS") return Promise.resolve({ ok: true, vaults: [{ vaultId: "vault-a" }] });
        if (message.type === "PREPARE_VAULT_UNLOCK") return Promise.resolve({ ok: false, error: "OPERATION_FAILED" });
        throw new Error(`Unexpected request: ${message.type}`);
    };
    const elements = await loadPopup(sendMessage);

    await elements.get("#prepare").click();

    assert.equal(elements.get("#account-status").textContent, "Sem sessão");
    assert.equal(elements.get("#login").hidden, false);
    assert.equal(elements.get("#prepare").disabled, true);
    assert.match(elements.get("#message").textContent, /sessão/i);
});

// ---- Fatia S6 (2026-11-13): passo de desbloqueio junto e estado ocupado ----
function twoVaults(message) {
    return message.type === "LIST_VAULTS" ? { ok: true, vaults: [{ vaultId: "vault-a" }, { vaultId: "vault-b" }] } : unlockResponses(message);
}
const settle = () => new Promise((resolve) => setImmediate(resolve));

test("com um só cofre a preparação é automática: o campo da password aparece sem clicar em «Preparar desbloqueio»", async () => {
    const sent = [];
    const elements = await loadPopup(async (message) => { sent.push(message); return unlockResponses(message); });
    const prepares = sent.filter(message => message.type === "PREPARE_VAULT_UNLOCK");
    assert.equal(prepares.length, 1);
    assert.equal(prepares[0].vaultId, "synthetic-vault");
    assert.equal(elements.get("#prepare").hidden, true);
    assert.equal(elements.get("#unlock-form").hidden, false);
    assert.equal(elements.get("#master-password").disabled, false);
    assert.equal(elements.get("#unlock").disabled, false);
});

test("com um só cofre o desbloqueio funciona de ponta a ponta sem o passo extra", async () => {
    const sent = [];
    const elements = await loadPopup(async (message) => {
        sent.push(message);
        return message.type === "VAULT_UNLOCK" ? { ok: true, type: "VAULT_UNLOCKED" } : unlockResponses(message);
    });
    elements.get("#master-password").value = "synthetic-only";
    await elements.get("#unlock-form").submit();
    const unlock = sent.find(message => message.type === "VAULT_UNLOCK");
    assert.equal(unlock.operationId, "synthetic-operation");
    assert.equal(unlock.password, "synthetic-only");
    assert.deepEqual(Object.keys(unlock).sort(), ["generation", "operationId", "password", "protocolVersion", "requestId", "type"], "o pedido não ganha campos novos");
    assert.equal(elements.get("#master-password").value, "");
    assert.equal(elements.get("#vault-unlocked-view").hidden, false);
});

test("com vários cofres ou sem cofres a preparação continua a exigir o clique", async () => {
    const sent = [];
    const several = await loadPopup(async (message) => { sent.push(message.type); return twoVaults(message); });
    assert.equal(sent.includes("PREPARE_VAULT_UNLOCK"), false);
    assert.equal(several.get("#prepare").hidden, false);
    assert.equal(several.get("#unlock-form").hidden, true);

    const none = await loadPopup(async (message) => message.type === "LIST_VAULTS" ? { ok: true, vaults: [] } : unlockResponses(message));
    assert.equal(none.get("#prepare").hidden, false);
    assert.equal(none.get("#prepare").disabled, true);
});

test("sem sessão ou com o cofre já aberto não há preparação automática", async () => {
    const signedOut = [];
    await loadPopup(async (message) => {
        signedOut.push(message.type);
        return message.type === "GET_STATUS" ? { ok: true, accountStatus: "SIGNED_OUT", generation: 0 } : unlockResponses(message);
    });
    assert.equal(signedOut.includes("PREPARE_VAULT_UNLOCK"), false);

    const unlocked = [];
    await loadPopup(async (message) => {
        unlocked.push(message.type);
        if (message.type === "GET_VAULT_STATUS") return { ok: true, vaultStatus: "UNLOCKED", generation: 0 };
        if (message.type === "LIST_MATCHING_CREDENTIALS") return { ok: true, credentials: [] };
        return unlockResponses(message);
    });
    assert.equal(unlocked.includes("PREPARE_VAULT_UNLOCK"), false);
});

test("cancelar não volta a preparar sozinho: o botão fica como recurso", async () => {
    const sent = [];
    const elements = await loadPopup(async (message) => { sent.push(message.type); return unlockResponses(message); });
    await elements.get("#cancel").click();
    await settle();
    assert.equal(sent.filter(type => type === "PREPARE_VAULT_UNLOCK").length, 1);
    assert.equal(elements.get("#unlock-form").hidden, true);
    assert.equal(elements.get("#prepare").hidden, false);
    assert.equal(elements.get("#prepare").disabled, false);
    await elements.get("#prepare").click();
    assert.equal(sent.filter(type => type === "PREPARE_VAULT_UNLOCK").length, 2);
    assert.equal(elements.get("#unlock-form").hidden, false);
    assert.equal(elements.get("#prepare").hidden, true);
});

test("bloquear o cofre não dispara um pedido automático ao servidor", async () => {
    const sent = [];
    const elements = await loadPopup(async (message) => {
        sent.push(message.type);
        return message.type === "VAULT_UNLOCK" ? { ok: true, type: "VAULT_UNLOCKED" } : unlockResponses(message);
    });
    await elements.get("#unlock-form").submit();
    await elements.get("#lock").click();
    await settle();
    assert.equal(sent.filter(type => type === "PREPARE_VAULT_UNLOCK").length, 1);
    assert.equal(elements.get("#prepare").hidden, false);
});

test("falha ao preparar mostra a mensagem e devolve o botão para repetir", async () => {
    const elements = await loadPopup(async (message) => message.type === "PREPARE_VAULT_UNLOCK" ? { ok: false } : unlockResponses(message));
    assert.match(elements.get("#message").textContent, /servidor está indisponível/);
    assert.equal(elements.get("#unlock-form").hidden, true);
    assert.equal(elements.get("#prepare").hidden, false);
    assert.equal(elements.get("#prepare").disabled, false);
});

test("durante a preparação o campo aparece desativado e só fica ativo, com foco, quando está preparado", async () => {
    const pending = deferred();
    let focused = false;
    const elements = await loadPopup(async (message) => message.type === "PREPARE_VAULT_UNLOCK" ? pending.promise : unlockResponses(message));
    const input = elements.get("#master-password");
    input.focus = () => { focused = true; };
    assert.equal(elements.get("#unlock-form").hidden, false);
    assert.equal(input.disabled, true);
    assert.equal(elements.get("#unlock").disabled, true);
    assert.equal(focused, false);
    pending.resolve({ ok: true, type: "VAULT_PREPARED", operationId: "synthetic-operation", generation: 0 });
    await settle();
    assert.equal(input.disabled, false);
    assert.equal(elements.get("#unlock").disabled, false);
    assert.equal(focused, true);
});

test("depois de preparado o botão «Desbloquear» é trazido para a vista, sem animação", async () => {
    const calls = [];
    const pending = deferred();
    const elements = await loadPopup(async (message) => message.type === "PREPARE_VAULT_UNLOCK" ? pending.promise : unlockResponses(message));
    elements.get("#unlock").scrollIntoView = (options) => calls.push(options);
    pending.resolve({ ok: true, type: "VAULT_PREPARED", operationId: "synthetic-operation", generation: 0 });
    await settle();
    assert.deepEqual(calls, [{ block: "nearest", behavior: "instant" }]);
});

test("uma operação preparada expirada nunca é enviada: a password é limpa e o botão volta", async () => {
    const sent = [];
    const elements = await loadPopup(async (message) => {
        sent.push(message.type);
        return message.type === "PREPARE_VAULT_UNLOCK"
            ? { ok: true, type: "VAULT_PREPARED", operationId: "synthetic-operation", generation: 0, expiresAt: Date.now() - 1 }
            : unlockResponses(message);
    });
    elements.get("#master-password").value = "synthetic-only";
    await elements.get("#unlock-form").submit();
    assert.equal(sent.includes("VAULT_UNLOCK"), false);
    assert.equal(sent.includes("CANCEL_PREPARED_UNLOCK"), true, "o worker é avisado para largar a operação caducada");
    assert.equal(elements.get("#master-password").value, "");
    assert.equal(elements.get("#unlock-form").hidden, true);
    assert.equal(elements.get("#prepare").hidden, false);
    assert.match(elements.get("#message").textContent, /expirou/);
});

test("estado ocupado: o botão e o campo ficam desativados de imediato e o indicador só aparece após 175 ms", async (t) => {
    t.mock.timers.enable({ apis: ["setTimeout"] });
    const pending = deferred();
    const elements = await loadPopup(async (message) => message.type === "VAULT_UNLOCK" ? pending.promise : unlockResponses(message));
    t.mock.timers.tick(1000); // a preparação inicial já terminou; limpa o indicador dela
    const progress = elements.get("#unlock-progress");
    assert.equal(progress.hidden, true);
    elements.get("#master-password").value = "synthetic-only";
    const unlocking = elements.get("#unlock-form").submit();
    assert.equal(elements.get("#unlock").disabled, true);
    assert.equal(elements.get("#master-password").disabled, true);
    assert.equal(elements.get("#unlock-form").getAttribute("aria-busy"), "true");
    assert.equal(elements.get("#vault-status").textContent, "A desbloquear");
    assert.equal(progress.hidden, true, "nada de indicador no primeiro instante");
    t.mock.timers.tick(174);
    assert.equal(progress.hidden, true);
    t.mock.timers.tick(1);
    assert.equal(progress.hidden, false);
    assert.match(elements.get("#unlock-progress-text").textContent, /desbloquear/);
    pending.resolve({ ok: true, type: "VAULT_UNLOCKED" });
    await unlocking;
    assert.equal(progress.hidden, true);
    assert.equal(elements.get("#unlock-form").getAttribute("aria-busy"), "false");
});

test("estado ocupado: uma resposta rápida nunca mostra o indicador", async (t) => {
    t.mock.timers.enable({ apis: ["setTimeout"] });
    const elements = await loadPopup(async (message) => message.type === "VAULT_UNLOCK" ? { ok: true, type: "VAULT_UNLOCKED" } : unlockResponses(message));
    t.mock.timers.tick(1000);
    const progress = elements.get("#unlock-progress");
    const shown = [];
    Object.defineProperty(progress, "hidden", { get: () => progress.__hidden ?? true, set: (value) => { shown.push(value); progress.__hidden = value; } });
    elements.get("#master-password").value = "synthetic-only";
    await elements.get("#unlock-form").submit();
    t.mock.timers.tick(1000);
    assert.equal(shown.includes(false), false, "o indicador nunca foi mostrado");
});

test("nenhum segredo chega a atributos do DOM durante o desbloqueio", async () => {
    const secret = "synthetic-secret-value";
    const elements = await loadPopup(async (message) => message.type === "VAULT_UNLOCK" ? { ok: false } : unlockResponses(message));
    elements.get("#master-password").value = secret;
    const pending = elements.get("#unlock-form").submit();
    for (const element of elements.values()) {
        for (const [name, value] of element.attributes) assert.equal(String(value).includes(secret), false, `atributo ${name}`);
    }
    await pending;
    for (const element of elements.values()) {
        for (const [name, value] of element.attributes) assert.equal(String(value).includes(secret), false, `atributo ${name}`);
        assert.equal(element.textContent.includes(secret), false);
    }
});
