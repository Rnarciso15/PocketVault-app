// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { expandAccountPanels } from "./account-markup.js";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

// Fase 1 (posicionamento e comunidade): a Web não repete avisos genéricos de origem académica, só liga ao código-fonte
// quando o proprietário o declarar público, e leva «Avaliar o PocketVault», suporte e apoio voluntário sem JS/CSS inline.

const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), "utf8").replace(/\r\n/g, "\n");
const layout = read("src/PocketVault.Web/Components/Layout/MainLayout.razor");
const account = expandAccountPanels(read("src/PocketVault.Web/Components/Pages/Account.razor"));
const vault = read("src/PocketVault.Web/Components/Pages/Vault.razor");
const email = read("src/PocketVault.Web.Application/Email/PocketVaultEmailCopy.cs");

test("sem avisos genéricos de «dados fictícios» nem «de código aberto» garantido nas superfícies Web", () => {
    for (const [name, text] of [["layout", layout], ["conta", account], ["cofre", vault], ["email", email]]) {
        assert.doesNotMatch(text, /usa apenas dados fict[ií]cios|use only synthetic/i, name);
        assert.doesNotMatch(text, /gratuito e de código aberto|free, open-source/i, name);
    }
});

test("a ligação ao repositório só aparece quando PocketVault:Community:SourceCodePublished é verdadeiro", () => {
    assert.match(layout, /Configuration\["PocketVault:Community:SourceCodePublished"\]/);
    assert.match(layout, /ShowSourceLink => SourcePublished && /);
});

test("«Avaliar o PocketVault» e suporte estão no rodapé, na conta e no cofre", () => {
    const footer = read("src/PocketVault.Web/Components/Layout/SiteFooter.razor");
    assert.match(footer, /<a href="\/feedback\/index\.html">Avaliar o PocketVault<\/a>/);
    assert.match(footer, /<a href="\/support\/index\.html">Suporte<\/a>/);
    assert.match(account, /feedback\/index\.html\?origem=cofre">Avaliar o PocketVault<\/a>/);
    assert.match(account, /\/support\/index\.html">Suporte<\/a>/);
    assert.match(vault, /data-vault-feedback-link><span data-pv-icon="pencil" aria-hidden="true"><\/span><span class="pv-rail__label">Avaliar o PocketVault<\/span>/);
});

test("apoio voluntário: ligação externa única, discreta, sem vantagens nem pedidos intrusivos", () => {
    const panel = /<section class="account-panel"[^>]*aria-labelledby="account-support-title">[\s\S]*?<\/section>/.exec(account)[0];
    assert.match(panel, /href="@PocketVault\.Core\.Community\.ProjectLinks\.SupportUrl" target="_blank" rel="noopener noreferrer"/);
    for (const word of ["voluntários", "Nenhuma funcionalidade depende", "subscrições"]) assert.ok(panel.includes(word), word);
    assert.doesNotMatch(panel, /€|\d+ ?%|<script|style=/);
    assert.equal((account.match(/ProjectLinks\.SupportUrl/g) || []).length, 1);
    assert.doesNotMatch(account, /buymeacoffee\.com/);
    assert.doesNotMatch(layout + vault, /buymeacoffee/);
});

test("sem JS nem CSS inline nos ficheiros tocados (CSP estrita)", () => {
    for (const text of [layout, account]) {
        assert.doesNotMatch(text, /<script(?![^>]*\bsrc=)/i);
        assert.doesNotMatch(text, /\sstyle="|\sonclick=|javascript:/i);
    }
});

test("gerador de passwords: a explicação é texto visível/expansível associado, não só o atributo title", () => {
    const button = /<button[^>]*data-vault-entry-form-generate[^>]*>/.exec(vault)[0];
    assert.match(button, /aria-describedby="vault-entry-form-generate-help"/);
    assert.match(vault, /<details class="pv-disclosure"[^>]*>\s*<summary>Como funciona o gerador\?<\/summary>\s*<p id="vault-entry-form-generate-help">/);
    const help = /id="vault-entry-form-generate-help">([^<]+)</.exec(vault)[1];
    for (const word of ["20 caracteres", "maiúscula", "minúscula", "número", "símbolo", "I, l, 1, O, 0 e o", "só fica guardada"]) assert.ok(help.includes(word), word);
    assert.doesNotMatch(vault, /data-vault-entry-form-generate[^>]*\sstyle=|onclick=/);
});
