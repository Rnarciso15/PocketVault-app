// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Diálogo legal partilhado pelas três superfícies (site, Centro de Ajuda, cofre Web): Termos, Cookies e Privacidade
// abrem na própria página, sem redirecionar para a landing. Sem rede, sem HTML em cadeia, sem estilos em linha (CSP).
//   Gatilhos:  qualquer elemento com [data-legal-document="terms|cookies|privacy"] (delegação, funciona em conteúdo tardio).
//   Entrada:   #legal=terms|cookies|privacy abre o painel (ligações antigas e externas); qualquer outro valor é ignorado.
//   Teclado:   <dialog> modal nativo (Esc fecha, o foco fica preso no diálogo) e o foco regressa ao gatilho ao fechar.
import { LEGAL_CONTENT } from "./legal-content.js";

export const LEGAL_DOCUMENTS = ["terms", "cookies", "privacy"];
const DIALOG_ID = "pv-legal-dialog";
const SVG_NS = "http://www.w3.org/2000/svg";
const HASH = /^#legal=(terms|cookies|privacy)$/;

export function legalDocumentFromHash(hash) {
    return HASH.exec(hash ?? "")?.[1] ?? null;
}

/**
 * @param {object} [options]
 * @param {Document} [options.document]
 * @param {string} [options.origin] prefixo das ligações internas do texto (Help Center: https://www.pocketvault.pt); vazio = mesma origem.
 */
export function mountLegalDialog({ document: doc = globalThis.document, origin = "" } = {}) {
    if (!doc?.body || typeof doc.createElement !== "function") return null;
    if (doc.documentElement.dataset.pvLegalMounted) return null;
    doc.documentElement.dataset.pvLegalMounted = "true";

    const locale = (doc.documentElement.lang || "").toLowerCase().startsWith("en") ? "en" : "pt-PT";
    const content = LEGAL_CONTENT[locale];
    let dialog = null;
    let opener = null;
    let openedFromHash = false;

    const make = (tag, className, text) => {
        const node = doc.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    };

    const anchor = ({ text, href }) => {
        const link = make("a", "", text);
        const external = /^https?:\/\//i.test(href);
        link.href = external ? href : origin + href;
        if (external) { link.target = "_blank"; link.rel = "noopener noreferrer"; }
        return link;
    };
    const paragraph = parts => {
        const node = make("p");
        for (const part of Array.isArray(parts) ? parts : [parts]) node.append(typeof part === "string" ? part : anchor(part));
        return node;
    };

    const closeIcon = () => {
        const svg = doc.createElementNS(SVG_NS, "svg");
        svg.setAttribute("class", "legal-dialog-close-icon");
        svg.setAttribute("viewBox", "0 0 16 16");
        svg.setAttribute("width", "16");
        svg.setAttribute("height", "16");
        svg.setAttribute("aria-hidden", "true");
        svg.setAttribute("focusable", "false");
        const path = doc.createElementNS(SVG_NS, "path");
        path.setAttribute("d", "M3 3l10 10M13 3L3 13");
        path.setAttribute("fill", "none");
        path.setAttribute("stroke", "currentColor");
        path.setAttribute("stroke-width", "1.75");
        path.setAttribute("stroke-linecap", "round");
        svg.append(path);
        return svg;
    };

    const build = () => {
        const node = make("dialog", "legal-dialog");
        node.id = DIALOG_ID;
        node.setAttribute("data-ui", "");
        const surface = make("div", "legal-dialog-surface");
        const header = make("header", "legal-dialog-header");
        const close = make("button", "legal-dialog-close");
        close.type = "button";
        close.setAttribute("aria-label", content.close);
        close.append(closeIcon());
        header.append(make("p", "legal-dialog-meta", content.meta), close);
        const body = make("div", "legal-dialog-content");
        surface.append(header, body);
        node.append(surface);
        close.addEventListener("click", () => node.close());
        node.addEventListener("click", event => { if (event.target === node) node.close(); });
        node.addEventListener("close", onClosed);
        doc.body.append(node);
        return node;
    };

    const render = (name, document) => {
        const body = dialog.querySelector(".legal-dialog-content");
        const title = make("h2", "", document.title);
        title.id = `${DIALOG_ID}-title`;
        title.tabIndex = -1;
        const copy = make("div", "legal-copy");
        for (const section of document.sections) {
            const block = make("section");
            if (section.id) block.id = section.id;
            block.append(make("h3", "", section.title), ...section.paragraphs.map(paragraph));
            copy.append(block);
        }
        body.replaceChildren(title, make("p", "legal-updated", document.updated), copy);
        body.scrollTop = 0;
        dialog.setAttribute("aria-labelledby", title.id);
        dialog.dataset.legalShown = name; // nunca «legalDocument»: o ouvinte global trata [data-legal-document] como gatilho e reabria o diálogo ao fechar
    };

    const onClosed = () => {
        if (openedFromHash && legalDocumentFromHash(globalThis.location?.hash)) {
            try { globalThis.history.replaceState(null, "", globalThis.location.pathname + globalThis.location.search); } catch { /* sem histórico: o hash fica */ }
        }
        openedFromHash = false;
        const target = opener;
        opener = null;
        if (target?.isConnected) target.focus();
    };

    const open = (name, trigger = null, fromHash = false) => {
        const document = content.documents[name];
        if (!document || typeof (dialog ??= build()).showModal !== "function") return false;
        render(name, document);
        if (!dialog.open) {
            opener = trigger;
            openedFromHash = fromHash;
            dialog.showModal();
        }
        return true;
    };

    doc.addEventListener("click", event => {
        const trigger = event.target?.closest?.("[data-legal-document]");
        const name = trigger?.getAttribute("data-legal-document");
        if (!trigger || !LEGAL_DOCUMENTS.includes(name)) return;
        // Sem suporte a <dialog> a ligação (quando é uma <a>) segue o seu href normal.
        if (open(name, trigger)) event.preventDefault();
    });

    const openFromHash = () => {
        const name = legalDocumentFromHash(globalThis.location?.hash);
        if (name) open(name, null, true);
    };
    openFromHash();
    globalThis.addEventListener?.("hashchange", openFromHash);

    return { open, close: () => dialog?.close(), isOpen: () => Boolean(dialog?.open) };
}
