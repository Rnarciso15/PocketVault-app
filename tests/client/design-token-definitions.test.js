// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { existsSync, readFileSync, readdirSync } from "node:fs";
import test from "node:test";

// Equivalente em Node de DesignTokenTests (PocketVault.Web.IntegrationTests): corre sem servidor nem base de dados.
// 1) nenhuma folha escreve uma cor fora dos tokens; 2) todo o var(--x) usado está definido em wwwroot/tokens.css
// ou nos tokens oficiais gerados (design-system/generated/tokens.css).

const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const repository = new URL("../../", import.meta.url);
const read = url => readFileSync(url, "utf8");
const stripComments = css => css.replace(/\/\*[\s\S]*?\*\//g, "");

function filesUnder(url, suffix) {
    if (!existsSync(url)) return [];
    return readdirSync(url, { withFileTypes: true }).flatMap(entry => {
        const child = new URL(entry.name + (entry.isDirectory() ? "/" : ""), url);
        return entry.isDirectory() ? filesUnder(child, suffix) : entry.name.endsWith(suffix) ? [child] : [];
    });
}

const stylesheets = [...filesUnder(new URL("Components/", web), ".css"), new URL("wwwroot/app.css", web), ...filesUnder(new URL("wwwroot/css/", web), ".css")];
const webTokens = new URL("wwwroot/tokens.css", web);
const officialTokens = new URL("design-system/generated/tokens.css", repository);

test("nenhuma folha de estilos escreve uma cor fora dos tokens", () => {
    const offenders = stylesheets.flatMap(file => (stripComments(read(file)).match(/#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(|\boklch\(/g) ?? []).map(value => `${file.pathname}: ${value}`));
    assert.deepEqual(offenders, []);
});

test("todo o token usado está definido em tokens.css (ou nos tokens oficiais)", () => {
    const definitions = read(webTokens) + (existsSync(officialTokens) ? read(officialTokens) : "");
    const defined = new Set([...definitions.matchAll(/--([a-z0-9-]+)\s*:/g)].map(match => match[1]));
    const undefinedTokens = [...stylesheets, webTokens].flatMap(file => [...read(file).matchAll(/var\(\s*--([a-z0-9-]+)/g)]
        .map(match => match[1]).filter(name => !defined.has(name)).map(name => `${file.pathname.split("/PocketVault.Web/")[1]}: --${name}`));
    assert.deepEqual([...new Set(undefinedTokens)], []);
    assert.ok(defined.has("bg-app") && defined.has("accent-fill"));
});
