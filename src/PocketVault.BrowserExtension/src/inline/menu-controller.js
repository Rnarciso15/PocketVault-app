// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { observeBarVisibility } from "../save-prompt/bar-controller.js";
import { createActivationGate } from "../save-prompt/bar-model.js";
import { t } from "../i18n/i18n.js";
import {
    MENU_MAX_HEIGHT, MENU_MESSAGE_TYPE, MENU_MIN_HEIGHT, MENU_TTL_MS, PARTIAL_FILL_STEPS, SUGGESTED_PASSWORD_LENGTH, describeView, fillResultMessage,
    pickVaultId, viewForAccount, viewForCredentials, viewForVaultStatus
} from "./menu-model.js";

// Controlador do menu dentro do iframe da extensão (ADR-0107). Só mostra o que o worker devolve (nomes e
// utilizadores, nunca passwords), usa textContent (nunca HTML) e só reage a eventos confiáveis, com o menu visível
// e sem oclusão (IntersectionObserver v2) e depois de uma permanência mínima do ponteiro/foco (clickjacking).
// Não pede nem recebe a password mestra: com o cofre bloqueado, só indica que é preciso desbloquear no popup.
const PROTOCOL_VERSION = 1;
const PARTIAL_FILL_CLOSE_MS = 3500;

export function startInlineMenu({
    document, runtime, parent, parentOrigin, kind, nonce, IntersectionObserverType, generatePassword, now = () => performance.now(),
    setTimeout: schedule = globalThis.setTimeout, randomId = () => crypto.randomUUID()
}) {
    const byId = id => document.querySelector(`#${id}`);
    const menu = byId("menu");
    const title = byId("menu-title");
    const body = byId("menu-body");
    const list = byId("menu-list");
    const suggest = byId("menu-suggest");
    const generated = byId("menu-generated");
    const status = byId("menu-status");
    const useButton = byId("menu-use");
    const anotherButton = byId("menu-another");
    const closeButton = byId("menu-close");
    let finished = false;
    let busy = false;
    let observer = null;
    let vaultId = null;
    let suggestion = "";
    let gate = createActivationGate({ now, visibilitySupported: false });

    function post(action, extra = {}) {
        try { parent.postMessage({ type: MENU_MESSAGE_TYPE, action, ...extra }, parentOrigin); } catch { /* Sem pai não há nada a avisar. */ }
    }
    function resize() {
        const height = Math.ceil(Number(menu.getBoundingClientRect?.().height ?? document.documentElement?.scrollHeight));
        if (Number.isFinite(height)) post("resize", { height: Math.min(MENU_MAX_HEIGHT, Math.max(MENU_MIN_HEIGHT, height)) });
    }
    function close() {
        finished = true;
        suggestion = "";
        generated.textContent = "";
        observer?.disconnect();
        post("close");
    }
    async function ask(type, fields = {}) {
        try { return await runtime.sendMessage({ protocolVersion: PROTOCOL_VERSION, requestId: randomId(), type, ...fields }); } catch { return null; }
    }

    function render(view) {
        const text = describeView(view);
        title.textContent = text.title;
        body.textContent = text.body;
        body.hidden = text.body === "";
        list.replaceChildren();
        list.hidden = view.state !== "LIST";
        suggest.hidden = view.state !== "SUGGEST";
        status.textContent = "";
        if (view.state === "LIST") {
            for (const entry of view.entries) {
                const item = document.createElement("li");
                const button = document.createElement("button");
                button.type = "button";
                button.className = "entry";
                const name = document.createElement("span");
                name.className = "entry-name";
                name.textContent = entry.name || entry.credentialHost;
                const user = document.createElement("span");
                user.className = "entry-user";
                user.textContent = entry.username;
                button.append(name, user);
                button.setAttribute("aria-label", t("inlineEntryLabel", entry.name || entry.credentialHost, entry.username));
                button.addEventListener("click", event => { if (gate.allows(event, "FILL")) void fill(entry.entryId); });
                item.append(button);
                list.append(item);
            }
        }
        resize();
    }

    async function fill(entryId) {
        if (finished || busy || !vaultId) return;
        busy = true;
        const response = await ask("FILL_CREDENTIAL", { vaultId, entryId, allowSubdomains: false });
        busy = false;
        const state = response?.ok === true ? response.state : "STALE";
        if (state === "FILLED" && PARTIAL_FILL_STEPS.includes(response.step)) {
            // Uma só etapa preenchida: mantém a indicação visível (e anunciada pelo leitor de ecrã) antes de fechar.
            status.textContent = fillResultMessage(state, response.step);
            resize();
            schedule(() => { if (!finished) close(); }, PARTIAL_FILL_CLOSE_MS);
            return;
        }
        if (state === "FILLED") { close(); return; }
        if (state === "LOCKED") { render({ state: "LOCKED" }); return; }
        status.textContent = fillResultMessage(state);
        resize();
    }

    function newSuggestion() {
        suggestion = generatePassword({ length: SUGGESTED_PASSWORD_LENGTH, excludeAmbiguous: false });
        generated.textContent = suggestion;
    }
    async function usePassword() {
        if (finished || busy || !suggestion) return;
        busy = true;
        let password = suggestion;
        const response = await ask("INLINE_FILL_PASSWORD", { password });
        password = "";
        busy = false;
        if (response?.ok === true && response.state === "FILLED") { close(); return; }
        status.textContent = t("inlineFillFailed");
        resize();
    }

    useButton.addEventListener("click", event => { if (gate.allows(event, "USE")) void usePassword(); });
    // Gerar outra é local e inofensiva: basta um evento confiável.
    anotherButton.addEventListener("click", event => { if (event.isTrusted === true && !finished && !busy) { newSuggestion(); resize(); } });
    closeButton.addEventListener("click", event => { if (gate.allows(event, "CLOSE")) close(); });
    document.addEventListener("keydown", event => {
        if (event?.isTrusted !== true || finished) return;
        if (event.key === "Escape") { close(); return; }
        if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
        const buttons = [...document.querySelectorAll("#menu-list .entry")];
        const index = buttons.indexOf(document.activeElement);
        if (!buttons.length) return;
        event.preventDefault?.();
        buttons[(index + (event.key === "ArrowDown" ? 1 : -1) + buttons.length) % buttons.length].focus();
    });

    const trusted = event => event?.isTrusted === true;
    document.addEventListener("pointerover", event => { if (trusted(event)) gate.onPointer(true, event.target ?? null); });
    document.addEventListener("pointermove", event => { if (trusted(event)) gate.onPointer(true, event.target ?? null); });
    document.addEventListener("mouseout", event => { if (trusted(event) && event.relatedTarget == null) gate.onPointer(false); });
    document.addEventListener("focusin", event => { if (trusted(event)) gate.onFocus(true); });
    document.addEventListener("focusout", event => { if (trusted(event) && event.relatedTarget == null) gate.onFocus(false); });

    function observeVisibility() {
        if (typeof IntersectionObserverType !== "function") return;
        try {
            observer = observeBarVisibility(IntersectionObserverType, menu, (visible, geometry) => gate.onVisibility(visible, geometry));
            gate = createActivationGate({ now, visibilitySupported: observer.trackVisibility === true });
        } catch { observer = null; }
    }

    async function load() {
        // Prova ao worker que este iframe foi aberto pelo content script (nonce); sem isso não mostra nem envia nada.
        const hello = await ask("INLINE_MENU_HELLO", { nonce });
        if (hello?.ok !== true) { finished = true; return; }
        menu.hidden = false;
        observeVisibility();
        schedule(() => { if (!finished) close(); }, MENU_TTL_MS);
        if (kind === "register") {
            // Criação de conta: sugestão gerada localmente; não toca no cofre nem em credenciais.
            newSuggestion();
            render({ state: "SUGGEST" });
            return;
        }
        render({ state: "LOADING" });
        const account = viewForAccount(await ask("GET_STATUS"));
        if (account) { render(account); return; }
        const vaultStatus = await ask("GET_VAULT_STATUS");
        const locked = viewForVaultStatus(vaultStatus);
        if (locked) { render(locked); return; }
        vaultId = pickVaultId(vaultStatus, vaultStatus?.vaultId ? null : await ask("LIST_VAULTS"));
        if (!vaultId) { render({ state: "ERROR" }); return; }
        render(viewForCredentials(await ask("LIST_MATCHING_CREDENTIALS", { vaultId, allowSubdomains: false })));
        document.querySelector("#menu-list .entry")?.focus();
    }

    return load();
}
