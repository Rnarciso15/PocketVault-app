// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera, a partir do rodapé oficial, os ficheiros do cofre Web (Razor não executa Node em tempo de execução):
//   src/PocketVault.Web/Components/Layout/SiteFooter.razor   marcação do rodapé (contexto "site", PT-PT)
//   design-system/generated/web-footer.css                   rodapé + diálogo legal, só tokens --pv-* (o build do Web copia-o para wwwroot/css/site-footer.css)
//   node design-system/tools/generate-web-footer.mjs           escreve
//   node design-system/tools/generate-web-footer.mjs --check   falha se estiverem desatualizados
import { readFileSync, writeFileSync, existsSync } from "node:fs";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { ROOT } from "./lib/tokens.mjs";
import { extract } from "./extract-footer-css.mjs";
import { renderFooter } from "../components/footer/render-footer.mjs";

const WEB = join(ROOT, "..", "src", "PocketVault.Web");
export const TARGETS = {
    razor: join(WEB, "Components", "Layout", "SiteFooter.razor"),
    css: join(ROOT, "generated", "web-footer.css")
};
const read = path => readFileSync(path, "utf8").replace(/\r\n/g, "\n");

// A landing usa nomes históricos (--ink, --space...); no Web resolvem-se já para os tokens canónicos --pv-*, sem aliases.
const LEGACY = { ink: "--pv-color-text-primary", muted: "--pv-color-text-secondary", paper: "--pv-color-surface-primary", focus: "--pv-color-focus-ring", space: "--pv-space-gutter",
    "type-body": "--pv-font-size-body", "type-caption": "--pv-font-size-caption", "type-heading": "--pv-font-size-heading", "type-lead": "--pv-font-size-lead" };
const canonical = css => Object.entries(LEGACY).reduce((text, [legacy, token]) => text.replaceAll(`var(--${legacy})`, `var(${token})`), css)
    // O Web zera as durações em movimento reduzido através dos aliases --motion-* (contrato de movimento).
    .replaceAll("var(--pv-motion-duration-fast)", "var(--motion-hover)");

export function build() {
    const options = { lang: "pt-PT", context: "site", logoSrc: "/images/favicon.webp", linkedinSrc: "/images/linkedin-in.png", supportSrc: "/images/buy-me-a-coffee.png" };
    // External=false (páginas de recuperação de password, com token no URL): sem nenhuma ligação para outra origem.
    const razor = `@* Gerado por design-system/tools/generate-web-footer.mjs a partir do rodapé oficial. NÃO EDITAR À MÃO. *@\n@if (External)\n{\n${renderFooter(options)}\n}\nelse\n{\n${renderFooter({ ...options, external: false })}\n}\n\n@code {\n    /** false nas páginas com token no URL: o rodapé não leva ligações para outras origens. */\n    [Parameter] public bool External { get; set; } = true;\n}\n`;
    const css = "/* Gerado por design-system/tools/generate-web-footer.mjs. NÃO EDITAR À MÃO. */\n" +
        canonical(read(join(ROOT, "components", "footer", "footer.base.css")).trimEnd() + "\n" + extract().trimEnd() + "\n" +
        read(join(ROOT, "components", "legal", "legal.css")).trimEnd()) + "\n";
    return { razor, css };
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
    const built = build();
    const stale = [];
    for (const [key, path] of Object.entries(TARGETS)) {
        const current = existsSync(path) ? read(path) : null;
        if (current !== built[key]) { stale.push(path); if (!process.argv.includes("--check")) writeFileSync(path, built[key].replace(/\n/g, "\r\n")); }
    }
    console.log(process.argv.includes("--check") ? (stale.length ? "desatualizados: " + stale.join(", ") : "ficheiros do Web em dia") : "gerados: " + stale.length);
    process.exit(process.argv.includes("--check") && stale.length ? 1 : 0);
}
