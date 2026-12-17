// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// O movimento só recebe elementos; nunca lê os seus campos ou conteúdo.
// Durações, curvas e escala vêm todas dos tokens --motion-* (0 ms em movimento reduzido), lidos da raiz.
const LIFT = 4;
const GRACE = 100; // folga, em milissegundos, antes de dar a saída por terminada sem o `finish`
function readToken(name) {
    return getComputedStyle(document.documentElement).getPropertyValue(name).trim();
}
function readDuration(name) {
    const milliseconds = Number.parseFloat(readToken(name));
    return Number.isFinite(milliseconds) && milliseconds > 0 ? milliseconds / 1000 : 0;
}

export function createMotion(dependencies = {}) {
    const duration = dependencies.readDuration ?? readDuration;
    const token = dependencies.readToken ?? readToken;
    const owned = new WeakMap();
    const timeout = dependencies.setTimeout ?? ((callback, milliseconds) => setTimeout(callback, milliseconds));
    const clearTimer = dependencies.clearTimeout ?? (handle => clearTimeout(handle));
    // O escurecimento por trás de um <dialog> modal acompanha a entrada e a saída, para não aparecer nem sumir de repente.
    function fadeBackdrop(element, timing, from, to) {
        if (typeof element.showModal !== "function") return null;
        try {
            return element.animate([{ opacity: from }, { opacity: to }], { ...timing, pseudoElement: "::backdrop" });
        } catch {
            return null;
        }
    }
    function play(element, seconds, keyframes, easing, options = {}) {
        if (!element || typeof element.animate !== "function") return null;
        owned.get(element)?.cancel();
        if (seconds <= 0) return null;
        const timing = { duration: seconds * 1000, easing: token(easing) || "linear", fill: options.fill ?? "none" };
        const animation = element.animate(keyframes, timing);
        const backdrop = options.backdrop ? fadeBackdrop(element, timing, options.backdrop[0], options.backdrop[1]) : null;
        const stop = () => { animation.cancel(); backdrop?.cancel(); };
        owned.set(element, { cancel: stop });
        let settled = false, timer = null;
        // O fim corre antes de a animação sair: o estado final já está no DOM quando o estilo volta ao normal.
        const settle = () => {
            if (settled) return;
            settled = true;
            clearTimer(timer);
            options.finished?.();
            stop();
        };
        animation.onfinish = settle;
        animation.oncancel = () => {
            settled = true;
            clearTimer(timer);
            if (owned.get(element)?.cancel === stop) owned.delete(element);
            backdrop?.cancel();
        };
        // Num separador sem desenho o `finish` não chega: a saída não pode deixar a gaveta ou o diálogo abertos.
        if (options.finished) timer = timeout(settle, timing.duration + GRACE);
        return animation;
    }
    function arrive(element, seconds) {
        play(element, seconds, [
            { opacity: 0, translate: `0 ${LIFT}px` },
            { opacity: 1, translate: "0 0" }
        ], "--motion-ease-enter");
    }
    // A saída chama `done` quando acaba (ou já, sem animação). Uma saída interrompida por outra animação não o chama.
    function leave(element, done) {
        const animation = play(element, duration("--motion-layer-out"), [
            { opacity: 1, translate: "0 0" },
            { opacity: 0, translate: `0 ${LIFT}px` }
        ], "--motion-ease-exit", { fill: "forwards", finished: done, backdrop: [1, 0] });
        if (!animation) done?.();
    }
    function dialog(element) {
        const scale = Number.parseFloat(token("--motion-scale-dialog"));
        play(element, duration("--motion-layer-in"), [
            { opacity: 0, scale: Number.isFinite(scale) && scale > 0 ? scale : 1 },
            { opacity: 1, scale: 1 }
        ], "--motion-ease-enter", { backdrop: [0, 1] });
    }
    return Object.freeze({
        enter: element => arrive(element, duration("--motion-enter")),
        layer: element => arrive(element, duration("--motion-layer-in")),
        leave,
        dialog
    });
}
