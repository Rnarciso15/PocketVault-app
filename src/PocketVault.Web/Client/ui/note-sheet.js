// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// A «folha» do editor de notas do cofre Web: comportamento à volta do editor ao vivo (security/markdown-note-editor.js).
//
// O que faz (e só isto; o Markdown, a cifra e o armazenamento continuam onde estavam):
//  - guarda automaticamente 1,5 s depois de parar de escrever (createAutosaver, com temporizador injetável);
//  - mostra o estado de guardar («A guardar…», «Guardado» com visto desenhado durante 2,5 s, erro) na região viva existente;
//  - faz pulsar uma vez o botão da barra quando se usa o atalho (Ctrl+B, Ctrl+I, Ctrl+Shift+1 a 6, …);
//  - barra de formatação como role="toolbar" com setas, Home e End (um só botão na ordem do Tab);
//  - F11 liga o modo de foco; a folha sobe 16 px com fade ao abrir (220 ms).
// Todo o movimento é CSS (wwwroot/css/note-sheet.css, só com prefers-reduced-motion: no-preference); aqui só se põem atributos
// data-*, nunca estilos em linha (a CSP proíbe-os). Nada neste módulo lê, copia ou regista o texto da nota.
import { t } from "../i18n/i18n.js";
import { shortcutFor } from "../security/markdown-note-editor.js";
import { createSuccessMark } from "./success-mark.js";

export const AUTOSAVE_DELAY_MS = 1500;
export const SAVED_MARK_MS = 2500;
export const PULSE_MS = 260;
export const ENTER_MS = 320;

const TOOLBAR_ITEMS = "button, select";

/// Guarda depois de uma pausa. `save()` devolve uma promessa de booleano (true = guardado ou nada a guardar).
/// Nunca há dois `save` em simultâneo: um pedido durante uma gravação repete-se quando esta acaba.
export function createAutosaver({ save, delayMs = AUTOSAVE_DELAY_MS, setTimer = setTimeout, clearTimer = clearTimeout }) {
    let timer = null;
    let running = null;
    let again = false;
    const stop = () => { if (timer !== null) { clearTimer(timer); timer = null; } };
    function run() {
        stop();
        if (running) { again = true; return running; }
        running = Promise.resolve().then(save).catch(() => false).then(result => {
            running = null;
            if (again) { again = false; schedule(); }
            return result === true;
        });
        return running;
    }
    function schedule() {
        stop();
        timer = setTimer(() => { timer = null; void run(); }, delayMs);
    }
    return {
        schedule,
        cancel() { stop(); again = false; },
        isPending: () => timer !== null,
        isRunning: () => running !== null,
        /// Grava já (sair, mudar de nota, bloquear): espera por uma gravação em curso e repete se ainda houver alterações.
        async flush() {
            stop();
            if (running) await running;
            return run();
        },
        /// Termina quando não houver gravação em curso (não inicia nenhuma).
        settled: () => running ?? Promise.resolve(true)
    };
}

function prefersReducedMotion(win) {
    try { return Boolean(win?.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches); } catch { return false; }
}

/// Barra de formatação acessível: role="toolbar", um só item no Tab (roving tabindex), setas/Home/End entre itens ativos.
export function enhanceToolbar(toolbar) {
    toolbar.setAttribute("role", "toolbar");
    toolbar.setAttribute("aria-orientation", "horizontal");
    // O tabindex do contentor existia só para permitir rolar com o teclado; com roving tabindex os itens é que recebem o foco.
    toolbar.removeAttribute("tabindex");
    const items = () => [...toolbar.querySelectorAll(TOOLBAR_ITEMS)];
    const enabled = () => items().filter(item => !item.disabled && !item.hidden);
    let current = null;
    function sync(preferred = current) {
        const usable = enabled();
        const target = usable.includes(preferred) ? preferred : usable[0] ?? null;
        for (const item of items()) item.setAttribute("tabindex", item === target ? "0" : "-1");
        current = target;
    }
    function move(from, step) {
        const usable = enabled();
        if (usable.length === 0) return;
        const at = usable.indexOf(from);
        const next = step === "first" ? usable[0] : step === "last" ? usable.at(-1)
            : usable[(at + step + usable.length) % usable.length];
        sync(next);
        next.focus();
    }
    toolbar.addEventListener("keydown", event => {
        if (event.altKey || event.ctrlKey || event.metaKey) return;
        const from = event.target?.closest?.(TOOLBAR_ITEMS) ?? event.target;
        const key = event.key;
        if (key === "ArrowRight" || key === "ArrowDown" && from?.tagName !== "SELECT") { event.preventDefault(); move(from, 1); }
        else if (key === "ArrowLeft" || key === "ArrowUp" && from?.tagName !== "SELECT") { event.preventDefault(); move(from, -1); }
        else if (key === "Home") { event.preventDefault(); move(from, "first"); }
        else if (key === "End") { event.preventDefault(); move(from, "last"); }
    });
    toolbar.addEventListener("focusin", event => {
        const item = event.target?.closest?.(TOOLBAR_ITEMS);
        if (item && !item.disabled) sync(item);
    });
    const Observer = toolbar.ownerDocument?.defaultView?.MutationObserver;
    // Modos que desativam botões (Markdown cru) não podem deixar a barra sem item alcançável com o Tab.
    const observer = Observer ? new Observer(() => sync()) : null;
    observer?.observe(toolbar, { attributes: true, attributeFilter: ["disabled", "hidden"], subtree: true });
    sync();
    return { sync, dispose: () => observer?.disconnect() };
}

/// Botão (ou lista) da barra que corresponde a um atalho, ou null.
export function pulseTargetFor(toolbar, shortcut) {
    if (!shortcut) return null;
    if (shortcut.command === "heading") return toolbar.querySelector("[data-vault-note-heading]");
    return toolbar.querySelector(`[data-markdown-command="${shortcut.command}"]`);
}

export function createNoteSheet({
    doc, screen, toolbar, statusElement, editor,
    onSavedExpired = () => {}, setTimer = setTimeout, clearTimer = clearTimeout, reducedMotion = null
}) {
    const win = doc.defaultView ?? null;
    const reduced = () => (reducedMotion ? reducedMotion() : prefersReducedMotion(win));
    const toolbarNav = enhanceToolbar(toolbar);
    let savedTimer = null;
    let enterTimer = null;
    const pulses = new Map();

    const setState = value => { if (value) screen.setAttribute("data-save-state", value); else screen.removeAttribute("data-save-state"); };
    const stopSaved = () => { if (savedTimer !== null) { clearTimer(savedTimer); savedTimer = null; } };

    // --- Estado de guardar --------------------------------------------------------------------------------------------------
    function showSaving() {
        stopSaved();
        setState("saving");
        statusElement.textContent = t("A guardar…");
    }

    function showSaved() {
        stopSaved();
        setState("saved");
        statusElement.textContent = "";
        // O visto é decorativo (aria-hidden); o texto ao lado é o que a região viva anuncia.
        const mark = createSuccessMark(doc);
        if (mark) statusElement.append(mark);
        statusElement.append(doc.createTextNode(t("Guardado")));
        savedTimer = setTimer(() => { savedTimer = null; setState(null); onSavedExpired(); }, SAVED_MARK_MS);
    }

    function showError() {
        stopSaved();
        setState("error");
    }

    function clearState() { stopSaved(); setState(null); }

    // --- Abrir: a folha sobe 16 px com fade (só CSS; sem movimento reduzido nem sequer se marca) ---------------------------
    function opened() {
        if (enterTimer !== null) { clearTimer(enterTimer); enterTimer = null; }
        clearState();
        toolbarNav.sync();
        if (reduced()) { screen.removeAttribute("data-sheet"); return; }
        screen.setAttribute("data-sheet", "entering");
        enterTimer = setTimer(() => { enterTimer = null; screen.removeAttribute("data-sheet"); }, ENTER_MS);
    }

    // --- Atalhos: pulso no botão e F11 -----------------------------------------------------------------------------------------
    function pulse(target) {
        if (!target || target.disabled || reduced() || pulses.has(target)) return;
        target.setAttribute("data-pulse", "");
        pulses.set(target, setTimer(() => { pulses.delete(target); target.removeAttribute("data-pulse"); }, PULSE_MS));
    }

    function onKeydown(event) {
        if (event.key === "F11" && !event.ctrlKey && !event.altKey && !event.metaKey && !event.shiftKey) {
            event.preventDefault();
            editor.command("focus-mode");
            return;
        }
        // Só observa: o editor continua a tratar (e a consumir) o atalho; este ouvinte corre antes, na captura.
        pulse(pulseTargetFor(toolbar, shortcutFor(event)));
    }
    screen.addEventListener("keydown", onKeydown, true);

    return {
        opened, showSaving, showSaved, showError, clearState,
        syncToolbar: () => toolbarNav.sync(),
        dispose() {
            stopSaved();
            if (enterTimer !== null) { clearTimer(enterTimer); enterTimer = null; }
            for (const [target, handle] of pulses) { clearTimer(handle); target.removeAttribute("data-pulse"); }
            pulses.clear();
            toolbarNav.dispose();
            screen.removeEventListener("keydown", onKeydown, true);
            setState(null);
            screen.removeAttribute("data-sheet");
        }
    };
}
