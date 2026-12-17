// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { MIN_DWELL_MS, MIN_VISIBLE_MS, SAVE_PROMPT_TTL_MS, isAllowedParentOrigin } from "../src/save-prompt/bar-model.js";
import { startSavePromptBar } from "../src/save-prompt/bar-controller.js";

const IDS = ["prompt", "prompt-title", "prompt-description", "action-update", "action-save", "action-not-now", "action-never",
    "action-edit", "action-close", "action-more", "action-menu", "action-save-new", "action-close-menu", "edit-panel", "edit-name", "edit-username", "edit-folder", "edit-submit", "prompt-status"];
const ACTIONS = { "action-update": "UPDATE", "action-save": "SAVE", "action-not-now": "NOT_NOW", "action-never": "NEVER", "action-edit": "EDIT", "action-close": "CLOSE", "edit-submit": "SAVE", "action-save-new": "SAVE", "action-close-menu": "CLOSE" };
const OFFER = { ok: true, state: "OFFER", host: "login.example.com", kind: "login", username: "ana@example.test", canUpdate: false, suggestedName: "login.example.com" };
const trusted = { isTrusted: true, preventDefault() {} };
const flush = () => new Promise(resolve => setImmediate(resolve));

function harness({ view = OFFER, decision = { ok: true, state: "SAVED" }, visibility = true } = {}) {
    let clock = 0;
    const sent = [];
    const posted = [];
    const timers = [];
    const elements = Object.fromEntries(IDS.map(id => [id, {
        id, hidden: true, disabled: false, textContent: "", value: "", attributes: {}, listeners: {}, dataset: { action: ACTIONS[id] },
        addEventListener(type, listener) { this.listeners[type] = listener; },
        setAttribute(name, value) { this.attributes[name] = String(value); },
        focus() {}
    }]));
    elements.prompt.getBoundingClientRect = () => ({ height: elements["prompt-status"].textContent ? 82.1875 : 57.390625 });
    const documentListeners = {};
    const observers = [];
    class Observer {
        constructor(callback, options) { this.callback = callback; this.options = options; this.trackVisibility = visibility && options.trackVisibility === true; observers.push(this); }
        observe(target) { this.target = target; }
        disconnect() {}
    }
    const document = {
        querySelector: selector => elements[selector.slice(1)] ?? null,
        addEventListener(type, listener) { documentListeners[type] = listener; },
        documentElement: { get scrollHeight() { return elements["prompt-status"].textContent ? 82 : 57; } }
    };
    const icons = [];
    startSavePromptBar({
        document,
        runtime: { sendMessage: async message => { sent.push(structuredClone(message)); return message.type === "SAVE_PROMPT_CLAIM" ? view : typeof decision === "function" ? decision(message) : decision; } },
        parent: { postMessage: (message, origin) => posted.push({ message, origin }) },
        parentOrigin: "https://www.example.com",
        IntersectionObserverType: Observer,
        now: () => clock,
        setTimeout: (fn, ms) => { timers.push({ fn, ms }); return timers.length; }
    });
    return {
        elements, sent, posted, timers, icons, documentListeners,
        decisions: () => sent.filter(message => message.type === "SAVE_PROMPT_DECISION"),
        click: (id, event = trusted) => elements[id].listeners.click?.(event),
        show(isVisible = true, extra = {}) { observers[0]?.callback([{ isIntersecting: isVisible, isVisible, intersectionRatio: 1, boundingClientRect: { left: 0, top: 0, width: 800, height: 72 }, ...extra }]); },
        point(inside = true, target = "bar") {
            if (inside) documentListeners.pointerover?.({ isTrusted: true, target });
            else documentListeners.mouseout?.({ isTrusted: true, relatedTarget: null });
        },
        focus(inside = true) { documentListeners[inside ? "focusin" : "focusout"]?.({ isTrusted: true, relatedTarget: null }); },
        // Visivel sem oclusao, ponteiro dentro da barra e tempos minimos cumpridos.
        engage() { this.show(); this.point(true); clock += MIN_VISIBLE_MS; },
        advance(ms) { clock += ms; }
    };
}

test("claims once and renders the prompt with text nodes, the site icon and a resize request", async () => {
    const h = harness();
    await flush();
    assert.deepEqual(h.sent, [{ type: "SAVE_PROMPT_CLAIM", parentOrigin: "https://www.example.com" }], "I2: a reclamacao leva a origem do pai");
    assert.equal(h.elements.prompt.hidden, false);
    assert.equal(h.elements["prompt-title"].textContent, "Guardar password?");
    assert.match(h.elements["prompt-description"].textContent, /login\.example\.com/);
    assert.equal(h.elements["action-save"].hidden, false);
    assert.equal(h.elements["action-update"].hidden, true);
    assert.equal(h.elements["action-close"].hidden, true);
    assert.deepEqual(h.posted, [{ message: { type: "pocketvault-save-prompt", action: "resize", height: 74 }, origin: "https://www.example.com" }]);
});

test("a refused claim renders nothing and asks the page script to remove the frame", async () => {
    const h = harness({ view: { ok: false } });
    await flush();
    assert.equal(h.elements.prompt.hidden, true);
    assert.deepEqual(h.posted.map(item => item.message.action), ["close"]);
});

test("MUTATION GUARD: synthetic clicks never decide", async () => {
    const h = harness();
    await flush();
    h.engage();
    for (const id of ["action-save", "action-never", "action-not-now", "action-edit"]) h.click(id, { isTrusted: false, preventDefault() {} });
    h.documentListeners.keydown({ isTrusted: false, key: "Escape" });
    await flush();
    assert.equal(h.decisions().length, 0);
    assert.equal(h.elements["edit-panel"].hidden, true);
});

test("MUTATION GUARD: saving needs the bar visible and unobstructed for a minimum time (clickjacking)", async () => {
    const h = harness();
    await flush();
    h.click("action-save");
    h.show();
    h.advance(MIN_VISIBLE_MS - 1);
    h.click("action-save");
    h.show(false);
    h.advance(MIN_VISIBLE_MS * 2);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 0);
    h.engage();
    h.click("action-save");
    h.click("action-save");
    await flush();
    assert.deepEqual(h.decisions(), [{ type: "SAVE_PROMPT_DECISION", decision: "SAVE" }], "uma única decisão");
    assert.equal(h.elements["prompt-status"].textContent, "Password guardada no cofre.");
    assert.equal(h.elements["action-save"].hidden, true);
    assert.equal(h.elements["action-close"].hidden, false);
});

test("without IntersectionObserver v2 only dismissing works", async () => {
    const h = harness({ visibility: false, decision: { ok: true, state: "DISMISSED" } });
    await flush();
    h.show();
    h.advance(10_000);
    h.click("action-save");
    h.click("action-never");
    await flush();
    assert.equal(h.decisions().length, 0);
    h.click("action-not-now");
    await flush();
    assert.deepEqual(h.decisions(), [{ type: "SAVE_PROMPT_DECISION", decision: "NOT_NOW" }]);
    assert.equal(h.posted.at(-1).message.action, "close");
});

test("edit panel sends bounded edits with the save decision", async () => {
    const h = harness();
    await flush();
    h.engage();
    h.click("action-edit");
    assert.equal(h.elements["edit-panel"].hidden, false);
    assert.equal(h.elements["action-edit"].attributes["aria-expanded"], "true");
    assert.equal(h.elements["edit-name"].value, "login.example.com");
    assert.equal(h.elements["edit-username"].value, "ana@example.test");
    h.elements["edit-name"].value = "Exemplo";
    h.elements["edit-folder"].value = "Pessoal";
    let prevented = false;
    h.elements["edit-panel"].listeners.submit({ isTrusted: true, preventDefault() { prevented = true; } });
    await flush();
    assert.equal(prevented, true);
    assert.deepEqual(h.decisions(), [{ type: "SAVE_PROMPT_DECISION", decision: "SAVE", edits: { name: "Exemplo", username: "ana@example.test", folder: "Pessoal" } }]);
});

test("trusted Esc equals «Agora não»; the locked notice only offers «Fechar»", async () => {
    const h = harness({ decision: { ok: true, state: "DISMISSED" } });
    await flush();
    h.documentListeners.keydown({ isTrusted: true, key: "Escape" });
    await flush();
    assert.deepEqual(h.decisions(), [{ type: "SAVE_PROMPT_DECISION", decision: "NOT_NOW" }]);
    const locked = harness({ view: { ...OFFER, state: "LOCKED_NOTICE" }, decision: { ok: true, state: "DISMISSED" } });
    await flush();
    assert.equal(locked.elements["action-save"].hidden, true);
    assert.equal(locked.elements["action-close"].hidden, false);
    locked.click("action-close");
    await flush();
    assert.deepEqual(locked.decisions(), [{ type: "SAVE_PROMPT_DECISION", decision: "CLOSE" }]);
});

test("a failed or dropped answer shows the generic failure and never retries", async () => {
    const h = harness({ decision: null });
    await flush();
    h.engage();
    h.click("action-save");
    await flush();
    assert.match(h.elements["prompt-status"].textContent, /Não foi possível guardar/);
    assert.equal(h.decisions().length, 1);
});

test("bar scripts: no storage, logging, network, HTML injection or password handling", async () => {
    for (const name of ["bar.js", "bar-controller.js"]) {
        const source = await readFile(new URL(`../src/save-prompt/${name}`, import.meta.url), "utf8");
        assert.doesNotMatch(source, /innerHTML|outerHTML|insertAdjacentHTML|document\.write|localStorage|sessionStorage|\.storage\b|console\.|fetch\(|XMLHttpRequest|WebSocket|eval\(|new Function/, name);
        assert.doesNotMatch(source, /password\s*[:=]/i, name);
    }
    const bootstrap = await readFile(new URL("../src/save-prompt/bar.js", import.meta.url), "utf8");
    assert.match(bootstrap, /window\.top !== window/, "a barra só arranca embutida num frame");
    assert.match(bootstrap, /ancestors\?\.length === 1/, "I2: so arranca com um unico ancestral (pai = topo)");
    const controller = await readFile(new URL("../src/save-prompt/bar-controller.js", import.meta.url), "utf8");
    assert.match(controller, /trackVisibility: true/);
});

test("MUTATION GUARD: a barra so arranca em paginas HTTPS ou loopback de ensaio", () => {
    for (const origin of ["https://www.example.com", "https://login.example.com:8443", "http://localhost:3000", "http://127.0.0.1:8080", "http://[::1]:8080"]) assert.equal(isAllowedParentOrigin(origin), true, origin);
    for (const origin of ["http://example.com", "http://localhost.evil.test", "file://", "null", "", undefined, null, "https://example.com/path", "chrome-extension://abc", "https://user:pw@example.com"]) assert.equal(isAllowedParentOrigin(origin), false, String(origin));
    const source = readFileSync(new URL("../src/save-prompt/bar.js", import.meta.url), "utf8");
    assert.match(source, /isAllowedParentOrigin\(parentOrigin\)/);
});

const UPDATE_VIEW = { ...OFFER, canUpdate: true, suggestedName: "Example" };

test("MUTATION GUARD (I3): em modo «Atualizar» o painel rotula e envia a acao real (atualizar so se nada mudou)", async () => {
    const h = harness({ view: UPDATE_VIEW });
    await flush();
    assert.equal(h.elements["action-save-new"].textContent, "Guardar como nova password", "o item do menu cria uma password nova");
    assert.equal(h.elements["action-save"].hidden, true, "uma só ação principal: Atualizar");
    assert.equal(h.elements["action-update"].hidden, false);
    h.engage();
    h.click("action-edit");
    assert.equal(h.elements["edit-submit"].textContent, "Atualizar password");
    h.elements["edit-username"].value = "outro@example.test";
    h.elements["edit-panel"].listeners.input?.({ isTrusted: true });
    assert.equal(h.elements["edit-submit"].textContent, "Guardar como nova password");
    h.elements["edit-panel"].listeners.submit({ isTrusted: true, preventDefault() {} });
    await flush();
    assert.deepEqual(h.decisions(), [{ type: "SAVE_PROMPT_DECISION", decision: "SAVE", edits: { name: "Example", username: "outro@example.test", folder: "" } }]);
});

test("I3: em modo «Atualizar» sem alteracoes o painel pede a atualizacao", async () => {
    const h = harness({ view: UPDATE_VIEW, decision: { ok: true, state: "UPDATED" } });
    await flush();
    h.engage();
    h.click("action-edit");
    h.elements["edit-panel"].listeners.submit({ isTrusted: true, preventDefault() {} });
    h.elements["edit-panel"].listeners.submit({ isTrusted: true, preventDefault() {} });
    await flush();
    assert.equal(h.decisions()[0].decision, "UPDATE", "depois da confirmacao");
});

test("I4: depois de uma decisao, EXPIRED fica visivel e a barra fecha-se sozinha; sem decisao fecha ao TTL", async () => {
    const h = harness({ decision: { ok: true, state: "EXPIRED" } });
    await flush();
    h.engage();
    h.click("action-save");
    await flush();
    assert.equal(h.elements["prompt-status"].textContent, "O pedido expirou. A password não foi guardada.");
    assert.equal(h.elements["action-close"].hidden, false);
    assert.equal(h.posted.some(item => item.message.action === "close"), false, "nao fecha logo: o utilizador le a mensagem");
    const result = h.timers.find(timer => timer.ms === 6000);
    assert.ok(result, "agenda o fecho automatico");
    result.fn();
    assert.equal(h.posted.at(-1).message.action, "close");
});

test("I4: sem decisao a barra fecha-se sozinha quando o pedido expira no worker", async () => {
    const h = harness();
    await flush();
    const ttl = h.timers.find(timer => timer.ms === SAVE_PROMPT_TTL_MS);
    assert.ok(ttl, "agenda o fecho ao TTL do pedido");
    ttl.fn();
    assert.equal(h.posted.at(-1).message.action, "close");
});

test("MUTATION GUARD (I6): oclusao parcial (intersectionRatio < 1) mantem as acoes desativadas", async () => {
    const h = harness();
    await flush();
    h.show(true, { intersectionRatio: 0.99 });
    h.point(true);
    h.advance(10_000);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 0);
    h.show(true, { intersectionRatio: 1 });
    h.advance(MIN_VISIBLE_MS);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 1);
});

test("MUTATION GUARD (I6): o ponteiro tem de permanecer na barra pelo menos 400 ms antes do clique", async () => {
    const h = harness();
    await flush();
    h.show();
    h.advance(MIN_VISIBLE_MS * 2);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 0, "sem ponteiro nem foco dentro da barra");
    h.point(true);
    h.advance(MIN_DWELL_MS - 1);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 0, "acabou de entrar");
    h.point(false);
    h.advance(MIN_DWELL_MS * 2);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 0, "saiu da barra");
    h.point(true);
    h.advance(MIN_DWELL_MS);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 1);
});

test("I6: o foco dentro da barra tambem conta como permanencia (teclado)", async () => {
    const h = harness();
    await flush();
    h.show();
    h.focus(true);
    h.advance(MIN_VISIBLE_MS);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 1);
});

test("MUTATION GUARD (I6): mover a barra repoe os temporizadores (translacao sob o ponteiro)", async () => {
    const h = harness();
    await flush();
    h.engage();
    h.advance(5_000);
    h.show(true, { boundingClientRect: { left: 40, top: 0, width: 800, height: 72 } });
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 0, "a geometria mudou agora");
    h.advance(MIN_VISIBLE_MS);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 1);
});

test("I6: eventos de ponteiro nao confiaveis nao contam como permanencia", async () => {
    const h = harness();
    await flush();
    h.show();
    h.documentListeners.pointerover?.({ isTrusted: false });
    h.advance(MIN_VISIBLE_MS * 2);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 0);
});

test("MUTATION GUARD (I6): «Atualizar» pede uma segunda confirmacao confiavel", async () => {
    const h = harness({ view: UPDATE_VIEW, decision: { ok: true, state: "UPDATED" } });
    await flush();
    const initialResizeCount = h.posted.filter(item => item.message.action === "resize").length;
    h.engage();
    h.click("action-update");
    await flush();
    assert.equal(h.decisions().length, 0, "o primeiro clique so arma");
    assert.equal(h.elements["action-update"].textContent, "Confirmar atualização");
    assert.match(h.elements["prompt-status"].textContent, /substitui a password guardada/);
    assert.deepEqual(h.posted.filter(item => item.message.action === "resize").slice(initialResizeCount).map(item => item.message.height), [99], "a mensagem usa a altura fracionária observada e arredonda para cima para não cortar a área de confirmação");
    h.click("action-update", { isTrusted: false, preventDefault() {} });
    await flush();
    assert.equal(h.decisions().length, 0, "clique sintetico nao confirma");
    h.show(true, { boundingClientRect: { left: 0, top: 0, width: 800, height: 82.1875 } });
    h.point(true, "action-update");
    h.advance(MIN_VISIBLE_MS);
    h.click("action-update");
    await flush();
    assert.deepEqual(h.decisions(), [{ type: "SAVE_PROMPT_DECISION", decision: "UPDATE" }]);
});

test("I6: editar o painel desarma a confirmacao de atualizacao", async () => {
    const h = harness({ view: UPDATE_VIEW, decision: { ok: true, state: "UPDATED" } });
    await flush();
    h.engage();
    h.click("action-edit");
    h.elements["edit-panel"].listeners.submit({ isTrusted: true, preventDefault() {} });
    await flush();
    assert.equal(h.decisions().length, 0, "o painel tambem pede confirmacao");
    h.elements["edit-username"].value = "outro@example.test";
    h.elements["edit-panel"].listeners.input({ isTrusted: true });
    h.elements["edit-panel"].listeners.submit({ isTrusted: true, preventDefault() {} });
    await flush();
    assert.equal(h.decisions()[0].decision, "SAVE", "criar entrada nova nao pede a confirmacao de substituicao");
});

test("MUTATION GUARD (I6): se o elemento sob o ponteiro muda (barra deslocada), a permanencia recomeca", async () => {
    const h = harness();
    await flush();
    h.engage();
    h.advance(5_000);
    h.point(true, "outro-botao");
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 0, "o alvo mudou agora");
    h.advance(MIN_DWELL_MS);
    h.click("action-save");
    await flush();
    assert.equal(h.decisions().length, 1);
});

test("MENU: «⋯» abre o menu com as ações secundárias; Esc fecha o menu antes de dispensar; só eventos confiáveis", async () => {
    const h = harness();
    await flush();
    assert.equal(h.elements["action-more"].hidden, false);
    assert.equal(h.elements["action-menu"].hidden, true);
    assert.equal(h.elements["action-save"].hidden, false);
    assert.equal(h.elements["action-update"].hidden, true);
    assert.equal(h.elements["action-save-new"].hidden, true, "«Guardar como nova» só existe quando há atualização");
    h.click("action-more", { isTrusted: false, preventDefault() {} });
    assert.equal(h.elements["action-menu"].hidden, true);
    h.click("action-more");
    assert.equal(h.elements["action-menu"].hidden, false);
    assert.equal(h.elements["action-more"].attributes["aria-expanded"], "true");
    h.documentListeners.keydown({ isTrusted: true, key: "Escape" });
    await flush();
    assert.equal(h.elements["action-menu"].hidden, true);
    assert.equal(h.decisions().length, 0, "o primeiro Esc só fecha o menu");
});

test("ESTADOS: a guardar, sucesso só depois da resposta (fecha em 2,5 s) e erro com «Tentar novamente»", async () => {
    let resolveDecision;
    const h = harness({ decision: new Promise(resolve => { resolveDecision = resolve; }) });
    await flush();
    h.engage();
    h.click("action-save");
    await flush();
    assert.equal(h.elements.prompt.attributes["data-state"], "saving");
    assert.equal(h.elements.prompt.attributes["aria-busy"], "true");
    assert.equal(h.elements["prompt-status"].textContent, "A guardar…");
    assert.equal(h.timers.some(timer => timer.ms === 2500), false, "ainda não há sucesso");
    resolveDecision({ ok: true, state: "SAVED" });
    await flush();
    assert.equal(h.elements.prompt.attributes["data-state"], "success");
    assert.equal(h.timers.at(-1).ms, 2500);
});

test("ESTADOS: erro mantém o cartão com «Tentar novamente» que repete a mesma decisão", async () => {
    const answers = [{ ok: true, state: "FAILED_RETRY" }, { ok: true, state: "SAVED" }];
    const h = harness({ decision: () => answers.shift() });
    await flush();
    h.engage();
    h.click("action-save");
    await flush();
    assert.equal(h.elements.prompt.attributes["data-state"], "error");
    assert.equal(h.elements["action-save"].hidden, false);
    assert.equal(h.elements["action-save"].textContent, "Tentar novamente");
    assert.equal(h.elements["action-save"].disabled, false);
    assert.equal(h.elements["action-never"].hidden, true, "no erro só ficam «Agora não» e «Fechar» no menu");
    assert.equal(h.elements["action-not-now"].hidden, false);
    assert.equal(h.timers.some(timer => timer.ms === 2500 || timer.ms === 6000), false, "o erro não fecha o cartão");
    h.click("action-save");
    await flush();
    assert.deepEqual(h.decisions().map(item => item.decision), ["SAVE", "SAVE"]);
    assert.equal(h.elements.prompt.attributes["data-state"], "success");
});
