// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createBrowserVaultSession as createSession } from "@pocketvault/browser-core/sessions/browser-vault-session";
import { unlockVaultInBrowser } from "./browser-unlock.js";

export { BrowserVaultSessionError } from "@pocketvault/browser-core/sessions/browser-vault-session";

// Só o adaptador Web conhece o ciclo de vida da página; o core mantém chaves e gerações.
export function createBrowserVaultSession(options = {}) {
    const lifecycleDocument = options.document ??
        (typeof document === "undefined" ? null : document);
    const lifecycleWindow = options.window ??
        (typeof window === "undefined" ? null : window);
    const session = createSession({ ...options, unlock: options.unlock ?? unlockVaultInBrowser });

    function onVisibilityChange() {
        if (lifecycleDocument?.visibilityState === "hidden") { session.lock(); }
    }
    function onPageHide() {
        // Best-effort: os handlers de página não garantem apagamento físico.
        session.lock();
    }
    lifecycleDocument?.addEventListener?.("visibilitychange", onVisibilityChange);
    lifecycleDocument?.addEventListener?.("keydown", session.recordActivity);
    lifecycleDocument?.addEventListener?.("pointerdown", session.recordActivity);
    lifecycleDocument?.addEventListener?.("touchstart", session.recordActivity);
    lifecycleWindow?.addEventListener?.("pagehide", onPageHide);

    // Preserva os getters sem os avaliar durante a composição do adaptador.
    const descriptors = Object.getOwnPropertyDescriptors(session);
    descriptors.dispose = { enumerable: true, value() {
        session.dispose();
        lifecycleDocument?.removeEventListener?.("visibilitychange", onVisibilityChange);
        lifecycleDocument?.removeEventListener?.("keydown", session.recordActivity);
        lifecycleDocument?.removeEventListener?.("pointerdown", session.recordActivity);
        lifecycleDocument?.removeEventListener?.("touchstart", session.recordActivity);
        lifecycleWindow?.removeEventListener?.("pagehide", onPageHide);
    } };
    return Object.freeze(Object.defineProperties({}, descriptors));
}
