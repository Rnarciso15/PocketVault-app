// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { exportFileName, imageIdsOf, noteToHtml } from "../../src/PocketVault.Web/Client/security/markdown-note-export.js";
import { createMarkdownNoteEditor } from "../../src/PocketVault.Web/Client/security/markdown-note-editor.js";
import { FakeDocument } from "./helpers/fake-dom.js";

// Exportar a nota para HTML estático, autocontido e seguro. Dados sintéticos.

const ID = "0123456789abcdef0123456789abcdef";

test("documento completo com CSP sem scripts, CSS só no próprio ficheiro e título escapado", () => {
    const html = noteToHtml({ title: "Plano <script>alert(1)</script> & \"x\"", markdown: "# Topo\n\ntexto" });
    assert.match(html, /^<!doctype html>\n<html lang="pt-PT">/);
    assert.match(html, /<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src 'none'; base-uri 'none'; form-action 'none'">/);
    assert.match(html, /<title>Plano &lt;script&gt;alert\(1\)&lt;\/script&gt; &amp; &quot;x&quot;<\/title>/);
    assert.match(html, /<style>[^<]+<\/style>/);
    assert.match(html, /<h1>Topo<\/h1>/);
    assert.doesNotMatch(html, /<script|<[^>]*\son[a-z]+=|href="javascript:/i);
});

test("HOSTIL: todo o texto é escapado; ligações só http/https/mailto; nada de HTML do utilizador passa", () => {
    const markdown = "<img src=x onerror=alert(1)>\n\n[a](javascript:alert(1)) [b](https://ok.test/?q=\"><script>) **<b>x</b>**\n\n```\n</code></pre><script>alert(1)</script>\n```\n\n| <i>c</i> | d |\n| --- | --- |\n| [e](data:text/html,x) | f |";
    const html = noteToHtml({ title: "t", markdown });
    const body = html.slice(html.indexOf("<body>"));
    assert.doesNotMatch(body, /<script|<img|<i>|<b>|<[^>]*\son[a-z]+=|href="javascript|href="data/i);
    assert.match(body, /&lt;img src=x onerror=alert\(1\)&gt;/);
    assert.match(body, /<a href="https:\/\/ok.test\/\?q=%22%3E%3Cscript%3E" rel="noopener noreferrer">b<\/a>/);
    assert.match(body, /<pre><code>&lt;\/code&gt;&lt;\/pre&gt;&lt;script&gt;alert\(1\)&lt;\/script&gt;<\/code><\/pre>/);
    assert.match(body, /<th>&lt;i&gt;c&lt;\/i&gt;<\/th>/);
});

test("listas consecutivas formam uma só lista; tarefas, citações, tabelas e títulos H1–H6", () => {
    const html = noteToHtml({ title: "t", markdown: "- a\n- b\n\n1. c\n2. d\n\n- [x] feito\n- [ ] não\n\n> dito\n\n###### seis\n\n---\n\n| A | B |\n| :-: | --: |\n| 1 | 2 |" });
    assert.equal((html.match(/<ul>/g) ?? []).length, 1);
    assert.match(html, /<ul><li>a<\/li><li>b<\/li><\/ul>/);
    assert.match(html, /<ol><li>c<\/li><li>d<\/li><\/ol>/);
    assert.match(html, /<li class="task done">☑ feito<\/li>/);
    assert.match(html, /<blockquote>dito<\/blockquote>/);
    assert.match(html, /<h6>seis<\/h6>/);
    assert.match(html, /<hr>/);
    assert.match(html, /<th class="al-center">A<\/th><th class="al-right">B<\/th>/);
});

test("imagens: sem confirmação ficam um marcador de texto; com confirmação só PNG/JPEG/WebP/GIF viram data:", () => {
    const markdown = `![Recibo <x>](pv-doc:${ID})\n\n![outra](pv-doc:ffffffffffffffffffffffffffffffff)`;
    assert.deepEqual(imageIdsOf(markdown), [ID, "ffffffffffffffffffffffffffffffff"]);
    const without = noteToHtml({ title: "t", markdown });
    assert.match(without, /<p class="image">\[Imagem: Recibo &lt;x&gt;\]<\/p>/);
    assert.doesNotMatch(without, /data:/);
    const images = new Map([[ID, { mediaType: "image/png", base64: "iVBORw0KGgo=" }], ["ffffffffffffffffffffffffffffffff", { mediaType: "image/svg+xml", base64: "PHN2Zz4=" }]]);
    const withImages = noteToHtml({ title: "t", markdown, images });
    assert.match(withImages, /img-src data:;/);
    assert.match(withImages, /<img src="data:image\/png;base64,iVBORw0KGgo=" alt="Recibo &lt;x&gt;">/);
    assert.match(withImages, /\[Imagem: outra\]/, "SVG nunca é embutido (pode ter scripts)");
    assert.equal(noteToHtml({ title: "t", markdown, images: new Map([[ID, { mediaType: "image/png", base64: "a\"b" }]]) }).includes("a\"b"), false, "base64 inválido recusado");
});

test("nome do ficheiro sem carateres perigosos", () => {
    assert.equal(exportFileName("Plano: 2026/11 <final>?"), "Plano 2026 11 final.html");
    assert.equal(exportFileName("   "), "nota.html");
    assert.equal(exportFileName("..\\..\\x"), "x.html");
});

test("Exportar HTML pede confirmação de ficheiro em claro e só então gera o ficheiro localmente", async () => {
    const doc = new FakeDocument();
    const container = doc.createElement("div");
    const textarea = doc.createElement("textarea");
    const live = doc.createElement("div");
    const toolbar = doc.createElement("div");
    const button = doc.createElement("button");
    button.setAttribute("data-markdown-command", "export-html");
    toolbar.append(button);
    const saved = [];
    const editor = createMarkdownNoteEditor({
        textarea, live, toolbar, dialogContainer: container, getTitle: () => "Nota sintética",
        saveFile: async (blob, name) => { saved.push({ name, type: blob.type, text: await blob.text() }); }
    });
    editor.reset("# Olá\n\n**mundo**");
    toolbar.dispatch("click", { target: button });
    const dialog = container.childNodes.find(node => node.tagName === "DIALOG");
    assert.ok(dialog);
    assert.match(dialog.textContent, /não é cifrado/);
    assert.equal(saved.length, 0, "nada é gerado antes de confirmar");
    dialog.querySelector("form").dispatch("submit");
    await new Promise(resolve => setTimeout(resolve, 0));
    assert.equal(saved.length, 1);
    assert.equal(saved[0].name, "Nota sintética.html");
    assert.equal(saved[0].type, "text/html;charset=utf-8");
    assert.match(saved[0].text, /<strong>mundo<\/strong>/);
});

test("o módulo de exportação não faz pedidos de rede nem usa innerHTML", async () => {
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/markdown-note-export.js", import.meta.url), "utf8");
    assert.doesNotMatch(source, /fetch\(|XMLHttpRequest|innerHTML|outerHTML|insertAdjacentHTML|<script/);
});
