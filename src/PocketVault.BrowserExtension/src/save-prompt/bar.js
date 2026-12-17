// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { startSavePromptBar } from "./bar-controller.js";
import { localizeDocument } from "../i18n/i18n.js";
import { isAllowedParentOrigin } from "./bar-model.js";

// Arranque da barra. Só corre embutida num frame de uma página HTTPS (ou loopback de ensaio): aberta
// como separador próprio, ou sem origem do pai verificável, não pede nada ao worker.
// `ancestorOrigins` tem de ter exatamente um elemento: o pai é o frame de topo (sem aninhamento).
const ancestors = globalThis.location?.ancestorOrigins;
const parentOrigin = ancestors?.length === 1 ? ancestors[0] : undefined;

localizeDocument(document);

// O nonce chega por postMessage do frame de topo (content script) depois do carregamento; sem ele não há pedido.
function waitForNonce(expectedOrigin) {
    return new Promise(resolve => {
        const timer = setTimeout(() => resolve(null), 5000);
        window.addEventListener("message", function listener(event) {
            if (event.source !== window.parent || event.origin !== expectedOrigin) return;
            const data = event.data;
            if (!data || typeof data !== "object" || data.type !== "pocketvault-save-prompt-nonce" || typeof data.nonce !== "string" || !/^[0-9a-f]{32}$/.test(data.nonce)) return;
            window.removeEventListener("message", listener);
            clearTimeout(timer);
            resolve(data.nonce);
        });
    });
}

if (window.top !== window && isAllowedParentOrigin(parentOrigin)) {
    void startSavePromptBar({
        document,
        runtime: chrome.runtime,
        parent: window.parent,
        parentOrigin,
        getNonce: () => waitForNonce(parentOrigin),
        IntersectionObserverType: globalThis.IntersectionObserver
    });
}