// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Content script do ícone do PocketVault nos campos de login e de criação de conta (ADR-0107). Registado em
// runtime só depois de o utilizador ligar a opção e conceder a permissão de host. Corre apenas no frame de topo,
// deteta campos (sem ler valores), desenha um botão mínimo num shadow DOM fechado e abre a lista num iframe
// chrome-extension:// (a página não a lê). Só reage a eventos confiáveis. Sem estilos em linha nem <style> (a CSP da
// página não os pode bloquear): tudo por CSSOM. O worker é a autoridade das credenciais; aqui nunca passam.
(() => {
    const runtime = globalThis.chrome?.runtime;
    const detection = globalThis.PocketVaultInlineDetection;
    if (!runtime?.getURL || !runtime.onMessage || !detection || window.top !== window) return;
    const localHosts = ["localhost", "127.0.0.1", "[::1]"];
    if (!(location.protocol === "https:" || (location.protocol === "http:" && localHosts.includes(location.hostname)))) return;

    const ICON_SIZE = 22;
    const MENU_WIDTH = 320;
    const MENU_MIN_HEIGHT = 56;
    const MENU_MAX_HEIGHT = 360;
    const MESSAGE_TYPE = "pocketvault-inline-menu";
    const MIN_FIELD_WIDTH = 90;
    const MAX_FIELDS = 400;
    const SCAN_ATTRIBUTES = ["type", "hidden", "class", "style", "disabled", "autocomplete", "name"];
    // URL.origin de esquemas não especiais pode ser "null" fora do Chromium; deriva-se do próprio URL.
    const extensionOrigin = runtime.getURL("").replace(/\/+$/, "");
    const label = () => globalThis.chrome?.i18n?.getMessage?.("inlineIconLabel") || "PocketVault";
    const menuTitle = () => globalThis.chrome?.i18n?.getMessage?.("inlineMenuDocTitle") || "PocketVault";

    // Sobe também a fronteira de um shadow root aberto: o anfitrião conta para visibilidade, opacidade e recorte.
    function parentOf(node) {
        if (node.parentElement) return node.parentElement;
        try { const root = node.getRootNode?.(); return root && root.host ? root.host : null; } catch { return null; }
    }
    // Mutações dentro de um shadow root aberto não chegam ao observador do documento: observa-se cada raiz uma só vez.
    const observedRoots = new WeakSet();
    function observeShadow(root) {
        if (observedRoots.has(root) || typeof MutationObserver !== "function") return;
        observedRoots.add(root);
        try { new MutationObserver(() => queueScan()).observe(root, { childList: true, subtree: true, attributes: true, attributeFilter: SCAN_ATTRIBUTES }); } catch {}
    }
    // <input> do documento e dos shadow roots abertos (até 3 níveis; fechados não são acessíveis, por desenho do browser).
    function collectInputs() {
        const found = [];
        function visit(scope, depth) {
            if (depth > 0) observeShadow(scope);
            try { found.push(...scope.querySelectorAll("input")); } catch {}
            if (depth >= 3 || found.length >= MAX_FIELDS) return;
            let all = [];
            try { all = [...scope.querySelectorAll("*")].slice(0, 5000); } catch { return; }
            for (const element of all) if (element.shadowRoot) visit(element.shadowRoot, depth + 1);
        }
        visit(document, 0);
        return found.slice(0, MAX_FIELDS);
    }
    function isVisible(element) {
        try {
            if (!element || element.isConnected === false || element.disabled === true) return false;
            const rect = element.getBoundingClientRect();
            if (!(rect.width >= 8 && rect.height >= 8) || rect.bottom < 0 || rect.right < 0 || rect.top > innerHeight || rect.left > innerWidth) return false;
            let opacity = 1;
            for (let current = element; current; current = parentOf(current)) {
                const style = getComputedStyle(current);
                if (style.display === "none" || ["hidden", "collapse"].includes(style.visibility) || style.contentVisibility === "hidden") return false;
                opacity *= Number.parseFloat(style.opacity);
                if ((style.clipPath && style.clipPath !== "none") || (style.filter && style.filter !== "none")) return false;
                if (current.inert === true || current.getAttribute?.("aria-hidden")?.toLowerCase() === "true") return false;
            }
            return !(opacity < 0.5);
        } catch { return false; }
    }
    function send(message) {
        try { return Promise.resolve(runtime.sendMessage(message)).catch(() => null); } catch { return Promise.resolve(null); }
    }
    function setStyles(element, styles) {
        for (const [name, value] of Object.entries(styles)) element.style.setProperty(name, value, "important");
    }

    // ---- Botão do ícone (shadow DOM fechado; SVG criado por DOM, sem pedidos de rede nem recursos acessíveis) ----
    let host = null;
    let shadow = null;
    const targets = new Map(); // campo -> { field, role, kind, button }
    let menu = null;
    let layoutQueued = false;

    function ensureHost() {
        if (host && host.isConnected) return;
        host = document.createElement("div");
        setStyles(host, { position: "fixed", top: "0px", left: "0px", width: "0px", height: "0px", margin: "0px", padding: "0px", border: "0px",
            overflow: "visible", "z-index": "2147483646", "pointer-events": "none", display: "block", visibility: "visible", opacity: "1" });
        shadow = host.attachShadow({ mode: "closed" });
        document.documentElement.append(host);
        for (const target of targets.values()) shadow.append(target.button);
    }
    function createButton(target) {
        const ns = "http://www.w3.org/2000/svg";
        const button = document.createElement("button");
        button.type = "button";
        button.setAttribute("aria-label", label());
        button.setAttribute("aria-haspopup", "dialog");
        button.setAttribute("aria-expanded", "false");
        setStyles(button, { position: "absolute", width: `${ICON_SIZE}px`, height: `${ICON_SIZE}px`, padding: "2px", margin: "0px", border: "0px", "border-radius": "5px",
            background: "transparent", cursor: "pointer", "pointer-events": "auto", display: "none", "box-sizing": "border-box", outline: "0px" });
        const svg = document.createElementNS(ns, "svg");
        svg.setAttribute("viewBox", "0 0 24 24");
        svg.setAttribute("width", "18");
        svg.setAttribute("height", "18");
        svg.setAttribute("aria-hidden", "true");
        svg.setAttribute("focusable", "false");
        const square = document.createElementNS(ns, "rect");
        for (const [name, value] of Object.entries({ x: "1", y: "1", width: "22", height: "22", rx: "5", fill: "#1768c9" })) square.setAttribute(name, value);
        const glyph = document.createElementNS(ns, "path");
        glyph.setAttribute("fill", "#ffffff");
        glyph.setAttribute("fill-rule", "evenodd");
        glyph.setAttribute("d", "M8.5 6h4.4a3.5 3.5 0 0 1 0 7H11v5H8.5zm2.5 2.3v2.4h1.8a1.2 1.2 0 0 0 0-2.4z");
        svg.append(square, glyph);
        button.append(svg);
        // Foco visível por teclado sem estilos de página: contorno desenhado por CSSOM.
        button.addEventListener("focus", () => setStyles(button, { outline: "2px solid #1768c9", "outline-offset": "1px" }));
        button.addEventListener("blur", () => setStyles(button, { outline: "0px", "outline-offset": "0px" }));
        button.addEventListener("click", event => { if (event.isTrusted === true) { event.preventDefault(); openMenu(target); } });
        return button;
    }

    function layout() {
        layoutQueued = false;
        for (const target of targets.values()) {
            const button = target.button;
            if (!isVisible(target.field)) { button.style.setProperty("display", "none", "important"); continue; }
            const rect = target.field.getBoundingClientRect();
            if (rect.width < MIN_FIELD_WIDTH) { button.style.setProperty("display", "none", "important"); continue; }
            setStyles(button, { display: "block", left: `${Math.round(rect.right - ICON_SIZE - 6)}px`, top: `${Math.round(rect.top + (rect.height - ICON_SIZE) / 2)}px` });
        }
        if (menu) positionMenu();
    }
    function queueLayout() {
        if (layoutQueued) return;
        layoutQueued = true;
        requestAnimationFrame(layout);
    }

    function scan() {
        let fields = [];
        try { fields = collectInputs(); } catch {}
        const found = new Map(detection.findTargets(fields, { isVisible }).map(entry => [entry.field, entry]));
        for (const [field, target] of targets) {
            const next = found.get(field);
            if (!next || next.role !== target.role || next.kind !== target.kind) {
                if (menu?.target === target) closeMenu();
                target.button.remove();
                targets.delete(field);
            }
        }
        for (const [field, entry] of found) {
            if (targets.has(field)) continue;
            const target = { field, role: entry.role, kind: entry.kind, button: null };
            target.button = createButton(target);
            targets.set(field, target);
            ensureHost();
            shadow.append(target.button);
        }
        queueLayout();
    }

    // ---- Menu (iframe da extensão) ----
    function menuGeometry() {
        const rect = menu.target.field.getBoundingClientRect();
        const width = Math.min(MENU_WIDTH, Math.max(200, innerWidth - 16));
        const left = Math.max(8, Math.min(Math.round(rect.right - width), innerWidth - width - 8));
        const below = Math.round(rect.bottom + 4);
        const top = below + menu.height <= innerHeight - 8 ? below : Math.max(8, Math.round(rect.top - menu.height - 4));
        return { width, left, top };
    }
    function menuStyles() {
        const { width, left, top } = menuGeometry();
        return { position: "fixed", top: `${top}px`, left: `${left}px`, width: `${width}px`, height: `${menu.height}px`, "max-height": `${MENU_MAX_HEIGHT}px`,
            margin: "0px", padding: "0px", border: "0px", "z-index": "2147483647", opacity: "1", display: "block", visibility: "visible", transform: "none",
            filter: "none", "clip-path": "none", "pointer-events": "auto", "color-scheme": "normal", "background-color": "transparent", "border-radius": "8px" };
    }
    function positionMenu() {
        if (!menu) return;
        menu.expected = menuStyles();
        setStyles(menu.frame, menu.expected);
    }
    // Só longhands: o Chrome serializa o atalho `background: transparent` como «none» e a comparação falharia sempre.
    function styleIntact() {
        return Object.entries(menu.expected).every(([name, value]) => menu.frame.style.getPropertyValue(name) === value);
    }
    function closeMenu({ tampered = false, restoreFocus = true } = {}) {
        const current = menu;
        if (!current) return;
        menu = null;
        current.observer?.disconnect();
        if (current.timer !== null) clearInterval(current.timer);
        current.target.button.setAttribute("aria-expanded", "false");
        try { current.frame.remove(); } catch {}
        if (restoreFocus) { try { current.target.field.focus({ preventScroll: true }); } catch {} }
        // Adulteração do contentor (remover, mudar estilo ou destino): o menu fecha-se e nada é preenchido (falha fechada).
        void tampered;
    }
    // Estilos do iframe que a página poderia alterar por regras CSS (não só pelo atributo style): qualquer desvio fecha o menu.
    const NEUTRAL = { opacity: ["1"], visibility: ["visible"], transform: ["none", ""], translate: ["none", ""], rotate: ["none", ""], scale: ["none", ""],
        filter: ["none", ""], "mix-blend-mode": ["normal", ""], "clip-path": ["none", ""], "mask-image": ["none", ""], "backdrop-filter": ["none", ""], display: ["block"], zoom: ["1", ""] };
    function frameHealthy(state) {
        try {
            const { frame } = state;
            if (!frame.isConnected || frame.parentNode !== document.documentElement || frame.src !== state.src || !styleIntact()) return false;
            const computed = getComputedStyle(frame);
            if (!Object.entries(NEUTRAL).every(([name, allowed]) => allowed.includes(computed.getPropertyValue(name).trim()))) return false;
            const root = getComputedStyle(document.documentElement);
            if (!["transform", "filter", "perspective", "translate", "rotate", "scale", "clip-path", "mask-image", "backdrop-filter"].every(name => ["none", ""].includes(root.getPropertyValue(name).trim()))) return false;
            // Clickjacking de DOM (2025): o iframe é filho de <html>, por isso a página também o esconde por regras sobre o próprio
            // <html> (opacidade, mistura de cores, visibilidade) sem tocar no iframe.
            return [["opacity", ["1", ""]], ["mix-blend-mode", ["normal", ""]], ["visibility", ["visible", ""]], ["isolation", ["auto", ""]]]
                .every(([name, allowed]) => allowed.includes(root.getPropertyValue(name).trim()));
        } catch { return false; }
    }
    function openMenu(target) {
        if (menu?.target === target) { closeMenu(); return; }
        closeMenu({ restoreFocus: false });
        if (!target.field.isConnected) return;
        const frame = document.createElement("iframe");
        const src = `${runtime.getURL("inline/menu.html")}#${target.kind}`;
        frame.src = src;
        frame.setAttribute("title", menuTitle());
        frame.setAttribute("allow", "");
        const nonce = crypto.randomUUID();
        const state = { frame, target, height: 120, observer: null, timer: null, src, expected: {} };
        menu = state;
        positionMenu();
        target.button.setAttribute("aria-expanded", "true");
        // O worker só serve um menu que este content script reivindicou (nonce que a página não vê); o nonce segue para o
        // iframe por postMessage dirigido à origem da extensão, depois de carregar.
        void send({ type: "INLINE_MENU_CLAIM", requestId: nonce, nonce, kind: target.kind }).then(response => {
            if (menu !== state) return;
            if (response?.ok !== true) { closeMenu({ restoreFocus: false }); return; }
            frame.addEventListener("load", () => {
                if (menu === state) { try { frame.contentWindow.postMessage({ type: MESSAGE_TYPE, action: "init", nonce }, extensionOrigin); } catch {} }
            }, { once: true });
            document.documentElement.append(frame);
            const check = () => { if (menu === state && !frameHealthy(state)) closeMenu({ tampered: true, restoreFocus: false }); };
            if (typeof MutationObserver === "function") {
                state.observer = new MutationObserver(check);
                try { state.observer.observe(frame, { attributes: true }); state.observer.observe(document.documentElement, { childList: true, attributes: true }); } catch {}
            }
            // Regras CSS da página (translate, máscaras, mover o iframe) não geram mutações no iframe: verificação periódica.
            state.timer = setInterval(check, 250);
            try { frame.focus(); } catch {}
        });
    }

    window.addEventListener("message", event => {
        if (!menu || event.source !== menu.frame.contentWindow || event.origin !== extensionOrigin) return;
        const data = event.data;
        if (!data || typeof data !== "object" || data.type !== MESSAGE_TYPE) return;
        if (data.action === "close") closeMenu();
        else if (data.action === "resize" && Number.isSafeInteger(data.height) && data.height >= MENU_MIN_HEIGHT && data.height <= MENU_MAX_HEIGHT) {
            menu.height = data.height;
            positionMenu();
        }
    });

    document.addEventListener("pointerdown", event => {
        if (event.isTrusted !== true || !menu) return;
        if (event.composedPath?.().includes(host)) return;
        closeMenu({ restoreFocus: false });
    }, true);
    document.addEventListener("keydown", event => {
        if (event.isTrusted !== true) return;
        if (event.key === "Escape" && menu) { event.stopPropagation(); closeMenu(); return; }
        // Alt+Seta para baixo abre o menu a partir do campo (equivalente por teclado ao clique no ícone).
        if (event.key === "ArrowDown" && event.altKey && !event.ctrlKey && !event.metaKey) {
            const target = targets.get(event.target);
            if (target) { event.preventDefault(); openMenu(target); }
        }
    }, true);

    // Mesmo grupo = mesmo <form> ou mesmo shadow root aberto (campos soltos do documento: null).
    function groupOf(field) {
        try { if (field.form) return field.form; const root = field.getRootNode?.(); return root && root.host ? root : null; } catch { return null; }
    }
    // Escrita da password gerada (criação de conta). Vem do worker (canal da extensão que a página não observa) e só
    // é aceite com o menu de registo aberto; escreve só nos campos de password novos do mesmo formulário.
    function setFieldValue(field, value) {
        const prototype = Object.getPrototypeOf(field);
        const setter = Object.getOwnPropertyDescriptor(prototype, "value")?.set ?? Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value")?.set;
        if (typeof setter === "function") setter.call(field, value); else field.value = value;
        field.dispatchEvent(new Event("input", { bubbles: true }));
        field.dispatchEvent(new Event("change", { bubbles: true }));
    }
    runtime.onMessage.addListener((message, sender, sendResponse) => {
        if (sender?.id !== runtime.id || sender.tab !== undefined || sender.url !== runtime.getURL("worker/index.js") || message?.type !== "INLINE_APPLY_PASSWORD") return false;
        let password = message.password;
        let applied = false;
        try {
            const current = menu;
            if (current?.target.kind === "register" && typeof password === "string" && password.length >= 12 && password.length <= 64 && isVisible(current.target.field)) {
                const peers = collectInputs().filter(field => String(field.type).toLowerCase() === "password" && groupOf(field) === groupOf(current.target.field) && isVisible(field) && field.disabled !== true && field.readOnly !== true
                    && !String(field.autocomplete ?? "").toLowerCase().split(/\s+/).includes("current-password"));
                for (const field of peers.slice(0, 3)) setFieldValue(field, password);
                applied = peers.length > 0;
                if (applied) closeMenu();
            }
        } catch { applied = false; }
        password = "";
        message.password = "";
        sendResponse({ ok: applied });
        return false;
    });

    // ---- Arranque e vigilância de SPAs ----
    let scanTimer = null;
    function queueScan() {
        if (scanTimer !== null) return;
        scanTimer = setTimeout(() => { scanTimer = null; scan(); }, 250);
    }
    scan();
    if (typeof MutationObserver === "function") {
        try { new MutationObserver(records => { if (records.some(record => record.target !== host && record.target !== menu?.frame)) queueScan(); }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: SCAN_ATTRIBUTES }); } catch {}
    }
    addEventListener("scroll", queueLayout, { capture: true, passive: true });
    addEventListener("resize", queueLayout, { passive: true });
    document.addEventListener("focusin", event => { if (event.isTrusted === true) queueScan(); }, true);
})();
