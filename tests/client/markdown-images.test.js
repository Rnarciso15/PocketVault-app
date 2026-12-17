// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import {
    MAX_IMAGE_BYTES, MAX_IMAGE_DIMENSION, defaultAlt, fitWithin, imageReference, insertImageReference, parseImageReference, prepareImage, sanitizeAlt, sniffImageType
} from "../../src/PocketVault.Web/Client/ui/markdown-images.js";
import { createLiveView } from "../../src/PocketVault.Web/Client/ui/markdown-live-view.js";
import { createMarkdownNoteEditor } from "../../src/PocketVault.Web/Client/security/markdown-note-editor.js";
import { FakeDocument } from "./helpers/fake-dom.js";

// Imagens nas notas: guardadas como documentos cifrados (formato existente); a nota guarda só ![alt](pv-doc:<id>).

const ID = "0123456789abcdef0123456789abcdef";
const bytes = (...values) => new Uint8Array([...values, ...new Array(16).fill(0)]);
const PNG = bytes(0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a);
const JPEG = bytes(0xff, 0xd8, 0xff, 0xe1);
const GIF = bytes(0x47, 0x49, 0x46, 0x38, 0x39, 0x61);
const WEBP = bytes(0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x45, 0x42, 0x50);
const SVG = new TextEncoder().encode("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>");
const fileOf = (content, type, name = "foto.png") => ({ name, type, size: content.length, arrayBuffer: async () => content.buffer });

test("o tipo vem dos bytes (assinatura), nunca da extensão nem do tipo declarado; SVG e o resto são recusados", () => {
    assert.equal(sniffImageType(PNG), "image/png");
    assert.equal(sniffImageType(JPEG), "image/jpeg");
    assert.equal(sniffImageType(GIF), "image/gif");
    assert.equal(sniffImageType(WEBP), "image/webp");
    assert.equal(sniffImageType(SVG), null);
    assert.equal(sniffImageType(new Uint8Array([0x25, 0x50, 0x44, 0x46])), null, "PDF");
});

test("redimensionar mantém a proporção dentro do máximo; texto alternativo nunca fica vazio", () => {
    assert.deepEqual(fitWithin(5120, 2560, MAX_IMAGE_DIMENSION), { width: 2560, height: 1280 });
    assert.deepEqual(fitWithin(800, 600, MAX_IMAGE_DIMENSION), { width: 800, height: 600 });
    assert.equal(defaultAlt("IMG_2026-11-11 recibo.jpeg"), "IMG_2026-11-11 recibo");
    assert.equal(defaultAlt(""), "Imagem");
    assert.equal(sanitizeAlt("  a [b]\n(c) ` "), "a b (c)");
    assert.equal(sanitizeAlt("   "), "Imagem");
    assert.equal(sanitizeAlt("x".repeat(400)).length, 300);
});

test("referência estável: ![alt](pv-doc:<id>) numa linha própria; só ids de 32 hexadecimais", () => {
    assert.equal(imageReference(ID, "Recibo"), `![Recibo](pv-doc:${ID})`);
    assert.throws(() => imageReference("../x", "a"));
    assert.deepEqual(parseImageReference(`![Recibo](pv-doc:${ID})`), { alt: "Recibo", id: ID });
    assert.equal(parseImageReference(`texto ![a](pv-doc:${ID})`), null);
    assert.equal(parseImageReference("![a](https://rastreio.test/x.png)"), null, "imagens externas nunca são carregadas");
    const state = insertImageReference({ value: "antes depois", selectionStart: 5, selectionEnd: 5 }, ID, "Recibo");
    assert.equal(state.value, `antes\n![Recibo](pv-doc:${ID})\n depois`);
    assert.equal(state.value.slice(state.selectionStart, state.selectionEnd), "Recibo", "o texto alternativo fica selecionado para ser escrito por cima");
});

test("prepareImage: limite de tamanho, tipo pelos bytes, redimensiona e reescreve (sem EXIF) através do codificador", async () => {
    const calls = [];
    const codec = {
        decode: async blob => ({ width: 4000, height: 3000, close() { calls.push("close"); }, source: blob }),
        encode: async (bitmap, size, type) => { calls.push(["encode", size, type]); return { type, size: 1234, reencoded: true }; }
    };
    const result = await prepareImage(fileOf(JPEG, "image/png", "recibo.png"), codec);
    assert.equal(result.blob.reencoded, true);
    assert.equal(result.mediaType, "image/jpeg", "o tipo declarado (png) é ignorado");
    assert.equal(result.alt, "recibo");
    assert.deepEqual(calls[0], ["encode", { width: 2560, height: 1920 }, "image/jpeg"]);
    assert.ok(calls.includes("close"), "o bitmap decifrado é libertado");
    const png = await prepareImage(fileOf(PNG, "image/png"), codec);
    assert.equal(png.mediaType, "image/png");
    const gif = await prepareImage(fileOf(GIF, "image/gif"), codec);
    assert.equal(gif.mediaType, "image/png", "GIF passa a PNG (só o primeiro fotograma)");
    await assert.rejects(prepareImage(fileOf(SVG, "image/svg+xml", "x.svg"), codec), /PNG, JPEG, WebP ou GIF/);
    await assert.rejects(prepareImage({ ...fileOf(PNG, "image/png"), size: MAX_IMAGE_BYTES + 1 }, codec), /10 MB/);
});

test("vista ao vivo: a linha de imagem desenha um canvas depois de decifrar; nunca há <img>, src nem URLs blob:", async () => {
    const doc = new FakeDocument();
    const root = doc.createElement("div");
    const drawn = [];
    const loadImage = async id => ({ id, width: 10, height: 5, close() {} });
    const view = createLiveView({ root, now: () => 0, loadImage, drawImage: (canvas, bitmap) => drawn.push([canvas, bitmap.id]) });
    view.setValue(`texto\n![Recibo](pv-doc:${ID})\n![externa](https://rastreio.test/p.png)`);
    await new Promise(resolve => setTimeout(resolve, 0));
    const line = root.childNodes[1];
    assert.equal(line.textContent, `![Recibo](pv-doc:${ID})`, "o texto da linha continua inteiro");
    const canvas = line.all().find(node => node.tagName === "CANVAS");
    assert.ok(canvas);
    assert.equal(canvas.getAttribute("contenteditable"), "false");
    assert.equal(canvas.getAttribute("role"), "img");
    assert.equal(canvas.getAttribute("aria-label"), "Recibo");
    assert.deepEqual(drawn.map(([, id]) => id), [ID]);
    const all = root.all().filter(node => node.nodeType === 1);
    assert.equal(all.some(node => node.tagName === "IMG" || node.hasAttribute("src")), false);
    assert.equal(root.childNodes[2].all().some(node => node.tagName === "CANVAS"), false, "imagens externas não são carregadas");
    assert.equal(view.getMarkdown(), `texto\n![Recibo](pv-doc:${ID})\n![externa](https://rastreio.test/p.png)`);
});

test("editor: colar uma imagem cifra-a pelo armazenamento de documentos e insere a referência num só passo", async () => {
    const doc = new FakeDocument();
    const saved = [];
    const imageStore = {
        save: async (blob, name) => { saved.push({ blob, name }); return ID; },
        read: async () => { throw new Error("não usado"); }
    };
    const codec = { decode: async () => ({ width: 10, height: 10, close() {} }), encode: async (_, __, type) => ({ type, size: 10 }) };
    const textarea = doc.createElement("textarea");
    const live = doc.createElement("div");
    const toolbar = doc.createElement("div");
    const announceElement = doc.createElement("p");
    const editor = createMarkdownNoteEditor({ textarea, live, toolbar, announceElement, imageStore, imageCodec: codec });
    editor.reset("antes");
    editor.setSelection(5);
    const file = fileOf(PNG, "image/png", "colada.png");
    const event = live.dispatch("paste", { clipboardData: { getData: () => "", files: [file], items: [{ kind: "file", type: "image/png", getAsFile: () => file }] } });
    assert.equal(event.defaultPrevented, true);
    await editor.whenIdle();
    assert.equal(saved.length, 1);
    assert.equal(saved[0].blob.type, "image/png");
    assert.equal(editor.getValue(), `antes\n![colada](pv-doc:${ID})`);
    editor.undo();
    assert.equal(editor.getValue(), "antes");
});

test("o código das imagens não cria URLs blob:, <img> nem pedidos externos", async () => {
    for (const path of ["ui/markdown-images.js", "ui/markdown-live-view.js"]) {
        const source = await readFile(new URL(`../../src/PocketVault.Web/Client/${path}`, import.meta.url), "utf8");
        assert.doesNotMatch(source, /createObjectURL|createElement\(["']img|fetch\(|XMLHttpRequest|\.src\s*=/, path);
    }
});

test("sem armazenamento de imagens (cofre local sem conta): botão desativado com explicação e colar não dá erro genérico", async () => {
    const doc = new FakeDocument();
    const textarea = doc.createElement("textarea");
    const live = doc.createElement("div");
    const toolbar = doc.createElement("div");
    const button = doc.createElement("button");
    button.setAttribute("data-markdown-command", "image");
    button.setAttribute("aria-label", "Inserir imagem");
    toolbar.append(button);
    const announceElement = doc.createElement("p");
    const reason = "As imagens exigem uma conta Pro Cloud; o cofre local não as guarda.";
    const editor = createMarkdownNoteEditor({ textarea, live, toolbar, announceElement, imagesUnavailableReason: reason });
    editor.reset("antes");
    assert.equal(button.disabled, true);
    const file = fileOf(PNG, "image/png", "colada.png");
    const event = live.dispatch("paste", { clipboardData: { getData: () => "", files: [file], items: [{ kind: "file", type: "image/png", getAsFile: () => file }] } });
    assert.equal(event.defaultPrevented, true);
    await Promise.resolve();
    assert.equal(announceElement.textContent, reason);
    assert.equal(editor.getValue(), "antes");
});
