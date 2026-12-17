// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createOffscreenVaultSession } from "./vault-session.js";
import { createOffscreenMessageListener, createOffscreenMessageRouter } from "./message-router.js";
import { createOffscreenSessionHandlers } from "./handlers.js";
import { createAutofillVaultOperations } from "./autofill-operations.js";

const api = globalThis.chrome;
let session;
let generation = 0;
if (api?.runtime) {
    session = createOffscreenVaultSession({ runtime: api.runtime, onIdleExpired: expiredGeneration => {
        void api.runtime.sendMessage({ protocolVersion: 1, requestId: `idle_${crypto.randomUUID()}`, type: "SESSION_IDLE_EXPIRED", generation: expiredGeneration });
    } });
    const autofill = createAutofillVaultOperations({ session, getGeneration: () => generation, copyToClipboard: copyPasswordToClipboard });
    const handlers = createOffscreenSessionHandlers({ session, setGeneration: value => { generation = value; }, autofill });
    const route = createOffscreenMessageRouter({ runtime: api.runtime, handlers, getGeneration: () => generation, invalidateGeneration: next => { generation = next; } });
    api.runtime.onMessage.addListener(createOffscreenMessageListener({ runtime: api.runtime, route }));
}

function copyPasswordToClipboard(password) {
    if (typeof password !== "string" || password.length < 1 || !globalThis.document?.body) return false;
    const field = document.createElement("textarea");
    field.value = password;
    field.setAttribute("readonly", "");
    field.style.position = "fixed";
    field.style.top = "0";
    field.style.left = "-10000px";
    document.body.append(field);
    try {
        field.select();
        return document.execCommand("copy") === true;
    } catch { return false; }
    finally {
        field.value = "";
        field.remove();
    }
}
