// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const css = async name => (await readFile(new URL(`../../src/PocketVault.Web/wwwroot/css/${name}`, import.meta.url), "utf8")).replace(/\/\*[\s\S]*?\*\//g, "");

test("o painel de detalhe ocupa toda a altura, sem cartão flutuante nem margem superior", async () => {
    const workspace = await css("workspace.css");
    const desktop = workspace.match(/@media \(min-width: 1101px\) \{[\s\S]*?\n\}/)[0];
    assert.match(desktop, /\.pv-drawer \{[^}]*align-self: stretch[^}]*height: 100%[^}]*margin: 0[^}]*border-radius: 0/);
    assert.match(desktop, /\.pv-drawer \{[^}]*border-left: 1px solid var\(--border-subtle\)/);
    assert.doesNotMatch(workspace, /margin: 250px/);
});

test("o cabeçalho do detalhe alinha com a barra de pesquisa e fica fixo enquanto o conteúdo rola", async () => {
    const workspace = await css("workspace.css");
    const bar = workspace.match(/\.pv-workspace-bar \{[^}]*min-height: (\d+)px/)[1];
    const head = workspace.match(/\.pv-drawer \.pv-detail__head \{([^}]*)\}/)[1];
    assert.match(head, /position: sticky/);
    assert.ok(head.includes(`min-height: ${bar}px`), "mesma altura mínima que a barra de pesquisa");
    assert.match(head, /border-bottom: 1px solid var\(--border-subtle\)/);
    assert.match(await css("drawer.css"), /\.pv-drawer \{[^}]*overflow-y: auto/);
});

test("em ecrãs médios o painel sobrepõe-se a toda a altura e em ecrãs estreitos ocupa o ecrã", async () => {
    const workspace = await css("workspace.css");
    assert.match(workspace, /@media \(max-width: 1100px\) \{[\s\S]*?\.pv-drawer \{ top: 0; right: 0; bottom: 0;/);
    assert.match(workspace, /@media \(max-width: 720px\)[\s\S]*?\.pv-drawer \{ inset: 0;/);
});
