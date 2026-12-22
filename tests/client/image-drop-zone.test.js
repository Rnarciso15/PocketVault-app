// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Zona de carregar imagens (2026-11-25): validação no cliente, estados, teclado, arrastar e largar, pré-visualização em
// canvas sem blob:/data: e contratos de CSS (só tokens, movimento só em no-preference, alvos de 44 px).
import { expandAccountPanels } from "./account-markup.js";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { FakeDocument } from "./helpers/fake-dom.js";
import { checkImageBasics, drawPreview, formatMegabytes, inspectImage, messagesFor, mountImageDropZone } from "../../src/PocketVault.Web/Client/ui/image-drop-zone.js";
import { openImageDialog } from "../../src/PocketVault.Web/Client/ui/markdown-dialogs.js";

const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const read = path => readFileSync(new URL(path, web), "utf8").replace(/\r\n/g, "\n");
const tick = async () => { for (let i = 0; i < 8; i++) await new Promise(resolve => setTimeout(resolve, 0)); };
const PNG = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
const JPEG = [0xff, 0xd8, 0xff, 0xe0];
const file = ({ type = "image/png", size = 4096, name = "retrato.png", bytes = PNG } = {}) =>
    ({ type, size, name, slice: () => ({ arrayBuffer: async () => new Uint8Array(bytes).buffer }) });
const bitmapOf = (width, height) => { const bitmap = { width, height, closed: false, close() { this.closed = true; } }; return bitmap; };

function setup(options = {}, { bitmap = bitmapOf(400, 300) } = {}) {
    const doc = new FakeDocument();
    doc.defaultView.createImageBitmap = async () => bitmap;
    const host = doc.createElement("div");
    const confirmed = [];
    const zone = mountImageDropZone(doc, host, { onConfirm: async chosen => { confirmed.push(chosen); }, ...options });
    const q = selector => host.querySelector(selector);
    return { doc, host, zone, confirmed, bitmap, q };
}

// --- validação ----------------------------------------------------------------------------------------------------
test("tipo, tamanho e ficheiro vazio são recusados com mensagem clara em pt-PT informal", () => {
    const base = { types: ["image/jpeg", "image/png"], maxBytes: 2 * 1024 * 1024 };
    assert.deepEqual(checkImageBasics(file(), base), { ok: true });
    assert.equal(checkImageBasics(file({ type: "image/gif" }), base).code, "type");
    assert.equal(checkImageBasics(file({ type: "image/svg+xml" }), base).code, "type");
    assert.equal(checkImageBasics(file({ size: 0 }), base).code, "empty");
    assert.equal(checkImageBasics(file({ size: 2 * 1024 * 1024 + 1 }), base).code, "size");
    assert.equal(checkImageBasics(null, base).code, "unreadable");
    assert.match(checkImageBasics(file({ type: "image/gif" }), base).message, /Só aceitamos JPEG ou PNG\. Escolhe outra imagem\./);
    assert.match(checkImageBasics(file({ size: 3 * 1024 * 1024 }), base).message, /3 MB e o máximo é 2 MB\. Escolhe uma mais pequena\./);
    for (const code of ["multiple", "empty", "type", "size", "small", "large", "unreadable"])
        assert.doesNotMatch(messagesFor(code), /\b(você|queira|por favor|Seleccione|ecrã|pixel)\b/i, code);
    assert.match(messagesFor("small", { minSide: 64 }), /64 × 64 píxeis/);
});

test("a assinatura dos bytes manda: um .png que é outra coisa, ou um tipo falso, não passa", async () => {
    const win = { createImageBitmap: async () => bitmapOf(200, 200) };
    assert.equal((await inspectImage(file({ bytes: [0x3c, 0x73, 0x76, 0x67, 0x20, 0x78] }), win)).code, "type");
    assert.equal((await inspectImage(file({ type: "image/jpeg", bytes: PNG }), win, { types: ["image/jpeg"] })).code, "type");
    assert.equal((await inspectImage(file({ type: "image/jpeg", bytes: JPEG }), win)).ok, true);
});

test("dimensões: pequena e grande de mais são recusadas e o bitmap é libertado; a boa devolve-o", async () => {
    const options = { minSide: 64, maxSide: 8000 };
    for (const [width, height, code] of [[63, 500, "small"], [500, 40, "small"], [8001, 500, "large"]]) {
        const bitmap = bitmapOf(width, height);
        const result = await inspectImage(file(), { createImageBitmap: async () => bitmap }, options);
        assert.equal(result.code, code, `${width}x${height}`);
        assert.equal(bitmap.closed, true, "o bitmap recusado é fechado");
    }
    const good = bitmapOf(640, 480);
    const result = await inspectImage(file(), { createImageBitmap: async () => good }, options);
    assert.equal(result.ok, true);
    assert.equal(result.bitmap, good);
    assert.equal((await inspectImage(file(), { createImageBitmap: async () => { throw new Error("corrompida"); } }, options)).code, "unreadable");
});

test("tamanhos em MB legíveis", () => {
    assert.equal(formatMegabytes(2 * 1024 * 1024), "2 MB");
    assert.equal(formatMegabytes(2.5 * 1024 * 1024), "2,5 MB");
    assert.equal(formatMegabytes(4096), "4 KB");
});

// --- pré-visualização por canvas ------------------------------------------------------------------------------------
test("a pré-visualização desenha-se num canvas: recorte quadrado ao centro (círculo) ou ajuste proporcional (retângulo)", () => {
    const calls = [];
    const canvas = { width: 0, height: 0, getContext: () => ({ clearRect() {}, drawImage: (...args) => calls.push(args) }) };
    assert.equal(drawPreview(canvas, bitmapOf(400, 200), { shape: "circle", size: 256 }), true);
    assert.deepEqual([canvas.width, canvas.height], [256, 256]);
    assert.deepEqual(calls[0].slice(1), [100, 0, 200, 200, 0, 0, 256, 256], "recorta o quadrado central");
    drawPreview(canvas, bitmapOf(960, 480), { shape: "rect", size: 480 });
    assert.deepEqual([canvas.width, canvas.height], [480, 240]);
    assert.equal(drawPreview({ getContext: () => null }, bitmapOf(10, 10)), false);
});

test("o módulo nunca cria URLs blob:/data:, <img>, FileReader nem HTML inserido (a CSP img-src não muda)", () => {
    const source = read("Client/ui/image-drop-zone.js").replace(/\/\/.*$/gm, "");
    for (const forbidden of [/createObjectURL/, /["'`]blob:/, /["'`]data:/, /new Image\b/, /createElement\(["']img["']\)/, /FileReader/, /innerHTML/, /insertAdjacentHTML/, /\.style\b/, /setAttribute\(["']style["']/])
        assert.doesNotMatch(source, forbidden, String(forbidden));
    const csp = read("Program.cs");
    assert.doesNotMatch(csp.match(/img-src[^;"]*/g)?.join(" ") ?? "", /blob:|data:/, "img-src sem blob: nem data:");
});

// --- estados, teclado e arrastar e largar -------------------------------------------------------------------------
test("a área é um botão acessível: texto curto, dica associada e região viva para o estado e o erro", () => {
    const { q, host } = setup();
    const area = q("[data-image-dropzone-area]");
    assert.equal(area.tagName, "BUTTON");
    assert.equal(area.getAttribute("type"), "button", "Enter e Espaço abrem o seletor sem submeter nada");
    assert.match(area.getAttribute("aria-describedby"), /pv-dropzone-\d+-hint/);
    assert.match(host.textContent, /Larga uma imagem aqui ou escolhe do dispositivo/);
    assert.match(host.textContent, /JPEG ou PNG, até 2 MB\./);
    const status = host.querySelector(".pv-dropzone__status");
    assert.equal(status.getAttribute("role"), "status");
    assert.equal(status.getAttribute("aria-live"), "polite");
    assert.equal(q("[data-image-dropzone-error]").getAttribute("role"), "alert");
    assert.equal(q("[data-image-dropzone-input]").hidden, true);
    assert.equal(q("[data-image-dropzone-input]").getAttribute("accept"), "image/jpeg,image/png");
});

test("clicar na área (ou Enter/Espaço, que o botão converte em clique) abre o seletor", () => {
    const { q } = setup();
    let opened = 0;
    q("[data-image-dropzone-input]").click = () => { opened++; };
    q("[data-image-dropzone-area]").dispatch("click");
    assert.equal(opened, 1);
});

test("escolher um ficheiro verifica, mostra a pré-visualização e o botão «Usar esta imagem»; nada é enviado antes", async () => {
    const { zone, q, confirmed, bitmap } = setup();
    const input = q("[data-image-dropzone-input]");
    input.files = [file()];
    input.dispatch("change");
    assert.equal(zone.state, "checking");
    await tick();
    assert.equal(zone.state, "ready");
    assert.equal(q("[data-image-dropzone-preview]").hidden, false);
    assert.equal(q("[data-image-dropzone-area]").hidden, true);
    assert.match(q(".pv-dropzone__name").textContent, /retrato\.png · 4 KB · 400 × 300 px/);
    assert.equal(bitmap.closed, true, "o bitmap é libertado depois de desenhar");
    assert.deepEqual(confirmed, []);
    q("[data-image-dropzone-confirm]").dispatch("click");
    await tick();
    assert.equal(confirmed.length, 1);
    assert.equal(zone.state, "idle", "depois de confirmar volta ao início");
});

test("«Cancelar» descarta a escolha e devolve o foco à área", async () => {
    const { zone, q, confirmed, doc } = setup();
    await zone.select(file());
    q("[data-image-dropzone-cancel]").dispatch("click");
    assert.equal(zone.state, "idle");
    assert.equal(zone.file, null);
    assert.equal(q("[data-image-dropzone-preview]").hidden, true);
    assert.equal(doc.activeElement, q("[data-image-dropzone-area]"));
    assert.deepEqual(confirmed, []);
});

test("um ficheiro que não serve mostra o erro (com foco) e a zona continua disponível", async () => {
    const { zone, q } = setup();
    await zone.select(file({ type: "image/gif" }));
    const error = q("[data-image-dropzone-error]");
    assert.equal(error.hidden, false);
    assert.match(error.textContent, /Só aceitamos JPEG ou PNG/);
    assert.equal(zone.state, "error");
    assert.equal(q("[data-image-dropzone-area]").hidden, false);
    assert.match(q("[data-image-dropzone-area]").getAttribute("aria-describedby"), /-error/, "o erro está ligado à área");
    await zone.select(file());
    assert.equal(error.hidden, true, "uma escolha boa limpa o erro");
});

test("dimensões fora dos limites dão mensagem própria e não passam à confirmação", async () => {
    const small = setup({ minSide: 64 }, { bitmap: bitmapOf(32, 32) });
    await small.zone.select(file());
    assert.match(small.q("[data-image-dropzone-error]").textContent, /pequena de mais.*64 × 64 píxeis/);
    assert.equal(small.q("[data-image-dropzone-preview]").hidden, true);
});

test("arrastar por cima muda o estado, largar escolhe o ficheiro e sair repõe o estado", async () => {
    const { zone, host } = setup();
    const over = { dataTransfer: { types: ["Files"] }, relatedTarget: null };
    const enter = host.querySelector("[data-image-dropzone]").dispatch("dragenter", over);
    assert.equal(enter.defaultPrevented, true, "dragenter cancelado: o drop é aceite");
    assert.equal(zone.state, "dragover");
    host.querySelector("[data-image-dropzone]").dispatch("dragleave", { relatedTarget: null });
    assert.equal(zone.state, "idle");
    host.querySelector("[data-image-dropzone]").dispatch("dragover", over);
    const drop = host.querySelector("[data-image-dropzone]").dispatch("drop", { dataTransfer: { types: ["Files"], files: [file({ name: "largada.png" })] } });
    assert.equal(drop.defaultPrevented, true);
    await tick();
    assert.equal(zone.state, "ready");
    assert.match(host.querySelector(".pv-dropzone__name").textContent, /largada\.png/);
    // texto arrastado (sem ficheiros) é ignorado
    const ignored = host.querySelector("[data-image-dropzone]").dispatch("dragenter", { dataTransfer: { types: ["text/plain"] } });
    assert.equal(ignored.defaultPrevented, false);
});

test("largar vários ficheiros pede uma imagem de cada vez", async () => {
    const { zone, host, q } = setup();
    host.querySelector("[data-image-dropzone]").dispatch("drop", { dataTransfer: { types: ["Files"], files: [file(), file()] } });
    await tick();
    assert.equal(zone.state, "error");
    assert.match(q("[data-image-dropzone-error]").textContent, /só uma imagem de cada vez/);
});

test("se o envio falhar, a pré-visualização fica e o erro aparece na zona (sem perder a escolha)", async () => {
    const { zone, q } = setup({ onConfirm: async () => { throw new Error("O servidor recusou a imagem. Tenta outra."); } });
    await zone.select(file());
    q("[data-image-dropzone-confirm]").dispatch("click");
    await tick();
    assert.equal(zone.state, "ready");
    assert.ok(zone.file);
    assert.match(q("[data-image-dropzone-error]").textContent, /O servidor recusou a imagem/);
    assert.equal(q("[data-image-dropzone-confirm]").disabled, false);
});

test("durante o envio o estado é «a enviar» (aria-busy) e não há segundo envio", async () => {
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const calls = [];
    const { zone, q } = setup({ onConfirm: async chosen => { calls.push(chosen); await gate; } });
    await zone.select(file());
    q("[data-image-dropzone-confirm]").dispatch("click");
    assert.equal(zone.state, "uploading");
    assert.equal(zone.element.getAttribute("aria-busy"), "true");
    assert.equal(q("[data-image-dropzone-confirm]").disabled, true);
    q("[data-image-dropzone-confirm]").dispatch("click");
    release();
    await tick();
    assert.equal(calls.length, 1);
    assert.equal(zone.element.getAttribute("aria-busy"), "false");
});

// --- editor de notas: diálogo ---------------------------------------------------------------------------------------
test("editor: «Inserir imagem» abre um diálogo com a zona; confirmar guarda e fecha; um erro fica no diálogo", async () => {
    const doc = new FakeDocument();
    doc.defaultView.createImageBitmap = async () => bitmapOf(800, 600);
    const container = doc.createElement("div");
    const submitted = [];
    let closed = 0;
    const handle = openImageDialog(doc, { container, file: file({ type: "image/png" }), onSubmit: async chosen => { submitted.push(chosen); }, onClose: () => { closed++; } });
    await tick();
    const dialog = container.querySelector("dialog");
    assert.ok(dialog, "o diálogo foi montado");
    assert.match(dialog.textContent, /Inserir imagem/);
    assert.match(dialog.textContent, /cifrada e guardada nos teus documentos/);
    assert.equal(dialog.querySelector("[data-image-dropzone-preview]").hidden, false, "a imagem colada/largada abre já com pré-visualização");
    dialog.querySelector("[data-image-dropzone-confirm]").dispatch("click");
    await tick();
    assert.equal(submitted.length, 1);
    assert.equal(closed, 1);
    assert.equal(container.querySelector("dialog"), null, "o diálogo sai do DOM");
    handle.close();
    assert.equal(closed, 1, "fechar duas vezes não repete o retorno");

    const failing = openImageDialog(doc, { container, file: file(), onSubmit: async () => { throw new Error("A imagem tem mais de 10 MB."); }, onClose: () => {} });
    await tick();
    container.querySelector("[data-image-dropzone-confirm]").dispatch("click");
    await tick();
    assert.match(container.querySelector("[data-image-dropzone-error]").textContent, /mais de 10 MB/);
    assert.ok(container.querySelector("dialog"), "com erro o diálogo fica aberto");
    failing.close();
});

test("editor, ligação: botão, colar e largar passam pelo diálogo; sem contentor o caminho direto mantém-se; o cofre local desativa com explicação", () => {
    const editor = read("Client/security/markdown-note-editor.js");
    assert.match(editor, /openImageDialog/);
    assert.match(editor, /if \(name === "image"\) return dialogContainer \? openImageFlow\(\) : chooseImage\(\);/);
    assert.match(editor, /onPasteImage: imageStore \? file => \{ if \(dialogContainer\) openImageFlow\(file\); else insertImageFile\(file\); \}/);
    assert.match(editor, /if \(!imageStore\) for \(const button of commandButtons\(\)\) if \(nameOf\(button\) === "image"\) button\.disabled = true;/);
    assert.match(read("Client/security/vault-page.js"), /imagesUnavailableReason: localMode \? LOCAL_IMAGES_UNAVAILABLE : null/);
    const live = read("Client/ui/markdown-live-view.js");
    assert.match(live, /dataTransfer\?\.files[\s\S]{0,120}\^image\\\//, "uma imagem largada de fora é entregue ao editor");
});

// --- marcação, CSP e CSS --------------------------------------------------------------------------------------------
test("/account já não usam o input de ficheiro nativo à vista; o CSS da zona está ligado", () => {
    const razor = expandAccountPanels(read("Components/Pages/Account.razor"));
    assert.doesNotMatch(razor, /type="file"[^>]*data-account-photo-file|data-account-photo-save/);
    assert.match(razor, /data-account-photo-zone/);
    assert.match(read("Components/App.razor"), /css\/image-drop-zone\.css/);
    assert.match(read("Client/security/account-page.js"), /mountImageDropZone\(/);
});

const css = read("wwwroot/css/image-drop-zone.css");
const stripped = css.replace(/\/\*[\s\S]*?\*\//g, "");
const withoutMediaQueries = stripped.replace(/@media [^{]+\{/g, "{");
const noPreference = /@media \(prefers-reduced-motion: no-preference\) \{([\s\S]*)\n\}\n?$/.exec(stripped)?.[1] ?? "";

test("zona de carregar CSS: só tokens --pv-* (sem cores, durações nem px literais)", () => {
    assert.ok(noPreference.length > 300, "bloco de movimento presente");
    assert.doesNotMatch(stripped, /#[0-9a-f]{3,8}\b|rgba?\(|hsla?\(/i, "sem cores literais");
    assert.doesNotMatch(withoutMediaQueries, /\b\d*\.?\d+(px|ms|rem)\b/, "sem px/ms/rem literais");
    for (const match of stripped.matchAll(/var\(\s*(--[a-z0-9-]+)/g)) assert.match(match[1], /^--pv-/, match[1]);
    assert.doesNotMatch(stripped, /@media \(prefers-color-scheme/);
});

test("zona de carregar CSS: transições e animações só em no-preference e com os tokens --pv-motion-*", () => {
    const outside = stripped.replace(noPreference, "");
    assert.doesNotMatch(outside, /(^|[;{\s])(transition|animation)(-[a-z-]+)?\s*:/m, "nada de movimento fora do bloco");
    for (const match of noPreference.matchAll(/(?:transition|animation)(?:-[a-z-]+)?\s*:([^;]+);/g)) {
        const value = match[1].replace(/\s+/g, " ");
        for (const duration of value.match(/--pv-motion-duration-[a-z]+/g) ?? []) assert.ok(duration);
        assert.doesNotMatch(value, /\b\d+(\.\d+)?m?s\b/, `duração literal: ${value}`);
    }
    assert.doesNotMatch(stripped, /scale\(|infinite/, "sem escala nem animações infinitas");
});

test("zona de carregar CSS: alvos de 44 px, foco visível, estados hover/arrastar/erro/desativado e alto contraste", () => {
    assert.match(stripped, /\.pv-dropzone \.pv-dropzone__button \{[^}]*min-block-size: var\(--pv-size-target\)/);
    assert.match(stripped, /\.pv-dropzone \.pv-dropzone__area \{[^}]*min-block-size: calc\(var\(--pv-space-8\) \+ var\(--pv-space-6\)\)/);
    assert.match(stripped, /border: var\(--pv-stroke-thin\) dashed/);
    assert.match(stripped, /\.pv-dropzone \.pv-dropzone__area:focus-visible[\s\S]*?outline: var\(--pv-stroke-focus\) solid var\(--pv-color-focus-ring\)/);
    for (const state of ['\\[data-state="dragover"\\]', '\\[data-invalid="true"\\]', '\\[data-state="checking"\\]', ":hover", ":disabled", "\\.pv-dropzone__error::before"])
        assert.match(stripped, new RegExp(state), state);
    assert.match(stripped, /forced-colors: active/);
    assert.match(stripped, /\.pv-dropzone--circle \.pv-dropzone__canvas \{[^}]*radius-round/, "pré-visualização circular");
});
