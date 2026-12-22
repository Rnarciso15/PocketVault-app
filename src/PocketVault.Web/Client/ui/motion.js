// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// O movimento só recebe elementos; nunca lê os seus campos ou conteúdo.
// Durações, curvas e escala vêm todas dos tokens --motion-* (0 ms em movimento reduzido), lidos da raiz.
const LIFT = 4;
const SHEET = 24; // deslocamento da gaveta e dos diálogos, em píxeis
const LATERAL = 16; // deslocamento da lista ao mudar de vista, em píxeis
const ROW = 6; // deslocamento de cada item da cascata, em píxeis
export const CASCADE_LIMIT = 10; // nunca se animam mais itens do que isto, por maior que seja a lista
const NARROW = "(max-width: 720px), (max-width: 1100px) and (max-height: 480px) and (orientation: landscape)"; // a mesma consulta do CSS: a gaveta ocupa o ecrã
const POP = 1.3; // escala máxima do salto da estrela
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
    // Ecrã estreito: a gaveta de entrada ocupa o ecrã todo e sobe de baixo como uma folha, em vez de deslizar da direita.
    const narrow = dependencies.isNarrow ?? (() => typeof matchMedia === "function" && matchMedia(NARROW).matches);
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
    // A gaveta de detalhe entra pela direita e sai para a direita.
    function drawer(element) {
        play(element, duration("--motion-layer-in"), [
            { opacity: 0, translate: narrow() ? `0 ${SHEET}px` : `${SHEET}px 0` },
            { opacity: 1, translate: "0 0" }
        ], "--motion-ease-slide");
    }
    // Mudar de vista: a lista desliza para o lado do destino na ordem das vistas (direction: 1 = para a frente, -1 = para trás).
    function slide(element, direction) {
        const side = direction < 0 ? -LATERAL : LATERAL;
        play(element, duration("--motion-layer-in"), [
            { opacity: 0, translate: `${side}px 0` },
            { opacity: 1, translate: "0 0" }
        ], "--motion-ease-slide");
    }
    // Cascata curta: só os primeiros CASCADE_LIMIT itens, um atraso fixo entre eles; devolve quantos animou.
    function cascade(items) {
        const step = duration("--motion-stagger") * 1000;
        const length = duration("--motion-enter") * 1000;
        if (step <= 0 || length <= 0) return 0;
        const easing = token("--motion-ease-slide") || "linear";
        let animated = 0;
        for (const item of items) {
            if (animated >= CASCADE_LIMIT) break;
            if (typeof item?.animate !== "function") continue;
            item.animate([
                { opacity: 0, translate: `0 ${ROW}px` },
                { opacity: 1, translate: "0 0" }
            ], { duration: length, delay: animated * step, easing, fill: "backwards" });
            animated++;
        }
        return animated;
    }
    // O item apagado encolhe e sai: altura, opacidade e margem a zero; a lista é redesenhada logo a seguir.
    function shrink(element) {
        const seconds = duration("--motion-layer-out");
        if (!element || typeof element.animate !== "function" || seconds <= 0) return;
        const height = element.offsetHeight;
        if (!(height > 0)) return;
        element.animate([
            { opacity: 1, height: `${height}px`, overflow: "hidden" },
            { opacity: 0, height: "0px", overflow: "hidden" }
        ], { duration: seconds * 1000, easing: token("--motion-ease-exit") || "linear", fill: "forwards" });
    }
    // A saída chama `done` quando acaba (ou já, sem animação). Uma saída interrompida por outra animação não o chama.
    // edge "end": a gaveta sai para a direita (120 ms); por omissão (diálogos) desce, um pouco mais devagar.
    function leave(element, done, edge = "down") {
        const toEnd = edge === "end" && !narrow();
        const away = toEnd ? `${SHEET}px 0` : `0 ${SHEET}px`;
        const animation = play(element, duration(toEnd ? "--motion-layer-out" : "--motion-sheet-out"), [
            { opacity: 1, translate: "0 0" },
            { opacity: 0, translate: away }
        ], "--motion-ease-exit", { fill: "forwards", finished: done, backdrop: [1, 0] });
        if (!animation) done?.();
    }
    // Os itens que acabam de entrar na lista filtrada aparecem com um fade curto (100 ms); os que saem não encolhem.
    // Só opacidade, sem atraso entre itens: nunca é uma cascata por tecla. Devolve quantos animou.
    function fadeIn(items) {
        const length = duration("--motion-search-fade") * 1000;
        if (length <= 0) return 0;
        let animated = 0;
        for (const item of items) {
            if (animated >= CASCADE_LIMIT * 5) break;
            if (typeof item?.animate !== "function") continue;
            item.animate([{ opacity: 0 }, { opacity: 1 }], { duration: length, easing: token("--motion-ease-enter") || "linear" });
            animated++;
        }
        return animated;
    }
    // Pequeno salto com mola (a estrela ao ficar favorita); o preenchimento continua a ser o estado visual existente.
    function pop(element) {
        const seconds = duration("--motion-pop");
        if (!element || typeof element.animate !== "function" || seconds <= 0) return null;
        return element.animate([
            { scale: 1 },
            { scale: POP, offset: 0.45 },
            { scale: 1 }
        ], { duration: seconds * 1000, easing: token("--motion-ease-spring") || "linear" });
    }
    // Fade cruzado: `next` aparece enquanto o `previous` (um fantasma visual, aria-hidden) se desvanece e é removido.
    function crossfade(next, previous) {
        const seconds = duration("--motion-crossfade");
        const finish = () => previous?.remove?.();
        if (seconds <= 0 || typeof next?.animate !== "function") { finish(); return false; }
        const timing = { duration: seconds * 1000, easing: token("--motion-ease-slide") || "linear" };
        next.animate([{ opacity: 0 }, { opacity: 1 }], timing);
        if (typeof previous?.animate !== "function") { finish(); return true; }
        const out = previous.animate([{ opacity: 1 }, { opacity: 0 }], { ...timing, fill: "forwards" });
        out.onfinish = finish;
        out.oncancel = finish;
        return true;
    }
    function dialog(element) {
        // O diálogo sobe de baixo (como as folhas do Desktop) e o escurecimento aparece com ele.
        play(element, duration("--motion-layer-in"), [
            { opacity: 0, translate: `0 ${SHEET}px` },
            { opacity: 1, translate: "0 0" }
        ], "--motion-ease-slide", { backdrop: [0, 1] });
    }
    return Object.freeze({
        enter: element => arrive(element, duration("--motion-enter")),
        layer: element => arrive(element, duration("--motion-layer-in")),
        drawer,
        // Quanto espera o avanço de um passo para o visto se desenhar (0 ms com movimento reduzido).
        settle: () => duration("--motion-check") * 1000,
        slide,
        cascade,
        shrink,
        fadeIn,
        pop,
        crossfade,
        leave,
        dialog
    });
}
