// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
(() => {
    const runtime = globalThis.chrome?.runtime;
    if (!runtime?.onMessage || location.protocol !== "https:" || window.top !== window) return;

    // Sobe também a fronteira de um shadow root aberto (o anfitrião conta para visibilidade, opacidade e recorte).
    function parentOf(node) {
        if (node.parentElement) return node.parentElement;
        try { const root = node.getRootNode?.(); return root && root !== node && root.host ? root.host : null; } catch { return null; }
    }
    function isVisible(element) {
        if (!element || element.isConnected === false || element.disabled === true || element.readOnly === true) return false;
        try { if (typeof element.getClientRects === "function" && element.getClientRects().length === 0) return false; } catch { return false; }
        let rect;
        try {
            if (typeof element.getBoundingClientRect !== "function") return false;
            rect = element.getBoundingClientRect();
            if (!rect || !Number.isFinite(rect.left) || !Number.isFinite(rect.top) || !Number.isFinite(rect.width) || !Number.isFinite(rect.height)
                || rect.width < 8 || rect.height < 8) return false;
            const viewportWidth = Number(globalThis.innerWidth);
            const viewportHeight = Number(globalThis.innerHeight);
            if (!(viewportWidth > 0 && viewportHeight > 0)) return false;
            let left = Math.max(0, rect.left);
            let top = Math.max(0, rect.top);
            let right = Math.min(viewportWidth, rect.right ?? rect.left + rect.width);
            let bottom = Math.min(viewportHeight, rect.bottom ?? rect.top + rect.height);
            const originalArea = rect.width * rect.height;
            let opacity = 1;
            for (let current = element; current; current = parentOf(current)) {
                const style = getComputedStyle(current);
                const ownOpacity = Number.parseFloat(style.opacity);
                if (Number.isFinite(ownOpacity)) opacity *= ownOpacity;
                if ((style.clipPath && style.clipPath !== "none") || (style.clip && !["auto", "none"].includes(style.clip))
                    || (style.maskImage && style.maskImage !== "none") || (style.filter && style.filter !== "none")
                    || style.contentVisibility === "hidden") return false;
                if (["hidden", "clip", "scroll", "auto"].some(value => [style.overflow, style.overflowX, style.overflowY].includes(value))) {
                    const clip = current.getBoundingClientRect?.();
                    if (clip) {
                        left = Math.max(left, clip.left);
                        top = Math.max(top, clip.top);
                        right = Math.min(right, clip.right ?? clip.left + clip.width);
                        bottom = Math.min(bottom, clip.bottom ?? clip.top + clip.height);
                    }
                }
            }
            if (opacity < 0.5 || right - left < 8 || bottom - top < 8 || ((right - left) * (bottom - top)) / originalArea < 0.5) return false;
        } catch { return false; }
        for (let current = element; current; current = parentOf(current)) {
            if (current.inert === true || current.hasAttribute?.("inert")) return false;
            if (current.getAttribute?.("aria-hidden")?.toLowerCase() === "true") return false;
            try {
                const style = getComputedStyle(current);
                if (style.display === "none" || ["hidden", "collapse"].includes(style.visibility)) return false;
            } catch { return false; }
        }
        return true;
    }
    const USERNAME_TYPES = ["text", "email", "tel", ""];
    const SKIP_HINT = /search|pesquis|query|otp|one[-_]?time|verification|captcha|token|newsletter|subscri|coupon|cupao|promo/;
    function tokens(field) { return String(field.autocomplete ?? "").trim().toLowerCase().split(/\s+/).filter(Boolean); }
    function isPassword(field) { return isVisible(field) && String(field.type).toLowerCase() === "password"; }
    function fieldHints(field) {
        return `${field.name ?? ""} ${field.id ?? ""} ${field.autocomplete ?? ""} ${field.getAttribute?.("aria-label") ?? ""} ${field.getAttribute?.("placeholder") ?? ""}`.toLowerCase();
    }
    function usernameFields(fields) {
        const visible = fields.filter(field => isVisible(field) && USERNAME_TYPES.includes(String(field.type ?? "").toLowerCase())
            && !tokens(field).includes("one-time-code") && !SKIP_HINT.test(fieldHints(field)));
        const explicit = visible.filter(field => tokens(field).some(token => token === "username" || token === "email"));
        if (explicit.length) return explicit;
        const emails = visible.filter(item => String(item.type ?? "").toLowerCase() === "email");
        return visible.filter(field => /user|e-?mail|login|identifier|account/.test(fieldHints(field)) || (emails.length === 1 && field === emails[0]));
    }
    // <input> do documento; só desce aos shadow roots abertos quando pedido (varrer «*» é caro e só compensa se a luz não bastar).
    function collectInputs(root, includeShadow) {
        const found = [];
        function visit(scope, depth) {
            try { found.push(...scope.querySelectorAll("input")); } catch {}
            if (!includeShadow || depth >= 3) return;
            let all = [];
            try { all = [...scope.querySelectorAll("*")].slice(0, 5000); } catch { return; }
            for (const element of all) if (element.shadowRoot) visit(element.shadowRoot, depth + 1);
        }
        if (typeof root?.querySelectorAll === "function") visit(root, 0);
        else for (const form of root?.forms ?? []) { try { found.push(...[...form.querySelectorAll("input")].filter(field => field.form === form)); } catch {} }
        return [...new Set(found)].slice(0, 600);
    }
    function groupKey(field) {
        try { return field.form ?? field.getRootNode?.() ?? null; } catch { return null; }
    }
    function candidatesIn(inputs) {
        const groups = new Map();
        for (const field of inputs) {
            const key = groupKey(field);
            if (!groups.has(key)) groups.set(key, []);
            groups.get(key).push(field);
        }
        const full = [];
        const partial = [];
        for (const [form, fields] of groups) {
            if (form && typeof form.getClientRects === "function" && !isVisible(form)) continue;
            const passwords = fields.filter(isPassword);
            const usernames = usernameFields(fields);
            if (passwords.length === 1 && usernames.length === 1 && passwords[0] !== usernames[0]) {
                full.push({ step: "FULL", form, username: usernames[0], password: passwords[0] });
            } else if (passwords.length === 0 && usernames.length === 1) {
                partial.push({ step: "USERNAME", form, username: usernames[0], password: null });
            } else if (passwords.length === 1 && usernames.length === 0 && !tokens(passwords[0]).includes("new-password")) {
                partial.push({ step: "PASSWORD", form, username: null, password: passwords[0] });
            }
        }
        // Um formulário completo vence campos soltos (pesquisa, newsletter); sem ele, só uma etapa inequívoca serve.
        const pool = full.length ? full : partial;
        return pool.length === 1 ? pool[0] : null;
    }
    function findLoginFields(root) {
        return candidatesIn(collectInputs(root, false)) ?? candidatesIn(collectInputs(root, true));
    }
    function waitForLoginFields(root, timeoutMs = 2500) {
        const current = findLoginFields(root);
        if (current) return Promise.resolve(current);
        if (typeof MutationObserver !== "function") return Promise.resolve(null);
        return new Promise(resolve => {
            let settled = false;
            const observer = new MutationObserver(() => finish(findLoginFields(root)));
            const timer = setTimeout(() => finish(null), timeoutMs);
            function finish(fields) {
                if (settled) return;
                settled = true;
                observer.disconnect();
                clearTimeout(timer);
                resolve(fields);
            }
            observer.observe(root.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ["type", "disabled", "readonly", "name", "autocomplete"] });
        });
    }
    function safePage(value) {
        try { const url = new URL(value); return url.protocol === "https:" && !url.username && !url.password && !!url.hostname; }
        catch { return false; }
    }
    // Compatível com React/Vue/Angular: setter nativo do protótipo (contorna o valor controlado) e eventos que fazem bolha.
    function setField(field, value) {
        const setter = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(field), "value")?.set;
        try { field.focus?.({ preventScroll: true }); } catch {}
        if (setter) setter.call(field, value); else field.value = value;
        let inputEvent;
        try { inputEvent = typeof InputEvent === "function" ? new InputEvent("input", { bubbles: true, composed: true, inputType: "insertReplacementText" }) : null; } catch { inputEvent = null; }
        field.dispatchEvent(inputEvent ?? new Event("input", { bubbles: true }));
        field.dispatchEvent(new Event("change", { bubbles: true }));
    }

    // R7-B2: o worker volta a injetar este ficheiro em cada preenchimento. O isolated world é o mesmo, por isso o listener
    // anterior sai antes de entrar o novo: dois listeners respondiam em corrida (o segundo falhava a autorização e o
    // popup mostrava «falhou» com o campo já preenchido). A página não alcança este mundo isolado.
    const LISTENER_KEY = Symbol.for("pocketvault.autofill.listener");
    const onPrepareFill = (message, sender, sendResponse) => {
        if (sender?.id !== runtime.id || sender.url !== runtime.getURL("worker/index.js") || message?.type !== "PREPARE_FILL") return false;
        if (!Number.isSafeInteger(message.tabId) || typeof message.operationId !== "string" || !/^[0-9a-f-]{36}$/i.test(message.operationId)
            || !safePage(message.pageUrl) || message.pageUrl !== location.href || (message.documentId !== null && typeof message.documentId !== "string")) {
            sendResponse({ ok: false, reason: "INVALID_CONTEXT" });
            return false;
        }
        void (async () => {
            const fields = await waitForLoginFields(document);
            if (!fields || location.href !== message.pageUrl || location.protocol !== "https:" || window.top !== window) {
                sendResponse({ ok: false, reason: "NO_LOGIN_FORM" });
                return;
            }
            let response;
            // O worker só devolve o que a etapa precisa: na etapa do utilizador a password nem chega ao content script.
            try { response = await runtime.sendMessage({ type: "CONTENT_FILL_READY", operationId: message.operationId, step: fields.step }); }
            catch { sendResponse({ ok: false, reason: "AUTHORIZATION_FAILED" }); return; }
            const needsUsername = fields.step !== "PASSWORD";
            const needsPassword = fields.step !== "USERNAME";
            if (!response?.ok || response.operationId !== message.operationId || response.pageUrl !== message.pageUrl
                || location.href !== message.pageUrl || typeof response.username !== "string" || typeof response.password !== "string"
                || (needsUsername && response.username === "") || (needsPassword && response.password === "")) {
                sendResponse({ ok: false, reason: "AUTHORIZATION_FAILED" });
                return;
            }
            const username = needsUsername ? response.username : "";
            const password = needsPassword ? response.password : "";
            try {
                const current = findLoginFields(document);
                if (location.href !== message.pageUrl || window.top !== window || !current || current.step !== fields.step
                    || current.form !== fields.form || current.username !== fields.username || current.password !== fields.password
                    || (needsUsername && !isVisible(fields.username)) || (needsPassword && !isVisible(fields.password))) {
                    sendResponse({ ok: false, reason: "AUTHORIZATION_FAILED" });
                    return;
                }
                if (needsUsername) setField(fields.username, username);
                if (needsUsername && needsPassword) {
                    const afterUsername = findLoginFields(document);
                    if (!afterUsername || afterUsername.form !== fields.form || afterUsername.username !== fields.username
                        || afterUsername.password !== fields.password || !isVisible(fields.password)) {
                        sendResponse({ ok: false, reason: "AUTHORIZATION_FAILED" });
                        return;
                    }
                }
                if (needsPassword) setField(fields.password, password);
                sendResponse({ ok: true, reason: "FILLED", step: fields.step });
            } catch { sendResponse({ ok: false, reason: "FILL_FAILED" }); }
        })().catch(() => sendResponse({ ok: false, reason: "FILL_FAILED" }));
        return true;
    };
    try { if (globalThis[LISTENER_KEY]) runtime.onMessage.removeListener(globalThis[LISTENER_KEY]); } catch { /* contexto antigo já invalidado */ }
    globalThis[LISTENER_KEY] = onPrepareFill;
    runtime.onMessage.addListener(onPrepareFill);
})();
