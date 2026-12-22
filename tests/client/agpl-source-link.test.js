// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

// AGPL-3.0 secção 13: quem usa o serviço alojado tem de poder chegar ao código-fonte. O rodapé do cofre Web
// leva uma ligação para o repositório público, sem script nem estilo inline (a CSP não muda).

const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), "utf8").replace(/\r\n/g, "\n");
const layout = read("src/PocketVault.Web/Components/Layout/MainLayout.razor");
const footer = /<div class="vault-footer-slot">[\s\S]*?\n    <\/div>/.exec(layout)[0];

test("o rodapé do cofre liga ao repositório público do código-fonte", () => {
    const link = /<a href="(https:\/\/github\.com\/Rnarciso15\/PocketVault-app)" rel="noopener noreferrer" target="_blank" data-source-code-link>Código-fonte \(AGPL-3\.0\)<\/a>/.exec(footer);
    assert.ok(link, "falta a ligação data-source-code-link no rodapé");
    assert.match(footer, /AGPL-3\.0-only/);
    assert.match(footer, /<SiteFooter External=/);
});

test("a ligação do código-fonte não usa script nem estilo inline nem marcador por preencher", () => {
    assert.doesNotMatch(footer, /\sstyle=|\son[a-z]+=|<script|javascript:/i);
    assert.doesNotMatch(footer, /OWNER|A DEFINIR/);
});
