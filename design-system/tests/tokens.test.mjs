// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Validação dos tokens: formato, referências, contraste WCAG, artefactos gerados em dia, sem modo claro.
import test from "node:test";
import assert from "node:assert/strict";
import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { ROOT, loadTokens, resolveTokens, loadAliases, contrast } from "../tools/lib/tokens.mjs";
import { build } from "../tools/build.mjs";
import { extract } from "../tools/extract-footer-css.mjs";

const { flat, problems } = loadTokens();
const { values, problems: refProblems } = resolveTokens(flat);
const read = file => readFileSync(join(ROOT, file), "utf8").replace(/\r\n/g, "\n");

test("os ficheiros de tokens são válidos: nomes, $type, sem duplicados, referências resolvem", () => {
    assert.deepEqual(problems, []);
    assert.deepEqual(refProblems, []);
    assert.ok(flat.size > 150, `esperava-se uma escala completa, há ${flat.size} tokens`);
});

test("primitivos e semânticos: o código das interfaces consome semânticos (color.surface/text/border/accent/focus/status)", () => {
    const semanticGroups = ["surface", "text", "border", "accent", "focus"];
    for (const group of semanticGroups) assert.ok([...flat.keys()].some(id => id.startsWith(`color.${group}.`)), `falta color.${group}.*`);
    for (const [id, token] of flat) {
        if (id.startsWith("color.surface.") || id.startsWith("color.text.") || id.startsWith("color.border.") || id.startsWith("color.accent.") || id.startsWith("color.focus."))
            assert.match(String(token.raw), /^\{color\./, `${id} devia referenciar um primitivo`);
    }
});

test("contraste WCAG 2.2 AA dos pares texto/fundo e elementos de interface (calculado dos tokens)", () => {
    const pairs = [
        ["color.text.primary", "color.surface.page", 7],
        ["color.text.primary", "color.surface.primary", 7],
        ["color.text.secondary", "color.surface.primary", 4.5],
        ["color.text.secondary", "color.surface.page", 4.5],
        ["color.text.tertiary", "color.surface.page", 4.5],
        ["color.text.tertiary", "color.surface.primary", 4.5],
        ["color.text.footer", "color.surface.page", 4.5],
        ["color.text.link", "color.surface.page", 4.5],
        ["color.text.link", "color.surface.primary", 4.5],
        ["color.text.emphasis", "color.surface.primary", 4.5],
        ["color.text.on-accent", "color.accent.fill", 4.5],
        ["color.text.on-accent", "color.accent.fill-hover", 4.5],
        ["color.text.draft", "color.surface.page", 4.5],
        ["color.focus.ring", "color.surface.page", 3],
        ["color.focus.ring", "color.surface.primary", 3],
        ["color.border.control", "color.surface.page", 3],
        ["color.status.success", "color.status.success-subtle", 4.5],
        ["color.status.warning", "color.status.warning-subtle", 4.5],
        ["color.status.danger", "color.status.danger-subtle", 4.5],
        ["color.status.info", "color.status.info-subtle", 4.5],
        ["color.text.primary", "color.surface.app.base", 7],
        ["color.text.secondary", "color.surface.app.level-1", 4.5],
        // Tokens promovidos em 2026-11-11 (auditoria WPF, achados 15 a 17): contorno de hover, controlo ligado, puxador de scroll.
        ["color.border.hover", "color.surface.page", 3],
        ["color.border.hover", "color.surface.primary", 3],
        ["color.border.hover", "color.surface.field", 3],
        ["color.accent.control-on", "color.surface.page", 3],
        ["color.accent.control-on", "color.surface.primary", 3],
        ["color.accent.control-on", "color.surface.raised", 3],
        ["color.accent.control-on", "color.surface.app.base", 3],
        ["color.accent.control-on", "color.surface.app.level-1", 3],
        ["color.scroll.thumb", "color.surface.page", 3],
        ["color.scroll.thumb", "color.surface.primary", 3],
        ["color.scroll.thumb", "color.surface.raised", 3],
        ["color.scroll.thumb", "color.surface.app.base", 3]
    ];
    const failures = [];
    for (const [fg, bg, minimum] of pairs) {
        const ratio = contrast(values.get(fg), values.get(bg));
        if (!(ratio >= minimum)) failures.push(`${fg} sobre ${bg}: ${ratio.toFixed(2)}:1 < ${minimum}:1`);
    }
    assert.deepEqual(failures, []);
});

test("generated/ está em dia com os tokens (reprodutível)", () => {
    for (const [name, content] of build()) {
        assert.ok(existsSync(join(ROOT, "generated", name)), `falta generated/${name}`);
        assert.equal(read(`generated/${name}`), content, `generated/${name} desatualizado: node design-system/tools/build.mjs`);
    }
});

test("footer.css está em linha com a landing e não contém cores literais", () => {
    assert.equal(read("components/footer/footer.css"), extract(), "node design-system/tools/extract-footer-css.mjs");
    assert.doesNotMatch(read("components/footer/footer.css"), /#[0-9a-fA-F]{3,8}\b/);
});

test("os aliases apontam para tokens que existem", () => {
    const aliases = loadAliases();
    for (const [site, map] of Object.entries(aliases)) {
        if (site.startsWith("$")) continue;
        for (const [legacy, id] of Object.entries(map)) assert.ok(flat.has(id), `${site}: ${legacy} -> ${id} não existe`);
    }
});

test("só tema grafite: nenhum artefacto gerado ou componente tem modo claro, alternância ou prefers-color-scheme", () => {
    for (const file of ["generated/tokens.css", "generated/aliases-help.css", "generated/aliases-landing.css", "generated/extension-tokens.css", "components/footer/footer.css", "components/footer/footer.base.css"]) {
        const css = read(file);
        assert.doesNotMatch(css, /prefers-color-scheme|data-theme|color-scheme:\s*light|\.light\b/i, file);
    }
    assert.match(read("generated/tokens.css"), /color-scheme:\s*dark/);
    assert.match(read("generated/extension-tokens.css"), /color-scheme:\s*dark/);
});

test("WPF: recursos e aliases declarados sem duplicados nem sobreposição com a paleta", () => {
    const xaml = read("generated/PocketVaultTokens.xaml");
    const keys = [...xaml.matchAll(/x:Key="([^"]+)"/g)].map(m => m[1]);
    assert.equal(keys.length, new Set(keys).size, "chaves XAML duplicadas");
    const aliases = loadAliases().wpf;
    assert.ok(keys.every(k => k.startsWith("PvDs.") || Object.hasOwn(aliases, k)), "só tokens ou aliases declarados");
    const palette = readFileSync(join(ROOT, "../src/PocketVault.App/Themes/VaultPalette.xaml"), "utf8");
    const localKeys = [...palette.matchAll(/x:Key="([^"]+)"/g)].map(m => m[1]);
    assert.ok(keys.every(k => !localKeys.includes(k)), "a paleta não sobrepõe os valores gerados");
    assert.ok(keys.includes("PvDs.Brush.Surface.Page") && keys.includes("PvDs.Color.Accent.Fill"));
    assert.equal((xaml.match(/<ResourceDictionary/g) ?? []).length, 1);
    assert.equal((xaml.match(/<\/ResourceDictionary>/g) ?? []).length, 1);
});

test("email: só hex plano (sem alfa, sem var()), pilha de fontes segura e notas de fallback", () => {
    const email = JSON.parse(read("generated/email-tokens.json"));
    for (const [name, value] of Object.entries(email.colors)) assert.match(value, /^#[0-9a-f]{6}$/, `email.colors.${name}`);
    for (const style of Object.values(email.inline)) assert.doesNotMatch(style, /var\(|rgb\(|rgba\(|gradient|box-shadow/);
    assert.match(email.font, /Arial/);
    assert.ok(email.notes.some(n => /4,5:1/.test(n)));
    assert.ok(contrast(email.colors.textPrimary, email.colors.card) >= 7);
    assert.ok(contrast(email.colors.onButton, email.colors.button) >= 4.5);
});

test("extensão: tokens sem sobreposições com alfa e sem modo claro", () => {
    const css = read("generated/extension-tokens.css");
    assert.doesNotMatch(css, /--pv-color-alpha-/);
    assert.match(css, /--pv-color-surface-page:/);
});

test("tokens promovidos do WPF: existem, referem primitivos, o hover difere do repouso e o WPF tem alias gerado", () => {
    for (const id of ["color.border.hover", "color.accent.control-on", "color.scroll.thumb", "color.alpha.scroll-thumb"]) assert.ok(flat.has(id), `falta ${id}`);
    assert.notEqual(values.get("color.border.hover"), values.get("color.border.control"), "o hover tem de diferir do contorno em repouso");
    assert.equal(values.get("color.accent.control-on"), values.get("color.blue.600"));
    assert.equal(values.get("color.scroll.thumb"), "rgb(158 162 171 / 0.65)");
    const wpf = loadAliases().wpf;
    assert.equal(wpf["Pv.BorderHover.Color"], "color.border.hover");
    assert.equal(wpf["Pv.ControlOn.Color"], "color.accent.control-on");
    assert.equal(wpf["Pv.ScrollThumb.Color"], "color.scroll.thumb");
    const xaml = read("generated/PocketVaultTokens.xaml");
    assert.match(xaml, /<Color x:Key="Pv\.BorderHover\.Color">#FF9EA2AB<\/Color>/);
    assert.match(xaml, /<Color x:Key="Pv\.ControlOn\.Color">#FF2F81F7<\/Color>/);
    assert.match(xaml, /<Color x:Key="Pv\.ScrollThumb\.Color">#A69EA2AB<\/Color>/);
});

test("extensão: recebe o contorno de hover e o controlo ligado, sem o primitivo com alfa", () => {
    const css = read("generated/extension-tokens.css");
    assert.match(css, /--pv-color-border-hover:\s*#9ea2ab;/);
    assert.match(css, /--pv-color-accent-control-on:\s*#2f81f7;/);
    assert.doesNotMatch(css, /--pv-color-alpha-scroll-thumb/);
});

// ---- S0 (2026-11-13): tokens de movimento, elevação e alvos; só definidos e testados, os consumidores vêm em S1-S7 ----------
const ms = id => { const m = /^(\d+(?:\.\d+)?)ms$/.exec(String(values.get(id))); assert.ok(m, `${id} devia ser uma duração em ms`); return parseFloat(m[1]); };
const px = id => { const m = /^(\d+(?:\.\d+)?)px$/.exec(String(values.get(id))); assert.ok(m, `${id} devia ser um valor em px`); return parseFloat(m[1]); };
const PUBLIC_DURATIONS = ["motion.duration.slow", "motion.duration.slower"];

test("movimento: press, exit e attention existem, são durações e cabem no teto de 200 ms da app", () => {
    for (const [id, expected] of [["motion.duration.press", 80], ["motion.duration.exit", 120], ["motion.duration.attention", 200]]) {
        assert.equal(flat.get(id)?.type, "duration", id);
        assert.equal(ms(id), expected, id);
        assert.ok(ms(id) <= 200, id);
    }
    assert.ok(ms("motion.duration.exit") < ms("motion.duration.base"), "a saída é mais rápida do que a entrada");
});

test("movimento: toda a duração de interação ≤ 200 ms; só as marcadas como públicas (slow, slower) passam disso", () => {
    const durations = [...flat.values()].filter(t => t.id.startsWith("motion.duration."));
    assert.ok(durations.length >= 7, `esperavam-se ≥ 7 durações, há ${durations.length}`);
    for (const token of durations) {
        if (PUBLIC_DURATIONS.includes(token.id)) {
            assert.ok(ms(token.id) > 200, `${token.id} só existe para o site público`);
            assert.match(token.description, /landing|público|site/i, `${token.id} tem de dizer que é pública`);
        } else assert.ok(ms(token.id) <= 200, `${token.id} excede 200 ms`);
    }
    for (const id of ["motion.stagger.step", "motion.stagger.max"]) {
        assert.equal(flat.get(id)?.type, "duration", id);
        assert.ok(ms(id) <= 200, id);
    }
    assert.ok(ms("motion.stagger.step") <= ms("motion.stagger.max"));
});

test("movimento: curvas de saída e de reposicionamento são cubic-bezier válidas e a saída já não é ease-out", () => {
    for (const id of ["motion.easing.enter", "motion.easing.exit", "motion.easing.move"]) {
        const m = /^cubic-bezier\(\s*([\d.-]+)\s*,\s*([\d.-]+)\s*,\s*([\d.-]+)\s*,\s*([\d.-]+)\s*\)$/.exec(String(values.get(id)));
        assert.ok(m, `${id} devia ser cubic-bezier(...)`);
        assert.ok([m[1], m[3]].every(x => x >= 0 && x <= 1), `${id}: x fora de [0, 1]`);
    }
    assert.notEqual(values.get("motion.easing.exit"), "ease-out");
    assert.equal(values.get("motion.easing.exit"), "cubic-bezier(0.4, 0, 1, 1)");
    assert.equal(values.get("motion.easing.move"), "cubic-bezier(0.65, 0, 0.35, 1)");
    assert.notEqual(values.get("motion.easing.exit"), values.get("motion.easing.enter"));
});

test("movimento: deslocamento da app (shift 4 px, abaixo do enter) e escalas de pressão e de diálogo como números", () => {
    assert.equal(px("motion.distance.shift"), 4);
    assert.ok(px("motion.distance.shift") < px("motion.distance.enter"));
    for (const id of ["motion.scale.press", "motion.scale.dialog"]) {
        assert.equal(flat.get(id)?.type, "number", id);
        assert.equal(typeof values.get(id), "number", id);
        assert.ok(values.get(id) >= 0.9 && values.get(id) < 1, `${id} fora do intervalo discreto [0.9, 1[`);
    }
    assert.equal(values.get("motion.scale.press"), 0.98);
    assert.equal(values.get("motion.scale.dialog"), 0.98);
});

test("alvos: size.target = 44, size.target-pointer ≥ 24 (rato), size.target-min = 24 (WCAG 2.5.8) e folga de 8 px entre alvos", () => {
    assert.equal(px("size.target"), 44);
    assert.ok(px("size.target-pointer") >= 24);
    assert.equal(px("size.target-pointer"), 32);
    assert.equal(px("size.target-min"), 24);
    assert.equal(px("space.target-gap"), 8);
    assert.ok(px("size.target-min") <= px("size.target-pointer") && px("size.target-pointer") <= px("size.target"));
});

test("sombras: nenhuma é inset; drawer existe e a elevação semântica resolve para sombras existentes", () => {
    const shadows = [...flat.values()].filter(t => t.type === "shadow");
    assert.ok(shadows.length >= 7, `esperavam-se ≥ 7 sombras, há ${shadows.length}`);
    for (const token of shadows) assert.doesNotMatch(String(values.get(token.id)), /\binset\b/i, token.id);
    assert.equal(values.get("shadow.drawer"), "-12px 0 32px rgb(0 0 0 / 0.34)");
    assert.equal(values.get("elevation.rest"), values.get("shadow.none"));
    assert.equal(values.get("elevation.floating"), values.get("shadow.md"));
    assert.equal(values.get("elevation.modal"), values.get("shadow.dialog"));
    for (const id of ["elevation.rest", "elevation.floating", "elevation.modal"]) assert.match(String(flat.get(id)?.raw), /^\{shadow\./, `${id} devia referenciar uma sombra`);
});

test("gerador: tipo number sai sem unidade em CSS e como Double no WPF; os tokens novos chegam aos destinos", () => {
    const css = read("generated/tokens.css");
    assert.match(css, /--pv-motion-scale-press:\s*0\.98;/);
    assert.match(css, /--pv-motion-duration-press:\s*80ms;/);
    assert.match(css, /--pv-motion-easing-exit:\s*cubic-bezier\(0\.4, 0, 1, 1\);/);
    assert.match(css, /--pv-shadow-drawer:\s*-12px 0 32px rgb\(0 0 0 \/ 0\.34\);/);
    assert.match(css, /--pv-size-target-pointer:\s*32px;/);
    const xaml = read("generated/PocketVaultTokens.xaml");
    assert.match(xaml, /<sys:Double x:Key="PvDs\.Motion\.Scale\.Press">0\.98<\/sys:Double>/);
    assert.match(xaml, /<sys:Double x:Key="PvDs\.Motion\.Scale\.Dialog">0\.98<\/sys:Double>/);
    assert.match(xaml, /<Duration x:Key="PvDs\.Motion\.Duration\.Exit">0:0:0\.120<\/Duration>/);
    assert.match(xaml, /<Duration x:Key="PvDs\.Motion\.Duration\.Attention">0:0:0\.200<\/Duration>/);
    assert.match(xaml, /<sys:Double x:Key="PvDs\.Size\.TargetPointer">32<\/sys:Double>/);
    assert.doesNotMatch(xaml, /Easing|Shadow\.Drawer/, "curvas e sombras continuam a não ser geradas para WPF");
    assert.deepEqual(JSON.parse(read("generated/tokens.json")).tokens["motion.scale.press"], { value: 0.98, type: "number" });
    assert.match(read("generated/extension-tokens.css"), /--pv-motion-duration-exit:\s*120ms;/);
});
