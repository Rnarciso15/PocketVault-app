// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Extrai, por ordem de cascata, as regras do rodapé de marketing/styles.css (a referência canónica) para
// design-system/components/footer/footer.css. Assim o Help Center usa as mesmas declarações, não uma cópia à mão.
//   node design-system/tools/extract-footer-css.mjs           escreve footer.css
//   node design-system/tools/extract-footer-css.mjs --check   falha se footer.css divergir da landing
import { readFileSync, writeFileSync, existsSync } from "node:fs";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { ROOT } from "./lib/tokens.mjs";

const SOURCE = join(ROOT, "..", "marketing", "styles.css");
const TARGET = join(ROOT, "components", "footer", "footer.css");
const FOOTER_SELECTOR = /\.site-footer|\.footer-|\.draft-mark|\.legal-dialog-trigger/;

/** Divide `texto` em blocos de topo: { prelude, body } respeitando chavetas aninhadas. */
function blocks(css) {
    const out = [];
    let depth = 0, start = 0, preludeStart = 0, prelude = "";
    for (let i = 0; i < css.length; i++) {
        const ch = css[i];
        if (ch === "{") { if (depth === 0) { prelude = css.slice(preludeStart, i).trim(); start = i + 1; } depth++; }
        else if (ch === "}") { depth--; if (depth === 0) { out.push({ prelude, body: css.slice(start, i) }); preludeStart = i + 1; } }
    }
    return out;
}

function splitSelectors(prelude) {
    const parts = []; let depth = 0, cur = "";
    for (const ch of prelude) {
        if (ch === "(") depth++; else if (ch === ")") depth--;
        if (ch === "," && depth === 0) { parts.push(cur.trim()); cur = ""; } else cur += ch;
    }
    if (cur.trim()) parts.push(cur.trim());
    return parts;
}

/** Valores literais da landing que correspondem a tokens canónicos. A comparação é exata (nada é aproximado). */
const LITERAL_TO_TOKEN = [
    [/#f2f5fa\b/gi, "var(--pv-color-text-primary)"],
    [/#222428\b/gi, "var(--pv-color-surface-page)"],
    [/#c3ccda\b/gi, "var(--pv-color-text-footer)"],
    [/#9bcaff\b/gi, "var(--pv-color-text-link)"],
    [/#383c43\b/gi, "var(--pv-color-border-subtle)"],
    [/#d5e8ff\b/gi, "var(--pv-color-text-draft)"],
    [/#0a66c2\b/gi, "var(--pv-color-brand-linkedin)"],
    [/#4da3ff\b/gi, "var(--pv-color-brand-linkedin-hover)"],
    [/#fff\b/gi, "var(--pv-color-text-on-accent)"],
    [/rgb\(155 202 255 \/ \.14\)/g, "var(--pv-color-surface-draft)"]
];

function keepRule({ prelude, body }) {
    const selectors = splitSelectors(prelude).filter(s => FOOTER_SELECTOR.test(s));
    if (!selectors.length) return null;
    let text = body.trim().replace(/\s+/g, " ");
    for (const [pattern, token] of LITERAL_TO_TOKEN) text = text.replace(pattern, token);
    return `${selectors.join(", ")} {${text}}`;
}

export function extract() {
    const css = readFileSync(SOURCE, "utf8").replace(/\/\*[\s\S]*?\*\//g, "");
    const rules = [];
    for (const block of blocks(css)) {
        if (block.prelude.startsWith("@media")) {
            const inner = blocks(block.body).map(keepRule).filter(Boolean);
            if (inner.length) rules.push(`${block.prelude} {\n${inner.map(r => "  " + r).join("\n")}\n}`);
        } else if (!block.prelude.startsWith("@")) {
            const rule = keepRule(block);
            if (rule) rules.push(rule);
        }
    }
    return [
        "/* Gerado por design-system/tools/extract-footer-css.mjs a partir de marketing/styles.css (referência canónica). NÃO EDITAR À MÃO.",
        "   Regras do rodapé na mesma ordem de cascata da landing; nomes de variáveis históricos resolvem-se por aliases-help.css / aliases-landing.css. */",
        ...rules, ""
    ].join("\n");
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const next = extract();
    if (process.argv.includes("--check")) {
        const current = existsSync(TARGET) ? readFileSync(TARGET, "utf8").replace(/\r\n/g, "\n") : "";
        if (current !== next) { console.error("footer.css diverge de marketing/styles.css. Corre: node design-system/tools/extract-footer-css.mjs"); process.exit(1); }
        console.log("footer.css em linha com a landing.");
    } else {
        writeFileSync(TARGET, next);
        console.log(`footer.css escrito (${next.split("\n").length} linhas).`);
    }
}
