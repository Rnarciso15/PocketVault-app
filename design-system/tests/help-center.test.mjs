// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// O Help Center consome o Design System: tokens, rodapé oficial, só grafite, ligações reais e CSP restritiva.
// Os testes que constroem o portal precisam das dependências do portal (docs/help-portal/site/node_modules); sem elas são
// ignorados com aviso explícito (não passam em silêncio).
import test from "node:test";
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { existsSync, readFileSync, readdirSync, statSync } from "node:fs";
import { join } from "node:path";
import { ROOT } from "../tools/lib/tokens.mjs";

const repo = join(ROOT, "..");
const site = join(repo, "docs/help-portal/site");
const preview = join(site, ".generated-preview");
const read = file => readFileSync(file, "utf8").replace(/\r\n/g, "\n");
const canBuild = existsSync(join(site, "node_modules", "markdown-it"));

test("o CSS do Help Center não escreve cores: só tokens (aliases do Design System)", () => {
    const css = read(join(site, "src/styles.css"));
    assert.doesNotMatch(css, /#[0-9a-fA-F]{3,8}\b/, "literal hex em docs/help-portal/site/src/styles.css");
    assert.doesNotMatch(css, /\brgba?\(/, "rgb()/rgba() literal");
});

test("o Help Center é só grafite: sem prefers-color-scheme, sem data-theme e sem alternância de tema nos ficheiros-fonte", () => {
    for (const file of ["src/styles.css", "src/main.js", "scripts/build.mjs"]) {
        const text = read(join(site, file));
        assert.doesNotMatch(text, /prefers-color-scheme|data-theme|theme-toggle|colorScheme\s*=|color-scheme:\s*light/i, file);
    }
});

test("o rodapé antigo foi substituído: nenhuma regra nem marcação .footer própria do Help Center", () => {
    assert.doesNotMatch(read(join(site, "src/styles.css")), /(^|[},\s])\.footer\s*[{,]/m);
    assert.doesNotMatch(read(join(site, "scripts/build.mjs")), /class="footer"/);
    assert.match(read(join(site, "scripts/build.mjs")), /renderFooter\(/);
});

test("construção do portal com o Design System (preview)", { skip: canBuild ? false : "falta docs/help-portal/site/node_modules (npm ci)" }, async t => {
    execFileSync(process.execPath, ["scripts/build-site.mjs", "--preview"], { cwd: site, stdio: "pipe" });
    const home = read(join(preview, "pt-PT/index.html"));
    const homeEn = read(join(preview, "en/index.html"));
    const css = read(join(preview, "pt-PT/assets/styles.css"));

    await t.test("a folha de estilos montada contém tokens, aliases, base do rodapé e regras da landing, por esta ordem", () => {
        const order = ["--pv-color-surface-page", "--ink: var(--pv-color-text-primary)", ".topbar .brand", ".site-footer .wrap", ".footer-main {"].map(marker => css.indexOf(marker));
        assert.ok(order.every(i => i >= 0), `marcadores em falta: ${order}`);
        assert.deepEqual([...order].sort((a, b) => a - b), order, "ordem de cascata incorreta");
        assert.doesNotMatch(css, /prefers-color-scheme/);
        assert.match(css, /color-scheme:\s*dark/);
    });

    await t.test("todas as páginas têm o rodapé oficial em PT-PT e a cor do tema vem dos tokens", () => {
        const pages = htmlFiles(preview);
        assert.ok(pages.length >= 5);
        for (const page of pages) {
            const html = read(page);
            if (page.endsWith("404.html") && !html.includes("site-footer")) continue;
            assert.equal((html.match(/<footer class="site-footer">/g) ?? []).length, 1, page);
            const english = page.startsWith(join(preview, "en"));
            assert.match(html, english ? /<html lang="en">/ : /<html lang="pt-PT">/);
            assert.match(html, /<meta name="theme-color" content="#222428">/);
            assert.match(html, /<a class="footer-support" href="https:\/\/buymeacoffee\.com\/pocketvault"/);
            assert.doesNotMatch(/<footer class="site-footer">[\s\S]*?<\/footer>/.exec(html)[0], /draft-mark|Minuta|em prepara|in preparation/);
        }
        assert.match(home, /© 2026 PocketVault/);
        assert.match(homeEn, /© 2026 PocketVault/);
    });

    await t.test("as ligações do rodapé apontam para páginas realmente existentes", () => {
        const footer = [home, homeEn].map(html => /<footer class="site-footer">[\s\S]*?<\/footer>/.exec(html)[0]).join("");
        const hrefs = [...footer.matchAll(/<a [^>]*href="([^"]+)"/g)].map(m => m[1]);
        const missing = [];
        for (const href of hrefs) {
            if (href.startsWith("https://www.linkedin.com/") || href === "https://buymeacoffee.com/pocketvault" || href === "https://github.com/Rnarciso15/PocketVault-app" || /^https:\/\/help\.pocketvault\.pt\/(pt-PT|en)\/$/.test(href)) continue;
            if (href.startsWith("https://www.pocketvault.pt")) {
                const url = new URL(href);
                const mapped = join(repo, "marketing", url.pathname.endsWith("/") ? url.pathname + "index.html" : url.pathname);
                if (!existsSync(mapped)) missing.push(`${href} (ficheiro ${mapped})`);
                else if (url.hash && !url.hash.startsWith("#legal=") && !read(mapped).includes(`id="${url.hash.slice(1)}"`)) missing.push(`${href} (âncora)`);
                else if (url.hash.startsWith("#legal=")) assert.match(url.hash, /^#legal=(terms|cookies|privacy)$/);
                continue;
            }
            const path = href.split("#")[0];
            const candidates = path.endsWith("/") ? [join(preview, path, "index.html")] : [join(preview, path), join(preview, path, "index.html")];
            if (!candidates.some(c => existsSync(c) && statSync(c).isFile())) missing.push(href);
        }
        assert.deepEqual(missing, []);
        assert.ok(hrefs.length >= 15, `poucas ligações no rodapé: ${hrefs.length}`);
    });

    await t.test("CSP: sem scripts em linha, sem manipuladores on*, sem atributos style, sem origens externas nem unsafe-*", () => {
        for (const page of htmlFiles(preview)) {
            const html = read(page);
            assert.doesNotMatch(html, /<script(?![^>]*\bsrc=)[^>]*>/i, `${page}: script em linha`);
            assert.doesNotMatch(html, /\son[a-z]+\s*=/i, `${page}: manipulador em linha`);
            assert.doesNotMatch(html, /\sstyle\s*=/i, `${page}: atributo style`);
            // Recursos: nada de origens externas (hiperligações editoriais <a href> para fora são conteúdo, não recursos).
            assert.doesNotMatch(html, /\ssrc="https?:\/\//i, `${page}: recurso externo (src)`);
            assert.doesNotMatch(html, /<link\b[^>]*\shref="https?:\/\/(?!help\.pocketvault\.pt\/)/i, `${page}: <link> externo`);
        }
        const config = read(join(preview, "web.config"));
        assert.match(config, /default-src 'none'/);
        assert.doesNotMatch(config, /unsafe-inline|unsafe-eval/);
    });
});

test("CSP da landing preservada: sem unsafe-*, sem scripts em linha e sem atributos style no HTML do rodapé", () => {
    const config = read(join(repo, "marketing/web.config"));
    assert.doesNotMatch(config, /unsafe-inline|unsafe-eval/);
    for (const page of ["marketing/index.html", "marketing/en/index.html"]) {
        const html = read(join(repo, page));
        assert.doesNotMatch(html, /<script(?![^>]*\bsrc=)(?![^>]*application\/ld\+json)[^>]*>/i, `${page}: script em linha (o JSON-LD não é executável)`);
        assert.doesNotMatch(/<footer class="site-footer">[\s\S]*?<\/footer>/.exec(html)[0], /\sstyle\s*=/i);
    }
});

function htmlFiles(folder) {
    return readdirSync(folder, { withFileTypes: true }).flatMap(entry => {
        const path = join(folder, entry.name);
        return entry.isDirectory() ? htmlFiles(path) : entry.name.endsWith(".html") ? [path] : [];
    });
}
