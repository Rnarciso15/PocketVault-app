// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Rodapé oficial PocketVault: um modelo, vários contextos.
//   context "landing": reproduz o HTML de marketing/index.html (PT) e marketing/en/index.html (EN) — prova no teste.
//   context "help":    mesmo HTML e as mesmas classes, com ligações absolutas para o site principal.
//   context "site":    mesmo HTML para as restantes páginas públicas da origem www (suporte, avaliação, páginas legais, cofre Web):
//                      ligações relativas à raiz. Em todos os contextos Termos, Cookies e Privacidade abrem o diálogo legal
//                      partilhado na própria página (data-legal-document) — nunca redirecionam para a landing.
// Sem JavaScript, sem estilos em linha, sem dependências de execução entre sites.
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
export const FOOTER_DATA = JSON.parse(readFileSync(join(here, "footer.data.json"), "utf8"));

const esc = value => String(value).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");

/**
 * @param {object} options
 * @param {"pt-PT"|"en"} options.lang
 * @param {"landing"|"help"|"site"} options.context
 * @param {string} [options.logoSrc]     caminho do logótipo (landing PT: assets/favicon.webp; EN: ../assets/favicon.webp; help: /favicon.webp; site: /assets/favicon.webp)
 * @param {string} [options.brandHref]   destino do logótipo (landing: #inicio; help e site: /)
 * @param {string} [options.linkedinSrc] caminho do ícone do LinkedIn
 * @param {string} [options.supportSrc]  caminho do botão oficial do Buy Me a Coffee
 * @param {boolean} [options.external]  false omite o apoio, o LinkedIn e o Centro de Ajuda (nenhuma ligação para outra origem): páginas com token no URL
 */
export function renderFooter({ lang, context, logoSrc, brandHref, linkedinSrc, supportSrc, external = true }) {
    const t = FOOTER_DATA.languages[lang];
    if (!t) throw new Error(`idioma de rodapé desconhecido: ${lang}`);
    if (!["landing", "help", "site"].includes(context)) throw new Error(`contexto de rodapé desconhecido: ${context}`);
    const origin = FOOTER_DATA.origin;
    const prefix = lang === "en" ? "../assets/" : "assets/";

    // Ligações para outra origem levam rel="noopener noreferrer": o URL de páginas com token (recuperação de password) nunca sai.
    const link = (label, href) => /^https:\/\//.test(href) && !href.startsWith(origin + "/")
        ? `<a href="${esc(href)}" rel="noopener noreferrer">${esc(label)}</a>`
        : `<a href="${esc(href)}">${esc(label)}</a>`;
    const wwwHref = path => (context === "help" ? origin + path : path);
    const assets = context === "landing" ? prefix : "/assets/";

    const productLinks = t.product.links.map(l => link(l.label, context === "help" ? origin + l.www : context === "site" ? l.www : l.anchor)).join("");
    const helpLinks = t.help.links.filter(l => l.source ? external && FOOTER_DATA.sourceCode.published : external || !l.href).map(l => link(l.label, l.source ? FOOTER_DATA.sourceCode.href : l.href ?? wwwHref(l.www))).join("");
    const legalLinks = t.legal.links.map(l =>
        `<button class="legal-dialog-trigger" type="button" data-legal-document="${esc(l.id)}">${esc(l.label)}</button>`).join("") +
        `<button class="legal-dialog-trigger" type="button" data-consent-open>${esc(t.legal.consent)}</button>`;

    const rootAssets = context === "help" ? "/" : assets;
    const logo = logoSrc ?? rootAssets + "favicon.webp";
    const linkedin = linkedinSrc ?? rootAssets + "linkedin-in.png";
    const support = supportSrc ?? rootAssets + "buy-me-a-coffee.png";
    const home = brandHref ?? (context === "landing" ? "#inicio" : "/");

    return [
        `<footer class="site-footer">`,
        `<div class="footer-main wrap">`,
        `<div class="footer-brand"><a class="brand" href="${esc(home)}" aria-label="${esc(t.brandLabel)}"><img src="${esc(logo)}" alt="" width="36" height="36"><span>Pocket<span class="brand-vault">Vault</span></span></a><p>${esc(t.tagline)}</p>`,
        (external ? `<a class="footer-support" href="${esc(FOOTER_DATA.support.href)}" target="_blank" rel="noopener noreferrer"><img src="${esc(support)}" width="160" height="45" alt="${esc(t.supportAlt)}"></a>` : "") + `</div>`,
        `<nav class="footer-nav" aria-label="${esc(t.product.aria)}"><h2>${esc(t.product.title)}</h2>${productLinks}</nav>`,
        `<nav class="footer-help" aria-label="${esc(t.help.aria)}"><h2>${esc(t.help.title)}</h2>${helpLinks}</nav>`,
        `<nav class="footer-legal" aria-label="${esc(t.legal.aria)}"><h2>${esc(t.legal.title)}</h2>${legalLinks}</nav>`,
        `</div>`,
        `<div class="footer-bottom wrap"><p>${esc(FOOTER_DATA.copyright)}</p>${external ? `<a class="footer-linkedin" href="${esc(FOOTER_DATA.linkedin.href)}" target="_blank" rel="noopener noreferrer" aria-label="${esc(t.linkedinLabel)}"><img src="${esc(linkedin)}" width="635" height="540" alt="" /></a>` : ""}</div>`,
        `</footer>`
    ].join("");
}

/** Forma comparável: sem espaço entre etiquetas. */
export const normalizeMarkup = html => html.replace(/>\s+</g, "><").replace(/\s+/g, " ").trim();
