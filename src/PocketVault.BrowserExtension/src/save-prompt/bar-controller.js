// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { t } from "../i18n/i18n.js";
import { SAVE_PROMPT_TTL_MS, createActivationGate, describePrompt, resolveSaveAction, resultMessage } from "./bar-model.js";

// Controlador da barra «Guardar password?» dentro do iframe da extensão. Só recebe dados de
// apresentação do worker; a password nunca chega aqui. Usa textContent (nunca HTML) e só reage a
// eventos confiáveis, com a barra visível e sem oclusão (IntersectionObserver v2).
const MESSAGE_TYPE = "pocketvault-save-prompt";
const MIN_HEIGHT = 48;
const MAX_HEIGHT = 360;
// Margem transparente do iframe para a sombra do cartão.
const FRAME_PADDING = 16;
const RESULT_CLOSE_MS = 6000;
// Sucesso: o cartão fecha-se sozinho pouco depois, para não ficar a tapar a página.
const SUCCESS_CLOSE_MS = 2500;
const SUCCESS_STATES = new Set(["SAVED", "UPDATED"]);
// Chaves lógicas -> elementos. SAVE_NEW e CLOSE_MENU são itens do menu «⋯» que enviam SAVE e CLOSE.
const BUTTONS = Object.freeze({
    UPDATE: "action-update", SAVE: "action-save", SAVE_NEW: "action-save-new", NOT_NOW: "action-not-now", NEVER: "action-never",
    EDIT: "action-edit", CLOSE: "action-close", CLOSE_MENU: "action-close-menu"
});
const DECISION_OF = Object.freeze({ SAVE_NEW: "SAVE", CLOSE_MENU: "CLOSE" });
const SENDS_DECISION = new Set(["UPDATE", "SAVE", "NOT_NOW", "NEVER", "CLOSE"]);
const RESULT_CLOSES_AT_ONCE = new Set(["DISMISSED"]);
// Lidos em cada utilização (não na importação) para seguirem o idioma do browser.
const LABEL_UPDATE = () => t("barUpdate");
const LABEL_CONFIRM = () => t("barConfirmUpdate");
const CONFIRM_NOTICE = () => t("barConfirmNotice");
const LABEL_PANEL = () => t("barSaveWithChanges");
const LABEL_RETRY = () => t("barRetry");

// Observação de visibilidade (IntersectionObserver v2): 100% intersetada, sem oclusão nem transparência.
// Exportada para o ensaio em browser real usar exatamente as mesmas opções que a barra.
export function observeBarVisibility(ObserverType, target, onChange) {
    const observer = new ObserverType(entries => {
        const entry = entries[entries.length - 1];
        const rect = entry?.boundingClientRect;
        const geometry = rect ? [rect.left, rect.top, rect.width, rect.height].join(",") : "";
        onChange(entry?.isIntersecting === true && entry.isVisible === true && entry.intersectionRatio >= 1, geometry);
    }, { threshold: [1], trackVisibility: true, delay: 100 });
    observer.observe(target);
    return observer;
}

export function startSavePromptBar({
    document, runtime, parent, parentOrigin, IntersectionObserverType, getNonce = () => undefined, now = () => performance.now(), setTimeout: schedule = globalThis.setTimeout
}) {
    const byId = id => document.querySelector(`#${id}`);
    const prompt = byId("prompt");
    const status = byId("prompt-status");
    const panel = byId("edit-panel");
    const more = byId("action-more");
    const menu = byId("action-menu");
    const buttons = Object.fromEntries(Object.entries(BUTTONS).map(([action, id]) => [action, byId(id)]));
    let view = null;
    let description = null;
    let finished = false;
    let busy = false;
    let armed = false;
    // Última decisão que falhou com possibilidade de repetição («Tentar novamente»).
    let retry = null;
    let observer = null;
    let gate = createActivationGate({ now, visibilitySupported: false });

    function post(action, extra = {}) {
        try { parent.postMessage({ type: MESSAGE_TYPE, action, ...extra }, parentOrigin); } catch { /* Sem pai não há nada a avisar. */ }
    }
    function resize() {
        const height = Math.ceil(Number(prompt?.getBoundingClientRect?.().height ?? document.documentElement?.scrollHeight));
        if (Number.isFinite(height)) post("resize", { height: Math.min(MAX_HEIGHT, Math.max(MIN_HEIGHT, height + FRAME_PADDING)) });
    }
    function close() {
        observer?.disconnect();
        post("close");
    }
    function setState(name) { prompt.setAttribute("data-state", name); }
    function menuOpen() { return menu.hidden === false; }
    function setMenu(open, { focus = false } = {}) {
        menu.hidden = !open;
        more.setAttribute("aria-expanded", String(open));
        if (open && focus) menuItems().find(item => !item.hidden)?.focus?.();
        resize();
    }
    function menuItems() { return description ? description.menu.map(action => buttons[action]) : []; }

    function showResult(state) {
        finished = true;
        setMenu(false);
        for (const button of Object.values(buttons)) button.hidden = true;
        more.hidden = true;
        panel.hidden = true;
        prompt.setAttribute("aria-busy", "false");
        setState(SUCCESS_STATES.has(state) ? "success" : "info");
        status.textContent = resultMessage(state);
        if (RESULT_CLOSES_AT_ONCE.has(state)) { close(); return; }
        buttons.CLOSE.hidden = false;
        resize();
        schedule(close, SUCCESS_STATES.has(state) ? SUCCESS_CLOSE_MS : RESULT_CLOSE_MS);
    }

    // Erro com repetição: o cartão fica aberto, com a ação principal «Tentar novamente»; a password continua só em memória no worker.
    function showRetry(request) {
        retry = request;
        busy = false;
        for (const button of Object.values(buttons)) { button.disabled = false; button.hidden = true; }
        buttons[description.primary].hidden = false;
        buttons[description.primary].textContent = LABEL_RETRY();
        // Com a escrita por repetir só ficam «Agora não» e «Fechar» no menu.
        for (const action of description.menu) buttons[action].hidden = !["NOT_NOW", "CLOSE_MENU"].includes(action);
        more.hidden = false;
        setMenu(false);
        panel.hidden = true;
        prompt.setAttribute("aria-busy", "false");
        setState("error");
        status.textContent = resultMessage("FAILED_RETRY");
        resize();
    }

    function disarm() {
        if (!armed) return;
        armed = false;
        status.textContent = "";
        buttons.UPDATE.textContent = LABEL_UPDATE();
        if (view) refreshPanelLabel();
    }
    async function send(action, edits) {
        busy = true;
        retry = null;
        setMenu(false);
        for (const button of Object.values(buttons)) button.disabled = true;
        more.disabled = true;
        prompt.setAttribute("aria-busy", "true");
        setState("saving");
        // Estado de carga só para decisões que escrevem; as restantes fecham ou respondem de imediato.
        if (action === "SAVE" || action === "UPDATE") status.textContent = t("barSaving");
        resize();
        let response = null;
        try {
            const message = { type: "SAVE_PROMPT_DECISION", decision: action };
            if (edits) message.edits = edits;
            response = await runtime.sendMessage(message);
        } catch { response = null; }
        more.disabled = false;
        // O sucesso só aparece depois de o worker confirmar que a escrita terminou.
        if (response?.ok === true && response.state === "FAILED_RETRY") { showRetry({ action, edits }); return; }
        showResult(response?.ok === true && typeof response.state === "string" ? response.state : "FAILED");
    }
    // Substituir uma password guardada pede uma segunda confirmação confiável (a primeira só arma).
    async function decide(action, edits) {
        if (finished || busy || !SENDS_DECISION.has(action)) return;
        if (action === "UPDATE" && !armed) {
            armed = true;
            buttons.UPDATE.textContent = LABEL_CONFIRM();
            byId("edit-submit").textContent = LABEL_CONFIRM();
            status.textContent = CONFIRM_NOTICE();
            resize();
            return;
        }
        await send(action, edits);
    }

    function currentEdits() {
        return { name: byId("edit-name").value, username: byId("edit-username").value, folder: byId("edit-folder").value };
    }
    // Ação real do painel: «Atualizar» só se nada mudou; senão cria uma entrada nova.
    function panelAction() {
        return resolveSaveAction(view.canUpdate === true ? "UPDATE" : "SAVE", currentEdits(), view);
    }
    function refreshPanelLabel() {
        if (armed) return;
        byId("edit-submit").textContent = view.canUpdate === true ? (panelAction() === "UPDATE" ? LABEL_UPDATE() : t("barSaveAsNew")) : LABEL_PANEL();
    }

    function toggleEdit() {
        const opening = panel.hidden;
        panel.hidden = !opening;
        buttons.EDIT.setAttribute("aria-expanded", String(opening));
        if (opening) {
            byId("edit-name").value = view.suggestedName ?? "";
            byId("edit-username").value = view.username ?? "";
            byId("edit-folder").value = "";
            refreshPanelLabel();
            byId("edit-name").focus();
        }
        resize();
    }

    function onAction(key, event) {
        const action = DECISION_OF[key] ?? key;
        if (!gate.allows(event, action) || finished || busy) return;
        event.preventDefault?.();
        if (retry && key === description.primary) void send(retry.action, retry.edits);
        else if (key === "EDIT") { setMenu(false); toggleEdit(); }
        else void decide(action);
    }

    for (const [key, button] of Object.entries(buttons)) button.addEventListener("click", event => onAction(key, event));
    // Abrir ou fechar o menu não decide nada: basta um evento confiável.
    more.addEventListener("click", event => {
        if (event?.isTrusted !== true || finished || busy) return;
        event.preventDefault?.();
        setMenu(!menuOpen());
    });
    menu.addEventListener("keydown", event => {
        if (event?.isTrusted !== true || !["ArrowDown", "ArrowUp", "Home", "End"].includes(event.key)) return;
        const items = menuItems().filter(item => !item.hidden);
        if (items.length === 0) return;
        const index = items.findIndex(item => item === document.activeElement);
        const next = event.key === "Home" ? 0 : event.key === "End" ? items.length - 1
            : (index + (event.key === "ArrowDown" ? 1 : -1) + items.length) % items.length;
        event.preventDefault?.();
        items[next].focus?.();
    });
    panel.addEventListener("submit", event => {
        if (!gate.allows(event, "SAVE") || finished || busy) { event?.preventDefault?.(); return; }
        event.preventDefault();
        void decide(panelAction(), currentEdits());
    });
    panel.addEventListener("input", () => { if (!view) return; disarm(); refreshPanelLabel(); });
    document.addEventListener("keydown", event => {
        if (event?.isTrusted !== true || event.key !== "Escape" || finished || busy) return;
        // Primeiro Esc fecha o menu e devolve o foco ao «⋯»; o seguinte dispensa o pedido.
        if (menuOpen()) { setMenu(false); more.focus?.(); return; }
        void decide(view?.state === "LOCKED_NOTICE" ? "CLOSE" : "NOT_NOW");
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
            observer = observeBarVisibility(IntersectionObserverType, prompt, (visible, geometry) => gate.onVisibility(visible, geometry));
            gate = createActivationGate({ now, visibilitySupported: observer.trackVisibility === true });
        } catch { observer = null; }
    }

    async function claim() {
        // Só o iframe criado pelo content script recebe o nonce; um iframe embutido pela página fica inerte.
        const nonce = await getNonce();
        if (nonce === null) return;
        let response = null;
        try { response = await runtime.sendMessage({ type: "SAVE_PROMPT_CLAIM", parentOrigin, ...(typeof nonce === "string" ? { nonce } : {}) }); } catch { response = null; }
        description = describePrompt(response);
        if (!description) { post("close"); return; }
        view = response;
        byId("prompt-title").textContent = description.title;
        byId("prompt-description").textContent = description.description;
        for (const [action, button] of Object.entries(buttons)) button.hidden = !description.actions.includes(action);
        more.hidden = description.menu.length === 0;
        if (view.canUpdate === true) buttons.SAVE_NEW.textContent = t("barSaveAsNew");
        setState("offer");
        prompt.hidden = false;
        schedule(() => { if (!finished) close(); }, SAVE_PROMPT_TTL_MS);
        observeVisibility();
        resize();
    }

    return claim();
}
