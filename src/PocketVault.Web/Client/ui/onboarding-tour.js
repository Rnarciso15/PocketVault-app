// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Tutorial inicial da Web (ADR-0084, adenda T1 a T4): seis passos, um ecrã cada, «Saltar o tutorial» sempre visível,
// mostrado uma vez após o primeiro desbloqueio neste browser e reabrível. Os títulos e os textos vêm do ficheiro
// partilhado `design-system/onboarding/guide.pt-PT.json`, o mesmo que o Desktop incorpora: só as notas e as ações
// mudam com o modo (cofre local, demonstração, conta) e com a capacidade de cada cliente.
//
// Sem estilos inline, sem imagens e sem dados do cofre (CSP intacta). O armazenamento chega por injeção, vindo do
// ponto de entrada, porque o módulo da página nunca lhe toca. O estado «concluído/saltado» e a escolha dos logos são
// conveniências locais do browser: se o armazenamento recusar, o assistente nunca bloqueia o uso e o passo explica-o.
import guidePt from "../../../../design-system/onboarding/guide.pt-PT.json" with { type: "json" };
import guideEn from "../../../../design-system/onboarding/guide.en.json" with { type: "json" };
import { isEnglish } from "../i18n/i18n.js";

// O guia partilhado tem uma versão por idioma; a Web escolhe a do idioma da interface ao carregar.
const guide = isEnglish() ? guideEn : guidePt;

export const ONBOARDING_STORAGE_KEY = "pocketvault.onboarding.v1";
/** «on» quando o utilizador ligou os logos dos sites; ausente ou «off» = desligado (omissão). */
export const SITE_LOGOS_STORAGE_KEY = "pocketvault.siteicons.v1";

export const ONBOARDING_GUIDE = guide;
export const ONBOARDING_STEP_IDS = Object.freeze(guide.steps.map(item => item.id));

const WEB_MODES = new Set(guide.surfaces.web);
const ACCOUNT_MODES = new Set(["account"]);
const ACCOUNT_LINK = "/account#account-recovery-title";
const GUIDE_LINK = "/guide/";

/** O que cada passo permite na Web neste modo: informar, abrir uma ligação, guardar a escolha ou resumir. */
function webCapability(id, mode) {
    switch (id) {
        case "account": return ACCOUNT_MODES.has(mode) ? { kind: "link", href: ACCOUNT_LINK } : { kind: "info" };
        case "backup":
        case "extension": return mode === "demo" ? { kind: "info" } : { kind: "link", href: GUIDE_LINK };
        case "logos": return mode === "demo" ? { kind: "info" } : { kind: "choice" };
        case "summary": return { kind: "summary" };
        default: return { kind: "info" };
    }
}

/** Passos da Web para um modo: mesmos ids, títulos e textos em todos; a nota, o tipo e a ação adaptam-se. */
export function onboardingStepsFor(mode) {
    const effective = WEB_MODES.has(mode) ? mode : "account";
    return guide.steps.map(item => {
        const capability = webCapability(item.id, effective);
        return Object.freeze({
            id: item.id, title: item.title, body: item.body, foot: item.foot ?? "",
            note: item.notes.web[effective] ?? "", kind: capability.kind, href: capability.href ?? null,
            label: item.actions.web ?? "", offLabel: item.actionsOff?.web ?? ""
        });
    });
}

/** Lê a definição dos logos: desligada por omissão e quando o armazenamento não responde. */
export function readSiteLogosEnabled(storage) {
    try { return storage?.getItem(SITE_LOGOS_STORAGE_KEY) === "on"; } catch { return false; }
}

function writeSiteLogos(storage, enabled) {
    if (!storage) return false;
    try { storage.setItem(SITE_LOGOS_STORAGE_KEY, enabled ? "on" : "off"); return readSiteLogosEnabled(storage) === enabled; }
    catch { return false; }
}

function readOutcome(storage) {
    try { const value = storage?.getItem(ONBOARDING_STORAGE_KEY); return value === "completed" || value === "skipped" ? value : null; }
    catch { return null; }
}

function writeOutcome(storage, outcome) {
    try { storage?.setItem(ONBOARDING_STORAGE_KEY, outcome); } catch { /* conveniência local: nunca impede o uso */ }
}

const format = (template, values) => template.replace(/\{(\w+)\}/g, (_, key) => String(values[key] ?? ""));

/**
 * @param {Document} doc
 * @param {{ storage?: Storage | null, mode?: string | (() => string) }} [options]
 * O modo é lido ao abrir, para refletir o plano já conhecido da conta. `fallbackFocus` devolve os elementos (por ordem) que podem receber o
 * foco ao fechar quando o que estava focado ao abrir já não o pode receber (o tutorial abre sozinho depois do
 * desbloqueio, quando o campo da password acabou de se esconder): sem ele o foco cairia no `body`.
 */
export function createOnboardingTour(doc, { storage = null, mode = "account", fallbackFocus = null } = {}) {
    const ui = guide.ui;
    let active = null;

    function close(outcome, restoreFocus = true) {
        const current = active;
        if (!current) return;
        active = null;
        if (outcome) writeOutcome(storage, outcome);
        current.dialog.close();
        current.dialog.remove();
        if (restoreFocus) restoreFocusAfterClose(current.previous);
    }

    // O elemento que abriu o tutorial, se ainda o aceitar; senão o alternativo (o botão «Primeiros passos»).
    function restoreFocusAfterClose(previous) {
        const usable = previous?.isConnected && previous !== doc.body && previous !== doc.documentElement;
        if (usable) {
            previous.focus();
            if (doc.activeElement === previous || !fallbackFocus) return;
        }
        // Os candidatos podem estar escondidos por CSS (menu móvel fechado, barra lateral): vale o primeiro que aceitar o foco.
        const candidates = typeof fallbackFocus === "function" ? [fallbackFocus()].flat() : [];
        for (const target of candidates) {
            if (!target?.isConnected) continue;
            target.focus();
            if (doc.activeElement === target) return;
        }
    }

    const button = (label, extra = {}) => {
        const node = doc.createElement("button");
        node.type = extra.type ?? "button"; node.className = extra.primary ? "pv-button pv-button--primary" : "pv-button";
        node.textContent = label;
        return node;
    };

    function open() {
        if (active) return;
        const previous = doc.activeElement;
        const steps = onboardingStepsFor(typeof mode === "function" ? mode() : mode);
        const dialog = doc.createElement("dialog");
        dialog.className = "pv-vault-dialog pv-onboarding";
        dialog.setAttribute("aria-labelledby", "pv-onboarding-title");
        dialog.setAttribute("aria-describedby", "pv-onboarding-body");
        const form = doc.createElement("form");
        form.method = "dialog";
        const counter = doc.createElement("p");
        counter.className = "pv-onboarding__counter";
        counter.setAttribute("aria-live", "polite");
        counter.setAttribute("data-onboarding-progress", "");
        const title = doc.createElement("h2");
        title.id = "pv-onboarding-title";
        title.tabIndex = -1;
        title.setAttribute("tabindex", "-1");
        const body = doc.createElement("p");
        body.id = "pv-onboarding-body";
        const foot = doc.createElement("p");
        foot.className = "pv-onboarding__foot";
        const note = doc.createElement("p");
        note.className = "pv-onboarding__note";
        const state = doc.createElement("p");
        state.className = "pv-onboarding__state";
        const summary = doc.createElement("ul");
        summary.className = "pv-onboarding__summary";
        const status = doc.createElement("p");
        status.className = "pv-onboarding__status";
        status.setAttribute("role", "status");
        status.setAttribute("data-onboarding-status", "");

        const skip = button(ui.skip); skip.setAttribute("data-onboarding-skip", "");
        const previousButton = button(ui.previous); previousButton.setAttribute("data-onboarding-previous", "");
        const notNow = button(ui.notNow); notNow.setAttribute("data-onboarding-not-now", "");
        const primaryButton = button("", { type: "submit", primary: true }); primaryButton.setAttribute("data-onboarding-primary", "");
        const primaryLink = doc.createElement("a");
        primaryLink.className = "pv-button pv-button--primary";
        primaryLink.setAttribute("target", "_blank"); primaryLink.setAttribute("rel", "noopener noreferrer");
        primaryLink.setAttribute("data-onboarding-primary", "");
        const actions = doc.createElement("div");
        actions.className = "pv-vault-dialog__actions";
        // Altura estável entre passos: título, texto, nota e resumo vivem num bloco com altura mínima (CSS).
        const content = doc.createElement("div");
        content.className = "pv-onboarding__content";
        content.append(title, body, foot, state, note, summary, status);
        form.append(counter, content, actions);
        dialog.append(form);

        let index = 0;
        const logosOn = () => readSiteLogosEnabled(storage);
        const summaryLines = () => [
            [ui.summaryLabels.autoLock, ui.values.webAutoLock],
            [ui.summaryLabels.clipboard, ui.values.webClipboard],
            [ui.summaryLabels.siteLogos, logosOn() ? ui.values.on : ui.values.off]
        ];
        const render = (moveFocus = true) => {
            const step = steps[index];
            const last = index === steps.length - 1;
            counter.textContent = format(ui.progress, { n: index + 1, total: steps.length });
            title.textContent = step.title;
            body.textContent = step.body;
            foot.textContent = step.foot; foot.hidden = step.foot === "";
            note.textContent = step.note; note.hidden = step.note === "";
            status.textContent = "";
            const choice = step.kind === "choice";
            state.textContent = choice ? format(ui.values.currently, { value: logosOn() ? ui.values.on : ui.values.off }) : "";
            state.hidden = !choice;
            summary.replaceChildren(...(step.kind === "summary" ? summaryLines().map(([label, value]) => {
                const item = doc.createElement("li");
                item.textContent = `${label}: ${value}`;
                return item;
            }) : []));
            summary.hidden = step.kind !== "summary";
            previousButton.disabled = index === 0;
            let primary;
            if (step.kind === "link") {
                primaryLink.textContent = step.label; primaryLink.setAttribute("href", step.href); primary = primaryLink;
            } else {
                primaryButton.textContent = step.kind === "choice" ? (logosOn() ? step.offLabel : step.label) : last ? ui.finish : ui.next;
                primary = primaryButton;
            }
            // «Saltar» vem primeiro: é o primeiro foco a seguir ao título e está sempre no mesmo sítio.
            actions.replaceChildren(skip, previousButton, ...(step.kind === "link" || step.kind === "choice" ? [notNow] : []), primary);
            if (moveFocus) title.focus();
        };
        const advance = () => { if (index < steps.length - 1) { index += 1; render(); } };
        const applyChoice = () => {
            const wanted = !logosOn();
            if (writeSiteLogos(storage, wanted)) advance();
            else status.textContent = ui.saveFailed;
        };
        form.addEventListener("submit", event => {
            event.preventDefault();
            const step = steps[index];
            if (step.kind === "summary") close("completed");
            else if (step.kind === "choice") applyChoice();
            else if (step.kind !== "link") advance();
        });
        previousButton.addEventListener("click", () => { if (index > 0) { index -= 1; render(); } });
        notNow.addEventListener("click", advance);
        // A ligação abre noutro separador e o assistente avança. Adia-se um ciclo para a navegação não perder o elemento.
        primaryLink.addEventListener("click", () => {
            const view = doc.defaultView;
            if (view?.setTimeout) view.setTimeout(advance, 0); else advance();
        });
        skip.addEventListener("click", () => close("skipped"));
        // Esc (cancel nativo) e o fecho por outros meios contam como «Saltar», para não reaparecer a cada desbloqueio.
        dialog.addEventListener("cancel", event => { event.preventDefault(); close("skipped"); });
        dialog.addEventListener("keydown", event => event.stopPropagation());
        active = { dialog, previous };
        doc.body.append(dialog);
        dialog.showModal();
        render();
    }

    return {
        /** Mostra o tutorial só se este browser ainda não o concluiu nem saltou. */
        maybeShow() {
            if (!storage || readOutcome(storage) !== null) return false;
            open();
            return true;
        },
        /** Reabre-o a pedido (não depende do estado guardado). */
        open,
        /** O bloqueio fecha-o sem registar resposta: volta no próximo desbloqueio, se ainda estiver pendente. */
        dismissForLock() { close(null, false); },
        get isOpen() { return active !== null; }
    };
}
