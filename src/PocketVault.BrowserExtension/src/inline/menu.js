// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { generatePassword } from "../popup/password-generator.js";
import { localizeDocument } from "../i18n/i18n.js";
import { isAllowedParentOrigin } from "../save-prompt/bar-model.js";
import { startInlineMenu } from "./menu-controller.js";
import { MENU_MESSAGE_TYPE, parseKind } from "./menu-model.js";

// Arranque do menu. Só corre embutido num frame de topo HTTPS (ou loopback de ensaio): aberto como separador
// próprio, ou sem origem do pai verificável, não pede nada ao worker. `ancestorOrigins` tem de ter um só elemento.
const ancestors = globalThis.location?.ancestorOrigins;
const parentOrigin = ancestors?.length === 1 ? ancestors[0] : undefined;
const kind = parseKind(globalThis.location?.hash);

localizeDocument(document);

if (window.top !== window && isAllowedParentOrigin(parentOrigin) && kind) {
    // Um iframe embutido pela própria página (o recurso é acessível) nunca recebe o nonce que o content script entrega
    // por postMessage: sem ele não pede nada ao worker nem envia nada à página.
    const onInit = event => {
        const data = event.data;
        if (event.source !== window.parent || event.origin !== parentOrigin || !data || typeof data !== "object" || data.type !== MENU_MESSAGE_TYPE
            || data.action !== "init" || typeof data.nonce !== "string" || data.nonce.length < 16 || data.nonce.length > 64) return;
        window.removeEventListener("message", onInit);
        void startInlineMenu({
            document, runtime: chrome.runtime, parent: window.parent, parentOrigin, kind, nonce: data.nonce,
            IntersectionObserverType: globalThis.IntersectionObserver, generatePassword
        });
    };
    window.addEventListener("message", onInit);
}
