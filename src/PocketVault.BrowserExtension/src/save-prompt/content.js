// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Content script do pedido «Guardar password?». Registado dinamicamente só depois de o
// utilizador ativar a funcionalidade e conceder a permissão opcional de host. Corre apenas no
// frame de topo; só reage a eventos confiáveis; não envia domínio nem URL (o worker usa o sender).
(() => {
    const runtime = globalThis.chrome?.runtime;
    const detection = globalThis.PocketVaultSavePromptDetection;
    if (!runtime?.sendMessage || !detection || window.top !== window) return;
    const localHosts = ["localhost", "127.0.0.1", "[::1]"];
    if (!(location.protocol === "https:" || (location.protocol === "http:" && localHosts.includes(location.hostname)))) return;

    const SETTLE_MS = 4000;
    const DEDUPE_MS = 1500;
    const BAR_HEIGHT = 96;
    const CARD_WIDTH = 392;
    const MAX_BAR_HEIGHT = 360;
    // URL.origin de esquemas não especiais pode ser "null" fora do Chromium; deriva-se do próprio URL.
    const extensionOrigin = runtime.getURL("").replace(/\/+$/, "");
    const typedFields = new WeakSet();
    let lastCaptureAt = -Infinity;
    let bar = null;

    function isVisible(element) {
        try {
            if (!element || element.isConnected === false) return false;
            if (typeof element.getClientRects === "function" && element.getClientRects().length === 0) return false;
            for (let current = element; current; current = current.parentElement) {
                const style = getComputedStyle(current);
                if (style.display === "none" || ["hidden", "collapse"].includes(style.visibility) || Number.parseFloat(style.opacity) === 0) return false;
            }
            return true;
        } catch { return false; }
    }
    function fieldsFor(form) {
        try {
            if (form && typeof form.querySelectorAll === "function") return [...form.querySelectorAll("input")].filter(field => field.form === form);
            return [...document.querySelectorAll("input")].filter(field => !field.form);
        } catch { return []; }
    }
    function send(message) {
        try { return Promise.resolve(runtime.sendMessage(message)).catch(() => null); } catch { return Promise.resolve(null); }
    }
    function hasActivation() {
        const activation = globalThis.navigator?.userActivation;
        return !activation || activation.isActive === true;
    }

    function capture(form) {
        if (!hasActivation()) return;
        let result = detection.classifyFields(fieldsFor(form ?? null), { isVisible });
        if (!result || !typedFields.has(result.passwordField)) return;
        const timestamp = Date.now();
        if (timestamp - lastCaptureAt < DEDUPE_MS) return;
        lastCaptureAt = timestamp;
        const passwordField = result.passwordField;
        const message = { type: "SAVE_CANDIDATE", kind: result.kind, username: result.username, password: result.password };
        result = null;
        const sent = send(message);
        message.password = "";
        void sent.then(response => { if (response?.state === "CAPTURED") watchOutcome(passwordField); });
    }

    // SPA: sem navegação, o login só é considerado concluído se o campo de password desaparecer.
    function watchOutcome(passwordField) {
        let done = false;
        let observer = null;
        const finish = gone => {
            if (done) return;
            done = true;
            observer?.disconnect();
            void send({ type: gone ? "SAVE_PROMPT_SETTLED" : "SAVE_CANDIDATE_DISCARD" }).then(response => { if (gone && response?.show === true) showBar(response.nonce); });
        };
        if (!isVisible(passwordField)) { finish(true); return; }
        if (typeof MutationObserver === "function") {
            observer = new MutationObserver(() => { if (!isVisible(passwordField)) finish(true); });
            try { observer.observe(document.documentElement, { childList: true, subtree: true, attributes: true }); } catch { observer = null; }
        }
        setTimeout(() => finish(!isVisible(passwordField)), SETTLE_MS);
    }

    // Cartão flutuante no canto superior direito (a margem transparente do iframe leva a sombra do cartão).
    const frameStyle = {
        position: "fixed", top: "8px", right: "8px", left: "auto", bottom: "auto", width: `${CARD_WIDTH}px`, "max-width": "calc(100vw - 16px)", height: `${BAR_HEIGHT}px`, "max-height": `${MAX_BAR_HEIGHT}px`,
        margin: "0px", padding: "0px", border: "0px", "z-index": "2147483647", opacity: "1", display: "block", visibility: "visible",
        transform: "none", filter: "none", "clip-path": "none", "pointer-events": "auto", "color-scheme": "normal", background: "transparent"
    };
    // Aplica o estilo e devolve a serialização que o próprio browser guardou. A comparação de integridade usa essa
    // fotografia e não os literais: o Chrome 159 serializa `background: transparent` como `none`, e comparar com o
    // literal fazia a barra fechar-se como «adulterada» logo ao abrir.
    function applyStyle(frame, height) {
        const wanted = { ...frameStyle, height: `${height}px` };
        for (const [name, value] of Object.entries(wanted)) frame.style.setProperty(name, value, "important");
        return Object.fromEntries(Object.keys(wanted).map(name => [name, frame.style.getPropertyValue(name)]));
    }
    function styleIntact(frame, snapshot) {
        return Object.entries(snapshot).every(([name, value]) => frame.style.getPropertyValue(name) === value
            && frame.style.getPropertyPriority(name) === "important");
    }
    // Clickjacking de DOM (2025): o iframe é filho de <html>; a página também o esconde por regras sobre o próprio <html> (máscara,
    // recorte, opacidade, mistura, visibilidade), que não geram mutações no iframe. Mesmos critérios do menu inline (inline/content.js).
    function rootHealthy() {
        try {
            const root = getComputedStyle(document.documentElement);
            const read = name => (typeof root.getPropertyValue === "function" ? root.getPropertyValue(name) : "").trim();
            return ["transform", "filter", "perspective", "translate", "rotate", "scale", "clip-path", "mask-image", "backdrop-filter"].every(name => ["none", ""].includes(read(name)))
                && [["opacity", ["1", ""]], ["mix-blend-mode", ["normal", ""]], ["visibility", ["visible", ""]], ["isolation", ["auto", ""]]].every(([name, allowed]) => allowed.includes(read(name)));
        } catch { return false; }
    }
    function closeBar({ tampered = false } = {}) {
        const current = bar;
        if (!current) return;
        bar = null;
        current.observer?.disconnect();
        if (current.timer) { try { clearInterval(current.timer); } catch {} }
        try { current.frame.remove(); } catch {}
        if (tampered) void send({ type: "SAVE_PROMPT_TAMPERED" });
    }
    function showBar(nonce) {
        if (bar || typeof nonce !== "string") return;
        const frame = document.createElement("iframe");
        const src = runtime.getURL("save-prompt/bar.html");
        frame.src = src;
        frame.setAttribute("title", globalThis.chrome?.i18n?.getMessage?.("barDocTitle") || "PocketVault");
        frame.setAttribute("allow", "");
        const state = { frame, height: BAR_HEIGHT, snapshot: null, observer: null, src };
        state.snapshot = applyStyle(frame, state.height);
        bar = state;
        // O nonce segue só para este iframe, depois de carregado, com a origem da extensão como destino.
        frame.addEventListener("load", () => {
            try { frame.contentWindow?.postMessage({ type: "pocketvault-save-prompt-nonce", nonce }, extensionOrigin); } catch {}
        }, { once: true });
        document.documentElement.append(frame);
        if (typeof MutationObserver === "function") {
            // Adulteração (remover, mudar estilo ou destino) descarta o pedido: falha fechada.
            state.observer = new MutationObserver(() => {
                if (bar !== state) return;
                if (frame.isConnected === false || frame.src !== src || !styleIntact(frame, state.snapshot) || !rootHealthy()) closeBar({ tampered: true });
            });
            try {
                state.observer.observe(frame, { attributes: true });
                state.observer.observe(document.documentElement, { childList: true, attributes: true });
            } catch {}
        }
        if (typeof setInterval === "function") {
            state.timer = setInterval(() => {
                if (bar === state && (frame.isConnected === false || !rootHealthy())) closeBar({ tampered: true });
            }, 250);
        }
    }

    document.addEventListener("input", event => { if (event.isTrusted && String(event.target?.type).toLowerCase() === "password") typedFields.add(event.target); }, true);
    document.addEventListener("paste", event => { if (event.isTrusted && String(event.target?.type).toLowerCase() === "password") typedFields.add(event.target); }, true);
    document.addEventListener("submit", event => { if (event.isTrusted) capture(event.target); }, true);
    document.addEventListener("click", event => {
        if (!event.isTrusted) return;
        let button = null;
        try { button = event.target?.closest?.("button, input[type=submit], input[type=image]") ?? null; } catch {}
        if (!button || !["submit", "image"].includes(String(button.type ?? "submit").toLowerCase())) return;
        capture(button.form ?? null);
    }, true);
    document.addEventListener("keydown", event => {
        if (!event.isTrusted) return;
        if (event.key === "Escape" && bar) { closeBar(); void send({ type: "SAVE_PROMPT_DISMISS" }); return; }
        if (event.key === "Enter" && event.target?.tagName === "INPUT") capture(event.target.form ?? null);
    }, true);
    window.addEventListener("message", event => {
        if (!bar || event.source !== bar.frame.contentWindow || event.origin !== extensionOrigin) return;
        const data = event.data;
        if (!data || typeof data !== "object" || data.type !== "pocketvault-save-prompt") return;
        if (data.action === "close") closeBar();
        else if (data.action === "resize" && Number.isSafeInteger(data.height) && data.height >= 48 && data.height <= MAX_BAR_HEIGHT) {
            bar.height = data.height;
            bar.snapshot = applyStyle(bar.frame, data.height);
        }
    });

    void send({ type: "SAVE_PROMPT_QUERY" }).then(response => { if (response?.show === true) showBar(response.nonce); });
})();
