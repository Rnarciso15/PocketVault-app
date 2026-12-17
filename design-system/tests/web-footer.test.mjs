// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// O cofre Web consome o mesmo rodapé oficial e o mesmo diálogo legal: ficheiros gerados em dia, sem rodapé próprio.
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { join, dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { build, TARGETS } from "../tools/generate-web-footer.mjs";

const repo = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const read = path => readFileSync(path, "utf8").replace(/\r\n/g, "\n");

test("SiteFooter.razor e site-footer.css estão em dia com o Design System (node design-system/tools/generate-web-footer.mjs)", () => {
    const built = build();
    assert.equal(read(TARGETS.razor), built.razor);
    assert.equal(read(TARGETS.css), built.css);
});

test("o rodapé do Web é o oficial: 3 documentos legais em diálogo, cookies, apoio, sem redirecionar para a landing", () => {
    const razor = read(TARGETS.razor);
    // O ficheiro tem duas variantes (com e sem ligações externas); a primeira é a completa.
    const full = razor.slice(0, razor.indexOf("else"));
    assert.deepEqual([...full.matchAll(/data-legal-document="(\w+)"/g)].map(m => m[1]), ["terms", "cookies", "privacy"]);
    const bare = razor.slice(razor.indexOf("else"), razor.indexOf("@code"));
    assert.doesNotMatch(bare, /https:\/\//, "a variante das páginas com token não tem ligações para outras origens");
    assert.match(razor, /data-consent-open/);
    assert.match(razor, /buymeacoffee\.com\/pocketvault/);
    assert.doesNotMatch(razor, /#legal=|\sstyle=|\son[a-z]+=|<script/i);
    // Referências para outras origens nunca levam o URL da página (recuperação de password tem token no URL).
    for (const tag of full.match(/<a [^>]*href="https:\/\/(?!www\.pocketvault\.pt)[^>]*>/g)) assert.match(tag, /rel="noopener noreferrer"/, tag);
});

test("o layout do Web usa o SiteFooter e já não tem o rodapé próprio; o diálogo legal arranca com o consentimento", () => {
    const layout = read(join(repo, "src/PocketVault.Web/Components/Layout/MainLayout.razor"));
    assert.match(layout, /<SiteFooter External="@\(!IsTokenPage\)" \/>/);
    assert.doesNotMatch(layout, /<footer|class="vault-footer-consent"/);
    assert.match(read(join(repo, "src/PocketVault.Web/Components/App.razor")), /css\/site-footer\.css/);
    assert.match(read(join(repo, "src/PocketVault.Web/Client/entries/vault.js")), /startLegalDialog\(\)/);
});
