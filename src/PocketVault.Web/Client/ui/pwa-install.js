// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Instalação da app (PWA). Onde o browser a oferece (Chrome, Edge, Android) guarda o evento beforeinstallprompt e deixa o
// utilizador pedi-la por um botão; no Safari do iPhone/iPad, que não tem esse evento, mostra as instruções
// «Partilhar → Adicionar ao ecrã principal». Nada é guardado: só mostra ou esconde elementos.
import { t, tf } from "../i18n/i18n.js";
export function isStandalone(win = globalThis) {
    return win.matchMedia?.("(display-mode: standalone)")?.matches === true || win.navigator?.standalone === true;
}

export function isIosSafari(win = globalThis) {
    const nav = win.navigator ?? {};
    const ua = nav.userAgent ?? "";
    const ios = /iPhone|iPad|iPod/.test(ua) || (nav.platform === "MacIntel" && (nav.maxTouchPoints ?? 0) > 1);
    const safari = /Safari/.test(ua) && !/CriOS|FxiOS|EdgiOS|OPiOS/.test(ua);
    return ios && safari;
}

export const IOS_INSTRUCTIONS = t("No Safari, toca em Partilhar e escolhe «Adicionar ao ecrã principal».");

export function setupInstall({ win = globalThis, doc = win.document, buttons = [...(doc?.querySelectorAll?.("[data-pwa-install]") ?? [])], hint = doc?.querySelector?.("[data-pwa-hint]") ?? null } = {}) {
    let deferred = null;
    const show = on => { for (const button of buttons) button.hidden = !on; };
    const say = text => { if (hint) { hint.textContent = text; hint.hidden = text === ""; } };
    if (isStandalone(win)) { show(false); return { state: "installed" }; }

    const ios = isIosSafari(win);
    if (ios) show(true);

    win.addEventListener?.("beforeinstallprompt", event => {
        event.preventDefault();
        deferred = event;
        show(true);
    });
    win.addEventListener?.("appinstalled", () => { deferred = null; show(false); say(""); });

    for (const button of buttons) {
        button.addEventListener("click", async () => {
            if (deferred) {
                const prompt = deferred;
                deferred = null;
                show(ios);
                await prompt.prompt();
                try { await prompt.userChoice; } catch { /* sem escolha: nada a fazer */ }
                return;
            }
            if (ios) say(IOS_INSTRUCTIONS);
        });
    }
    return { state: ios ? "ios" : "waiting" };
}
