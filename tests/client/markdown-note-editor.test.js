// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { countStats, createMarkdownNoteEditor, parseMarkdown, renderMarkdownPreview, safeLink, shortcutFor } from "../../src/PocketVault.Web/Client/security/markdown-note-editor.js";
import { FakeDocument } from "./helpers/fake-dom.js";

// --- Leitura (painel de leitura da nota): continua a ser DOM seguro ------------------------------------------------------

test("o modelo de leitura reconhece os blocos sem normalizar a origem", () => {
    const markdown = "# Heading\n\n- [ ] task\n1. item\n> quote\n\n```csharp\nvar x = 1;\n```";
    assert.deepEqual(parseMarkdown(markdown).map(block => block.type), ["heading", "task", "ordered", "quote", "code"]);
    assert.equal(parseMarkdown(markdown).at(-1).language, "csharp");
});

test("HTML bruto e esquemas de URL perigosos ficam literais na leitura; mailto é aceite", () => {
    const blocks = parseMarkdown("<img src=x onerror=alert(1)>\n\n[open](javascript:alert(1))");
    assert.deepEqual(blocks[0].inlines, [{ type: "text", text: "<img src=x onerror=alert(1)>" }]);
    assert.equal(blocks[1].inlines.some(inline => inline.type === "link"), false);
    assert.equal(safeLink("https://example.invalid"), "https://example.invalid/");
    assert.equal(safeLink("mailto:alguem@example.invalid"), "mailto:alguem@example.invalid");
    for (const hostile of ["data:text/html,hello", "javascript:alert(1)", "https://user:password@example.invalid", "vbscript:x", "file:///c:/x"]) assert.equal(safeLink(hostile), null, hostile);
});

test("a leitura constrói nós inertes e só cria ligações para URLs seguros", () => {
    const doc = new FakeDocument();
    const target = doc.createElement("div");
    renderMarkdownPreview(target, "<img src=x onerror=alert(1)>\n\n[site](https://example.invalid) [bad](javascript:alert(1))", doc);
    const nodes = target.all();
    assert.equal(nodes.some(node => node.tagName === "IMG"), false);
    const links = nodes.filter(node => node.tagName === "A");
    assert.equal(links.length, 1);
    assert.equal(links[0].rel, "noopener noreferrer");
    assert.ok(nodes.some(node => node.nodeType === 3 && node.data.includes("<img src=x")));
});

// --- Atalhos --------------------------------------------------------------------------------------------------------------

const key = (keyName, extra = {}) => ({ key: keyName, code: "", ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, ...extra });

test("atalhos de formatação: Ctrl/Cmd+B, I, K, E; Ctrl+Shift+X", () => {
    assert.deepEqual(shortcutFor(key("b", { ctrlKey: true })), { command: "bold" });
    assert.deepEqual(shortcutFor(key("B", { metaKey: true })), { command: "bold" });
    assert.deepEqual(shortcutFor(key("i", { ctrlKey: true })), { command: "italic" });
    assert.deepEqual(shortcutFor(key("k", { ctrlKey: true })), { command: "link" });
    assert.deepEqual(shortcutFor(key("e", { ctrlKey: true })), { command: "inline-code" });
    assert.deepEqual(shortcutFor(key("X", { ctrlKey: true, shiftKey: true })), { command: "strike" });
});

test("atalhos de bloco usam event.code para dígitos com Shift (a tecla muda com o teclado)", () => {
    assert.deepEqual(shortcutFor(key("&", { ctrlKey: true, shiftKey: true, code: "Digit7" })), { command: "ordered" });
    assert.deepEqual(shortcutFor(key("/", { ctrlKey: true, shiftKey: true, code: "Digit7" })), { command: "ordered" });
    assert.deepEqual(shortcutFor(key("(", { ctrlKey: true, shiftKey: true, code: "Digit8" })), { command: "bullet" });
    assert.deepEqual(shortcutFor(key(")", { ctrlKey: true, shiftKey: true, code: "Digit9" })), { command: "task" });
    assert.deepEqual(shortcutFor(key(">", { ctrlKey: true, shiftKey: true, code: "Period" })), { command: "quote" });
    assert.deepEqual(shortcutFor(key("!", { ctrlKey: true, shiftKey: true, code: "Digit1" })), { command: "heading", level: 1 });
    assert.deepEqual(shortcutFor(key("#", { metaKey: true, shiftKey: true, code: "Digit3" })), { command: "heading", level: 3 });
});

test("títulos em Ctrl+Shift+1 a 6 (event.code); Ctrl+Alt+dígito nunca é atalho (AltGr escreve @, £, {, } no teclado PT)", () => {
    for (let level = 1; level <= 6; level++)
        assert.deepEqual(shortcutFor(key("#", { ctrlKey: true, shiftKey: true, code: `Digit${level}` })), { command: "heading", level });
    assert.equal(shortcutFor(key("0", { ctrlKey: true, shiftKey: true, code: "Digit0" })), null, "«Texto» no menu é o equivalente de parágrafo");
    for (const digit of "0123456")
        assert.equal(shortcutFor(key(digit, { ctrlKey: true, altKey: true, code: `Digit${digit}` })), null, `Ctrl+Alt+${digit}`);
    assert.equal(shortcutFor(key("@", { ctrlKey: true, altKey: true, code: "Digit2" })), null, "AltGr+2 no teclado PT-PT escreve @");
    assert.equal(shortcutFor(key("£", { ctrlKey: true, altKey: true, code: "Digit3" })), null);
    assert.equal(shortcutFor(key("b", { ctrlKey: true, altKey: true })), null, "AltGr+B não é negrito");
});

test("desfazer e refazer, Markdown cru; Ctrl+S, teclas soltas e composição ficam de fora", () => {
    assert.deepEqual(shortcutFor(key("z", { ctrlKey: true })), { command: "undo" });
    assert.deepEqual(shortcutFor(key("Z", { ctrlKey: true, shiftKey: true })), { command: "redo" });
    assert.deepEqual(shortcutFor(key("y", { metaKey: true })), { command: "redo" });
    assert.deepEqual(shortcutFor(key("M", { altKey: true, shiftKey: true, code: "KeyM" })), { command: "raw" });
    assert.equal(shortcutFor(key("s", { ctrlKey: true })), null);
    assert.equal(shortcutFor(key("b")), null);
    assert.equal(shortcutFor(key("Dead", { ctrlKey: true })), null);
    assert.equal(shortcutFor({ ...key("b", { ctrlKey: true }), isComposing: true }), null);
    assert.equal(shortcutFor({ ...key("b", { ctrlKey: true }), keyCode: 229 }), null);
});

test("estatísticas: palavras por letras/dígitos e carateres por pontos de código, singular e plural", () => {
    assert.equal(countStats(""), "0 palavras · 0 caracteres");
    assert.equal(countStats("olá"), "1 palavra · 3 caracteres");
    assert.equal(countStats("um **dois** 🙂 três-quatro 3,5 it's"), "6 palavras · 34 caracteres");
    assert.equal(countStats("🙂"), "0 palavras · 1 caractere");
});

// --- O editor --------------------------------------------------------------------------------------------------------------

const COMMANDS = ["bold", "italic", "strike", "inline-code", "bullet", "ordered", "task", "quote", "link", "code", "rule", "undo", "redo", "raw"];

function setup(markdown = "", { supported = true } = {}) {
    const doc = new FakeDocument();
    if (!supported) delete doc.defaultView.InputEvent;
    const textarea = doc.createElement("textarea");
    const live = doc.createElement("div");
    const toolbar = doc.createElement("div");
    const buttons = {};
    for (const name of COMMANDS) {
        const button = doc.createElement("button");
        button.setAttribute("data-markdown-command", name);
        button.setAttribute("aria-label", `Rótulo ${name}`);
        toolbar.append(button);
        buttons[name] = button;
    }
    const headingSelect = doc.createElement("select");
    headingSelect.setAttribute("data-vault-note-heading", "");
    const languageSelect = doc.createElement("select");
    languageSelect.value = "csharp";
    toolbar.append(headingSelect, languageSelect);
    const announceElement = doc.createElement("p");
    const statsElement = doc.createElement("p");
    const changes = [];
    const modes = [];
    const editor = createMarkdownNoteEditor({ textarea, live, toolbar, headingSelect, languageSelect, announceElement, statsElement,
        onChange: value => changes.push(value), onModeChange: raw => modes.push(raw) });
    editor.reset(markdown);
    const view = { select: (start, end = start) => editor.setSelection(start, end) };
    const press = (extra, target = live) => target.dispatch("keydown", { ...key("", {}), ...extra });
    const click = name => toolbar.dispatch("click", { target: buttons[name] });
    return { doc, textarea, live, toolbar, buttons, headingSelect, announceElement, statsElement, changes, modes, editor, view, press, click };
}
const flush = () => new Promise(resolve => setTimeout(resolve, 0));

test("com o editor ao vivo suportado, a textarea fica escondida e o painel visível, com a nota intacta", () => {
    const { textarea, live, editor } = setup("# Título\n\ntexto");
    assert.equal(textarea.hidden, true);
    assert.equal(live.hidden, false);
    assert.equal(editor.getValue(), "# Título\n\ntexto");
    assert.equal(editor.isRaw(), false);
});

test("sem suporte do browser a textarea simples fica ativa e nada se perde", () => {
    const { textarea, live, editor, buttons, changes } = setup("texto", { supported: false });
    assert.equal(editor.isRaw(), true);
    assert.equal(textarea.hidden, false);
    assert.equal(live.hidden, true);
    assert.equal(textarea.value, "texto");
    assert.equal(buttons.bold.disabled, true);
    assert.equal(buttons.raw.disabled, true, "não há para onde voltar");
    textarea.value = "texto novo";
    textarea.dispatch("input");
    assert.equal(editor.getValue(), "texto novo");
    assert.equal(changes.at(-1), "texto novo");
});

test("Ctrl+B embrulha a seleção, cancela o evento e não deixa o atalho subir ao documento", () => {
    const ctx = setup("um dois três");
    ctx.view.select(3, 7);
    const event = ctx.press(key("b", { ctrlKey: true }));
    assert.equal(ctx.editor.getValue(), "um **dois** três");
    assert.equal(event.defaultPrevented, true);
    assert.equal(event.stopped, true);
    assert.equal(ctx.changes.at(-1), "um **dois** três");
});

test("Ctrl+S não é capturado: segue para o gestor global que guarda a nota", () => {
    const ctx = setup("texto");
    const event = ctx.press(key("s", { ctrlKey: true }));
    assert.equal(event.defaultPrevented, false);
    assert.equal(event.stopped, undefined);
});

test("Ctrl+Z e Ctrl+Y usam a pilha própria; Ctrl+Shift+Z também refaz", () => {
    const ctx = setup("um");
    ctx.view.select(2);
    ctx.press(key("b", { ctrlKey: true }));
    assert.equal(ctx.editor.getValue(), "**um**");
    ctx.press(key("z", { ctrlKey: true }));
    assert.equal(ctx.editor.getValue(), "um");
    ctx.press(key("y", { ctrlKey: true }));
    assert.equal(ctx.editor.getValue(), "**um**");
    ctx.press(key("z", { ctrlKey: true }));
    ctx.press(key("Z", { ctrlKey: true, shiftKey: true }));
    assert.equal(ctx.editor.getValue(), "**um**");
});

test("Tab numa linha de lista indenta; fora de listas não é capturado (WCAG 2.1.2) e Shift+Tab sem indentação também não", () => {
    const ctx = setup("- item\n\ntexto");
    ctx.view.select(3);
    const indented = ctx.press(key("Tab"));
    assert.equal(indented.defaultPrevented, true);
    assert.equal(ctx.editor.getValue(), "  - item\n\ntexto");
    ctx.view.select(5);
    const outdent = ctx.press(key("Tab", { shiftKey: true }));
    assert.equal(outdent.defaultPrevented, true);
    assert.equal(ctx.editor.getValue(), "- item\n\ntexto");
    assert.equal(ctx.press(key("Tab", { shiftKey: true })).defaultPrevented, false, "item já sem indentação");
    ctx.view.select(ctx.editor.getValue().length);
    assert.equal(ctx.press(key("Tab")).defaultPrevented, false, "fora de listas o foco anda");
    assert.equal(ctx.press(key("Tab", { ctrlKey: true })).defaultPrevented, false);
});

test("Escape devolve o foco à barra de formatação e não fecha o painel da nota", () => {
    const ctx = setup("- item");
    ctx.view.select(3);
    const event = ctx.press(key("Escape"));
    assert.equal(event.defaultPrevented, true);
    assert.equal(event.stopped, true);
    assert.strictEqual(ctx.doc.activeElement, ctx.buttons.bold);
});

test("durante a composição de um IME os atalhos, o Tab e o Escape não atuam", () => {
    const ctx = setup("- item");
    ctx.view.select(3);
    for (const extra of [{ ...key("Tab"), isComposing: true }, { ...key("b", { ctrlKey: true }), isComposing: true }, { ...key("Escape"), keyCode: 229 }]) {
        const event = ctx.press(extra);
        assert.equal(event.defaultPrevented, false);
    }
    assert.equal(ctx.editor.getValue(), "- item");
});

test("Ctrl+Enter alterna a tarefa da linha do cursor", () => {
    const ctx = setup("- [ ] a\n- [x] b");
    ctx.view.select(9);
    assert.equal(ctx.press(key("Enter", { ctrlKey: true })).defaultPrevented, true);
    assert.equal(ctx.editor.getValue(), "- [ ] a\n- [ ] b");
});

test("os botões da barra aplicam o comando e mantêm o rótulo acessível constante com aria-pressed a mudar", () => {
    const ctx = setup("um dois");
    ctx.view.select(3, 7);
    const label = ctx.buttons.bold.getAttribute("aria-label");
    ctx.click("bold");
    assert.equal(ctx.editor.getValue(), "um **dois**");
    assert.equal(ctx.buttons.bold.getAttribute("aria-pressed"), "true");
    assert.equal(ctx.buttons.italic.getAttribute("aria-pressed"), "false");
    assert.equal(ctx.buttons.bold.getAttribute("aria-label"), label, "o nome nunca muda");
    ctx.click("bold");
    assert.equal(ctx.editor.getValue(), "um dois");
    assert.equal(ctx.buttons.bold.getAttribute("aria-pressed"), "false");
    ctx.view.select(0);
    ctx.click("bullet");
    assert.equal(ctx.editor.getValue(), "- um dois");
    assert.equal(ctx.buttons.bullet.getAttribute("aria-pressed"), "true");
    ctx.click("task");
    assert.equal(ctx.editor.getValue(), "- [ ] um dois");
    assert.equal(ctx.buttons.bullet.getAttribute("aria-pressed"), "false");
    assert.equal(ctx.buttons.task.getAttribute("aria-pressed"), "true");
});

test("o menu de títulos reflete o nível da linha e «Texto» remove o título", () => {
    const ctx = setup("texto");
    ctx.view.select(2);
    ctx.headingSelect.value = "2";
    ctx.headingSelect.dispatch("change");
    assert.equal(ctx.editor.getValue(), "## texto");
    assert.equal(ctx.headingSelect.value, "2");
    ctx.headingSelect.value = "";
    ctx.headingSelect.dispatch("change");
    assert.equal(ctx.editor.getValue(), "texto");
    assert.equal(ctx.headingSelect.value, "");
});

test("o bloco de código usa a linguagem escolhida e as inserções funcionam", () => {
    const ctx = setup("x");
    ctx.view.select(1);
    ctx.click("code");
    assert.equal(ctx.editor.getValue(), "x\n```csharp\n\n```");
    ctx.view.select(0);
    ctx.click("rule");
    assert.match(ctx.editor.getValue(), /^---\n/);
});

test("desfazer e refazer da barra ficam desativados sem histórico e o reset apaga o histórico", () => {
    const ctx = setup("a");
    assert.equal(ctx.buttons.undo.disabled, true);
    assert.equal(ctx.buttons.redo.disabled, true);
    ctx.view.select(1);
    ctx.click("bold");
    assert.equal(ctx.buttons.undo.disabled, false);
    ctx.click("undo");
    assert.equal(ctx.buttons.redo.disabled, false);
    assert.equal(ctx.editor.getValue(), "a");
    ctx.editor.reset("novo");
    assert.equal(ctx.buttons.undo.disabled, true);
    assert.equal(ctx.buttons.redo.disabled, true);
});

test("«Ver Markdown» alterna para a textarea com o mesmo texto e volta, anunciando e sem perder a seleção", async () => {
    const ctx = setup("um **dois**");
    ctx.view.select(3, 11);
    ctx.click("raw");
    assert.equal(ctx.editor.isRaw(), true);
    assert.equal(ctx.textarea.hidden, false);
    assert.equal(ctx.live.hidden, true);
    assert.equal(ctx.textarea.value, "um **dois**");
    assert.deepEqual([ctx.textarea.selectionStart, ctx.textarea.selectionEnd], [3, 11]);
    assert.equal(ctx.buttons.raw.getAttribute("aria-pressed"), "true");
    assert.equal(ctx.buttons.bold.disabled, true);
    assert.equal(ctx.buttons.raw.disabled, false);
    await flush();
    assert.match(ctx.announceElement.textContent, /Markdown cru/);
    ctx.textarea.value = "um **dois** corrigido";
    ctx.textarea.dispatch("input");
    assert.equal(ctx.editor.getValue(), "um **dois** corrigido");
    assert.equal(ctx.changes.at(-1), "um **dois** corrigido");
    ctx.press(key("M", { altKey: true, shiftKey: true, code: "KeyM" }), ctx.textarea);
    assert.equal(ctx.editor.isRaw(), false);
    assert.equal(ctx.live.hidden, false);
    assert.equal(ctx.buttons.raw.getAttribute("aria-pressed"), "false");
    assert.equal(ctx.editor.getValue(), "um **dois** corrigido");
    assert.deepEqual(ctx.modes, [true, false]);
});

test("voltar ao modo ao vivo preserva os fins de linha CRLF originais", () => {
    const ctx = setup("a\r\nb\r\nc");
    ctx.click("raw");
    ctx.textarea.value = "a\nB\nc";
    ctx.textarea.setSelectionRange(3, 3);
    ctx.click("raw");
    assert.equal(ctx.editor.getValue(), "a\r\nB\r\nc");
});

test("se o desenho falhar, o editor cai para o texto cru com o conteúdo completo e avisa", async () => {
    const ctx = setup("um *a");
    ctx.view.select(5);
    const original = ctx.doc.createElement.bind(ctx.doc);
    ctx.doc.createElement = () => { throw new Error("falha simulada"); };
    ctx.live.dispatch("beforeinput", { inputType: "insertText", data: "*", isComposing: false, getTargetRanges: () => [] });
    ctx.doc.createElement = original;
    assert.equal(ctx.editor.isRaw(), true);
    assert.equal(ctx.textarea.value, "um *a*");
    assert.equal(ctx.textarea.hidden, false);
    await flush();
    assert.match(ctx.announceElement.textContent, /intacta/);
});

test("uma nota maior do que o limite de linhas abre em texto cru sem perder nada", () => {
    const big = "x\n".repeat(20001);
    const ctx = setup(big);
    assert.equal(ctx.editor.isRaw(), true);
    assert.equal(ctx.textarea.value, big);
    assert.equal(ctx.editor.getValue(), big);
});

test("as estatísticas acompanham a escrita", () => {
    const ctx = setup("um dois");
    assert.equal(ctx.statsElement.textContent, "2 palavras · 7 caracteres");
    ctx.view.select(7);
    ctx.live.dispatch("beforeinput", { inputType: "insertText", data: " três", isComposing: false, getTargetRanges: () => [] });
    assert.equal(ctx.statsElement.textContent, "3 palavras · 12 caracteres");
});

test("setDisabled desliga a edição e a textarea", () => {
    const ctx = setup("um");
    ctx.editor.setDisabled(true);
    assert.equal(ctx.live.getAttribute("contenteditable"), "false");
    assert.equal(ctx.textarea.disabled, true);
    ctx.editor.setDisabled(false);
    assert.notEqual(ctx.live.getAttribute("contenteditable"), "false");
    assert.equal(ctx.textarea.disabled, false);
});

test("dispose apaga o conteúdo em memória", () => {
    const ctx = setup("segredo sintético");
    ctx.editor.dispose();
    assert.equal(ctx.textarea.value, "");
    assert.equal(ctx.editor.getValue(), "");
    assert.equal(ctx.live.childNodes.length, 0);
});
