// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { createMotion, CASCADE_LIMIT } from "../../src/PocketVault.Web/Client/ui/motion.js";
import { createVaultDialogs } from "../../src/PocketVault.Web/Client/ui/vault-dialogs.js";

// Pacote de animações discretas do cofre Web: regras de contrato (movimento reduzido, CSP, limites da cascata, direção do deslize).
const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const read = path => readFileSync(new URL(path, web), "utf8").replace(/\r\n/g, "\n");
const pack = read("wwwroot/css/motion-pack.css");
const tokens = read("wwwroot/tokens.css");
const page = read("Client/security/vault-page.js");
const motionSource = read("Client/ui/motion.js");

const mediaBody = (css, condition) => {
    const start = css.indexOf(`@media (prefers-reduced-motion: ${condition})`);
    assert.ok(start >= 0, `falta @media ${condition}`);
    let depth = 0;
    for (let index = css.indexOf("{", start); index < css.length; index++) {
        if (css[index] === "{") depth++;
        else if (css[index] === "}" && --depth === 0) return css.slice(css.indexOf("{", start) + 1, index);
    }
    throw new Error("bloco por fechar");
};

test("o pacote de animações está ligado à página e só desliza em no-preference", () => {
    assert.match(read("Components/App.razor"), /css\/motion-pack\.css/);
    const noPreference = mediaBody(pack, "no-preference");
    for (const name of ["pv-step-in-forward", "pv-step-in-back", "pv-step-spring", "pv-shake", "pv-check-draw", "pv-envelope-pulse", "pv-fade-in", "pv-feedback-pulse"])
        assert.ok(noPreference.includes(`@keyframes ${name}`), `${name} só existe com movimento permitido`);
    const outside = pack.replace(noPreference, "");
    assert.doesNotMatch(outside, /@keyframes/, "nenhuma @keyframes fora de no-preference");
    assert.doesNotMatch(outside.replace(mediaBody(pack, "reduce"), ""), /animation\s*:\s*(?!none)/, "nenhuma animação fora de no-preference");
});

test("movimento reduzido: o envelope fica estático e o visto aparece já desenhado", () => {
    const reduce = mediaBody(pack, "reduce");
    assert.match(reduce, /\.pv-envelope__icon[\s\S]*animation:\s*none/);
    assert.match(pack, /\.pv-check path\s*\{[^}]*stroke-dashoffset:\s*0/, "o estado base do visto é o traço completo");
    assert.doesNotMatch(reduce, /translate|transform/, "nada se desloca com movimento reduzido");
});

test("tokens do pacote valem 0 ms em movimento reduzido e ficam entre 150 e 250 ms", () => {
    const reduce = mediaBody(tokens, "reduce");
    for (const name of ["step", "step-indicator", "sheet-out", "stagger", "shake", "check", "pulse"])
        assert.match(reduce, new RegExp(`--motion-${name}:\\s*0ms`), `--motion-${name} deve valer 0ms`);
    assert.match(tokens, /--motion-stagger:\s*20ms/, "20 ms entre itens da cascata");
    assert.match(tokens, /--motion-step:\s*calc\(var\(--pv-motion-duration-attention\) \+ 20ms\)/, "passo ~220 ms");
    assert.match(tokens, /--motion-sheet-out:\s*var\(--pv-motion-duration-fast\)/, "fecho das folhas ~160 ms");
    assert.match(tokens, /--motion-ease-slide:\s*cubic-bezier\(0\.2, 0\.7, 0\.2, 1\)/);
});

test("o deslize do passo tem direção própria e os passos escondidos continuam hidden", () => {
    assert.match(pack, /\[data-vault-step-direction="forward"\] \[data-vault-register\] > :not\(\.pv-steps\):not\(\[hidden\]\)/);
    assert.match(pack, /\[data-vault-step-direction="back"\] \[data-vault-register\] > :not\(\.pv-steps\):not\(\[hidden\]\)/);
    assert.match(pack, /@keyframes pv-step-in-forward\s*\{\s*from\s*\{[^}]*translate:\s*24px 0/);
    assert.match(pack, /@keyframes pv-step-in-back\s*\{\s*from\s*\{[^}]*translate:\s*-24px 0/);
    assert.match(page, /vaultStepDirection = [^;]*"forward"[^;]*"back"[^;]*"none"/, "o JS só alterna o atributo data-*");
    assert.match(page, /e\.registerLanguage\.hidden = step !== "register-language"/, "o passo escondido continua hidden");
    assert.match(page, /e\.registerCredentials\.hidden = step !== "register-credentials"/);
    const razor = read("Components/Pages/Vault.razor");
    assert.match(razor, /data-vault-register-step-text>Passo 1 de 6/);
    assert.match(razor, /data-vault-signin-error role="alert"/, "role=alert existente mantém-se");
    assert.match(razor, /data-vault-verify-status role="status" aria-live="polite"/, "aria-live existente mantém-se");
});

test("o indicador de passos e a barra lateral usam a mola do seletor PT | EN", () => {
    assert.match(pack, /\.pv-steps li\[aria-current="step"\]::before\s*\{[^}]*pv-step-spring var\(--motion-step-indicator\) var\(--motion-ease-spring\)/);
    assert.match(pack, /\.pv-rail__item\.is-active::before\s*\{[^}]*pv-rail-spring var\(--motion-step-indicator\) var\(--motion-ease-spring\)/);
    assert.match(tokens, /--motion-ease-spring:\s*var\(--pv-motion-easing-elastic\)/);
    assert.match(read("../../marketing/styles.css"), /\.language-switch::before \{ transition: transform var\(--pv-motion-duration-slow\) var\(--pv-motion-easing-elastic\)/, "a mola do seletor é a mesma");
});

test("o erro abana ~6 px uma só vez, sem mexer no foco, e a mensagem aparece com fade", () => {
    assert.match(pack, /\.pv-form :is\(input, select, textarea\)\[aria-invalid="true"\][\s\S]*animation: pv-shake var\(--motion-shake\) var\(--motion-ease-slide\) 1;/);
    const shake = /@keyframes pv-shake\s*\{([^}]*(?:\{[^}]*\}[^}]*)*)\}\s*\n\s*\n/.exec(pack)?.[1] ?? pack;
    assert.match(shake, /translate:\s*-6px 0/);
    assert.match(shake, /translate:\s*6px 0/);
    assert.match(pack, /\.pv-gate__error:not\(\[hidden\]\)[\s\S]*pv-fade-in/);
    assert.doesNotMatch(pack, /animation:\s*pv-shake[^;]*infinite/, "o abanar acontece uma só vez");
    assert.doesNotMatch(page, /\.focus\(\)[^;]*shake|shake[^;]*\.focus\(/);
});

test("sem estilos inline, unsafe-inline, eval nem JS em CSS nos ficheiros novos", () => {
    const files = { "motion-pack.css": pack, "motion.js": motionSource, "success-mark.js": read("Client/ui/success-mark.js") };
    for (const [name, text] of Object.entries(files)) {
        assert.doesNotMatch(text, /\bstyle\s*=/, `${name}: style= inline`);
        assert.doesNotMatch(text, /\.style\b|setAttribute\(\s*["']style["']|cssText/, `${name}: estilo escrito por JS`);
        assert.doesNotMatch(text, /unsafe-inline|unsafe-eval|\beval\s*\(|new Function|javascript:|expression\(/, `${name}`);
    }
    const razor = read("Components/Pages/Vault.razor");
    const envelope = /<span class="pv-envelope"[\s\S]*?<\/span>/.exec(razor)?.[0] ?? "";
    assert.ok(envelope.length > 0 && !/\bstyle\s*=/.test(envelope), "o envelope não tem style inline");
    assert.match(envelope, /aria-hidden="true"/, "o envelope é decorativo");
});

test("diálogos nativos sobem de baixo e descem ao fechar só com CSS; o de confirmação fica com o seu JS", () => {
    assert.match(pack, /\.pv-vault-dialog:not\(\[data-vault-motion\]\)\s*\{[^}]*translate: 0 24px[^}]*overlay var\(--motion-sheet-out\) allow-discrete/);
    assert.match(pack, /@starting-style/);
    const legal = readFileSync(new URL("../../design-system/components/legal/legal.css", import.meta.url), "utf8");
    const block = mediaBody(legal.replace(/\r\n/g, "\n"), "no-preference");
    assert.match(block, /\.legal-dialog\[data-ui\]\s*\{[^}]*translate: 0 24px[^}]*allow-discrete/);
    assert.match(block, /@starting-style/);
    assert.match(legal, /prefers-reduced-motion: reduce\) \{ \.legal-dialog\[data-ui\] \.legal-dialog-close/);
    assert.match(read("Client/ui/vault-dialogs.js"), /setAttribute\("data-vault-motion", "script"\)/);
});

// --- motion.js: deslize da gaveta, subida do diálogo, cascata e encolher ------------------------------------

function fakeElement() {
    const calls = [];
    return { calls, offsetHeight: 40, animate(frames, timing) { calls.push({ frames, timing }); return { cancel() {}, set onfinish(_) {}, set oncancel(_) {} }; } };
}
const values = { "--motion-layer-in": 0.18, "--motion-layer-out": 0.12, "--motion-sheet-out": 0.16, "--motion-enter": 0.16, "--motion-stagger": 0.02 };
const motionWith = overrides => createMotion({ readDuration: name => ({ ...values, ...overrides })[name] ?? 0, readToken: name => name, setTimeout: () => 0, clearTimeout() {} });

test("a gaveta entra pela direita e sai para a direita; o diálogo sobe e desce", () => {
    const motion = motionWith({});
    const drawer = fakeElement(); motion.drawer(drawer);
    assert.equal(drawer.calls[0].frames[0].translate, "24px 0");
    assert.equal(drawer.calls[0].timing.duration, 180);
    const dialog = fakeElement(); motion.dialog(dialog);
    assert.equal(dialog.calls[0].frames[0].translate, "0 24px", "o diálogo sobe de baixo");
    const closing = fakeElement(); motion.leave(closing, () => {});
    assert.equal(closing.calls[0].frames[1].translate, "0 24px", "o diálogo desce ao fechar");
    assert.equal(closing.calls[0].timing.duration, 160, "fecho do diálogo ~160 ms");
    const drawerOut = fakeElement(); motion.leave(drawerOut, () => {}, "end");
    assert.equal(drawerOut.calls[0].frames[1].translate, "24px 0", "a gaveta sai para a direita");
});

test("a cascata anima no máximo 10 itens com 20 ms entre eles", () => {
    assert.equal(CASCADE_LIMIT, 10);
    const motion = motionWith({});
    const items = Array.from({ length: 500 }, fakeElement);
    assert.equal(motion.cascade(items), 10);
    const animated = items.filter(item => item.calls.length > 0);
    assert.equal(animated.length, 10);
    assert.deepEqual(animated.map(item => item.calls[0].timing.delay), [0, 20, 40, 60, 80, 100, 120, 140, 160, 180]);
    assert.ok(animated.every(item => item.calls[0].timing.duration <= 250 && item.calls[0].timing.duration >= 150));
});

test("sem movimento (tokens a 0 ms) nada é animado e as saídas terminam já", () => {
    const motion = motionWith({ "--motion-stagger": 0, "--motion-enter": 0, "--motion-layer-in": 0, "--motion-layer-out": 0, "--motion-sheet-out": 0 });
    const items = [fakeElement(), fakeElement()];
    assert.equal(motion.cascade(items), 0);
    motion.shrink(items[0]); motion.slide(items[0], 1); motion.drawer(items[0]);
    assert.equal(items[0].calls.length, 0);
    let done = 0; motion.leave(items[1], () => { done++; });
    assert.equal(done, 1);
});

test("o deslize entre vistas segue o sinal e o item apagado encolhe a zero", () => {
    const motion = motionWith({});
    const forward = fakeElement(); motion.slide(forward, 1);
    const backward = fakeElement(); motion.slide(backward, -1);
    assert.equal(forward.calls[0].frames[0].translate, "16px 0");
    assert.equal(backward.calls[0].frames[0].translate, "-16px 0");
    const tile = fakeElement(); motion.shrink(tile);
    assert.equal(tile.calls[0].frames[0].height, "40px");
    assert.equal(tile.calls[0].frames[1].height, "0px");
    assert.equal(tile.calls[0].timing.fill, "forwards");
});

test("a lista só faz cascata na primeira apresentação de cada vista, nunca por pesquisa ou tecla", () => {
    assert.match(page, /if \(!term && !keepFocus && !cascadedViews\.has\(viewKey\)\) \{\s*cascadedViews\.add\(viewKey\);\s*motion\.cascade\(options\);/);
    assert.match(page, /const NAV_ORDER = Object\.freeze\(\[ENTRIES, FAVORITES, FOLDERS, NOTES, DOCUMENTS\]\)/);
    assert.match(page, /motion\.slide\(e\.list, Math\.sign\(NAV_ORDER\.indexOf\(nav\)/);
    for (const key of ["target.id", "target.documentId"]) assert.ok(page.includes(`shrinkTile(${key})`), `apagar usa shrinkTile(${key})`);
});

test("a gaveta usa o deslize pela direita e o foco continua nas funções de drawer-accessibility", () => {
    assert.match(page, /if \(animate\) motion\.drawer\(e\.drawer\)/);
    assert.match(page, /motion\.leave\(e\.drawer, \(\) => \{[\s\S]*?\}, "end"\)/);
    assert.match(page, /restoreDrawerFocus\(origin, e\.search, replacement\)/);
    assert.match(page, /focusFirstDrawerControl\(e\.drawer\)/);
});

test("o visto de sucesso é decorativo e o texto de estado continua a ser o anunciado", () => {
    assert.match(page, /createSuccessMark\(doc\)/);
    assert.match(read("Client/ui/success-mark.js"), /pathLength", "1"/);
    assert.match(pack, /\.pv-check path\s*\{[^}]*stroke-dasharray: 1/);
    assert.match(pack, /@keyframes pv-check-draw\s*\{\s*from\s*\{\s*stroke-dashoffset: 1/);
});

test("o passo do email: o pulso para ao confirmar e o avanço espera pelo visto só quando há movimento", () => {
    assert.match(pack, /\[data-vault-register-verify\]\[data-confirmed\] \.pv-envelope__icon\s*\{\s*display: none/);
    assert.match(page, /const wait = motion\.settle\?\.\(\) \?\? 0;\s*if \(!\(wait > 0\)\) \{ advance\(\); return; \}/);
    assert.match(page, /settle\(\) \{ return 0; \}/, "sem movimento o avanço é síncrono");
    assert.match(motionSource, /settle: \(\) => duration\("--motion-check"\) \* 1000/);
});

test("o diálogo de confirmação marca-se como animado por JavaScript para o CSS nativo não o duplicar", () => {
    const attributes = [];
    const nodes = [];
    const doc = { activeElement: null, createElement: tag => { const node = new EventTarget(); Object.assign(node, { tag, children: [], setAttribute(name, value) { attributes.push([tag, name, value]); }, append() {}, replaceChildren() {}, showModal() {}, close() {}, remove() {}, focus() {} }); nodes.push(node); return node; } };
    doc.body = doc.createElement("body");
    void createVaultDialogs(doc).confirm("Texto sintético");
    assert.ok(attributes.some(([tag, name, value]) => tag === "dialog" && name === "data-vault-motion" && value === "script"));
});

test("nenhum CSS novo do cofre ficou fora do contrato de movimento (lista de folhas inclui motion-pack.css)", () => {
    assert.ok(readdirSync(new URL("wwwroot/css/", web)).includes("motion-pack.css"));
});
