// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

// Integração do banner de cookies no cofre Web: contratos de markup, build e CSP (o comportamento está em consent-banner.test.js
// e, no browser, em docs/help-portal/site/tests/consent.test.mjs).

const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), "utf8").replace(/\r\n/g, "\n");
const web = "src/PocketVault.Web";

test("o ponto de entrada do cofre monta o banner pelo módulo da superfície Web", () => {
    const module = read(`${web}/Client/ui/consent.js`);
    assert.match(module, /design-system\/components\/consent\/consent-banner\.js/);
    assert.match(module, /mountConsent\(/);
    assert.match(module, /"\/cookies\/"/);
    assert.match(module, /mountLegalDialog/);
    assert.doesNotMatch(module, /https?:\/\/|fetch\(|XMLHttpRequest|sendBeacon|innerHTML|document\.cookie/);
    assert.match(read(`${web}/Client/entries/vault.js`), /import \{ startConsent, startLegalDialog \} from "\.\.\/ui\/consent\.js";[\s\S]*startConsent\(\);\s*startLegalDialog\(\);/);
});

test("App.razor traz a raiz permanente do banner e a folha de estilos, só fora da administração", () => {
    const app = read(`${web}/Components/App.razor`);
    assert.match(app, /<body>\s*<div id="pv-consent-root" data-permanent><\/div>\s*<Routes \/>/);
    const nonAdmin = app.slice(app.indexOf("else"), app.indexOf("PocketVault.Web.styles.css"));
    assert.match(nonAdmin, /<link rel="stylesheet" href="@Assets\["consent\.css"\]" \/>/);
    assert.doesNotMatch(app.slice(app.indexOf("@if (Administrative)"), app.indexOf("else")), /consent/);
});

test("o rodapé do cofre é o oficial e tem a ligação persistente «Preferências de cookies»", () => {
    const layout = read(`${web}/Components/Layout/MainLayout.razor`);
    assert.match(layout, /<SiteFooter External=/);
    const footer = read(`${web}/Components/Layout/SiteFooter.razor`);
    assert.equal((footer.match(/data-consent-open/g) ?? []).length, 2, "um por variante (com e sem ligações externas)");
    assert.match(footer, /<button class="legal-dialog-trigger" type="button" data-consent-open>Preferências de cookies<\/button>/);
});

test("o build do Web copia o CSS partilhado para wwwroot e o ficheiro gerado não é versionado", () => {
    const project = read(`${web}/PocketVault.Web.csproj`);
    assert.match(project, /<Content Remove="wwwroot\\consent\.css" \/>/);
    assert.match(project, /SourceFiles="\.\.\\\.\.\\design-system\\components\\consent\\consent\.css" DestinationFiles="wwwroot\\consent\.css"/);
    assert.match(project, /<Content Include="wwwroot\\consent\.css" \/>/);
    assert.match(project, /design-system\\components\\consent\\\*/);
    assert.match(project, /design-system\\generated\\web-footer\.css" DestinationFiles="wwwroot\\css\\site-footer\.css"/);
    assert.match(read(".gitignore"), /^\/src\/PocketVault\.Web\/wwwroot\/consent\.css$/m);
    assert.match(read(".gitignore"), /^\/src\/PocketVault\.Web\/wwwroot\/css\/site-footer\.css$/m);
});

test("a CSP do cofre Web continua sem relaxações", () => {
    const headers = read(`${web}/Hosting/SecurityHeadersExtensions.cs`);
    assert.doesNotMatch(headers, /unsafe-inline|(?<!wasm-)unsafe-eval/);
    assert.match(headers, /"style-src 'self'; "/);
    assert.match(headers, /"script-src 'self' 'wasm-unsafe-eval'; "/);
});

test("o CSS partilhado cumpre o contrato de movimento: tokens ou só em no-preference, sem animações infinitas", () => {
    const css = read("design-system/components/consent/consent.css");
    for (const match of css.matchAll(/(?:transition|animation)(?:-duration)?\s*:\s*([^;}]+)/g)) {
        const before = css.slice(0, match.index);
        const inNoPreference = before.lastIndexOf("@media (prefers-reduced-motion: no-preference)") > before.lastIndexOf("\n}\n");
        assert.ok(inNoPreference || match[1].includes("var(--motion-"), match[0]);
        assert.doesNotMatch(match[1], /infinite/);
    }
    assert.match(css, /@media \(forced-colors: active\)/);
    assert.match(css, /@media print/);
    assert.doesNotMatch(css, /!important|@import|url\(/);
});
