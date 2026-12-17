// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Tokens promovidos em 2026-11-11 (docs/wpf-design-system-audit-2026-11-10.md, achados 15 a 17) adotados no cofre Web:
// contorno de hover dos campos, preenchimento de controlo ligado e puxador de scroll. Análise estática e de contraste.
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { contrast, loadTokens, resolveTokens } from "../../design-system/tools/lib/tokens.mjs";

const css = name => readFile(new URL(`../../src/PocketVault.Web/wwwroot/css/${name}`, import.meta.url), "utf8").then(text => text.replace(/\r\n/g, "\n"));
const tokens = () => readFile(new URL("../../src/PocketVault.Web/wwwroot/tokens.css", import.meta.url), "utf8").then(text => text.replace(/\r\n/g, "\n"));
const { values } = resolveTokens(loadTokens().flat);

test("tokens.css mapeia os três tokens promovidos para os nomes do cofre", async () => {
    const source = await tokens();
    assert.match(source, /--border-hover:\s*var\(--pv-color-border-hover\)/);
    assert.match(source, /--control-on:\s*var\(--pv-color-accent-control-on\)/);
    assert.match(source, /--scroll-thumb:\s*var\(--pv-color-scroll-thumb\)/);
});

test("contraste (WCAG 1.4.11) dos tokens promovidos sobre as superfícies do cofre", () => {
    const surfaces = ["color.surface.app.base", "color.surface.app.sidebar", "color.surface.app.level-1", "color.surface.app.level-2"];
    for (const [token, list] of [["color.border.hover", surfaces], ["color.accent.control-on", surfaces.slice(0, 3)], ["color.scroll.thumb", surfaces.slice(0, 3)]])
        for (const surface of list) {
            const ratio = contrast(values.get(token), values.get(surface));
            assert.ok(ratio >= 3, `${token} sobre ${surface} = ${ratio.toFixed(2)}:1`);
        }
});

test("campos: o hover aclara o contorno, sem pisar foco, estado inválido nem desativado", async () => {
    const base = await css("base.css");
    const rule = /\/\* --- Hover dos campos[\s\S]*?\n}\n/.exec(base)?.[0];
    assert.ok(rule, "falta o bloco «Hover dos campos» em base.css");
    assert.match(rule, /border-color:\s*var\(--border-hover\)/);
    for (const guard of [":not(:disabled", ":focus", '[aria-invalid="true"]']) assert.ok(rule.includes(guard), `o hover tem de excluir ${guard}`);
    assert.doesNotMatch(rule, /#[0-9a-f]{3,8}\b|rgb\(/i, "sem cores literais fora de tokens.css");
    for (const target of [".pv-page", ".account-card", ".pv-search"]) assert.ok(rule.includes(target), `o hover cobre ${target}`);
});

test("caixas de seleção marcadas usam o preenchimento de controlo ligado em vez do azul do botão primário", async () => {
    for (const file of ["account.css", "signin.css"]) {
        const source = await css(file);
        assert.match(source, /accent-color:\s*var\(--control-on\)/, file);
        assert.doesNotMatch(source, /accent-color:\s*var\(--accent-fill\)/, file);
    }
});

test("as listas com scroll próprio usam o puxador de scroll com contraste de componente", async () => {
    for (const file of ["shell.css", "drawer.css"]) {
        const source = await css(file);
        assert.match(source, /scrollbar-color:\s*var\(--scroll-thumb\)\s+transparent/, file);
        assert.doesNotMatch(source, /scrollbar-color:\s*var\(--border-strong\)/, file);
    }
});
