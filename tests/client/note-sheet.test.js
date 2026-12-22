// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile, readdir } from "node:fs/promises";
import test from "node:test";
import { AUTOSAVE_DELAY_MS, SAVED_MARK_MS, createAutosaver, createNoteSheet } from "../../src/PocketVault.Web/Client/ui/note-sheet.js";
import { renderMarkdownPreview } from "../../src/PocketVault.Web/Client/security/markdown-note-editor.js";
import { FakeDocument } from "./helpers/fake-dom.js";

const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const read = path => readFile(new URL(path, web), "utf8");

/// Relógio falso: os temporizadores só disparam com tick().
function fakeClock() {
    let now = 0;
    let next = 1;
    const timers = new Map();
    return {
        setTimer: (handler, delay) => { timers.set(next, { at: now + delay, handler }); return next++; },
        clearTimer: handle => { timers.delete(handle); },
        async tick(ms) {
            now += ms;
            for (const [handle, timer] of [...timers]) {
                if (timer.at > now) continue;
                timers.delete(handle);
                timer.handler();
            }
            await new Promise(resolve => setImmediate(resolve));
        },
        pending: () => timers.size
    };
}

test("o autosave grava uma só vez, 1,5 s depois da última alteração", async () => {
    const clock = fakeClock();
    let saves = 0;
    const autosaver = createAutosaver({ save: async () => { saves++; return true; }, ...clock });
    assert.equal(AUTOSAVE_DELAY_MS, 1500);
    autosaver.schedule();
    await clock.tick(1000);
    autosaver.schedule();
    await clock.tick(1499);
    assert.equal(saves, 0);
    await clock.tick(1);
    assert.equal(saves, 1);
});

test("nunca há duas gravações em simultâneo: a alteração feita durante uma repete depois", async () => {
    const clock = fakeClock();
    let release;
    let calls = 0;
    const autosaver = createAutosaver({ save: () => { calls++; return new Promise(resolve => { release = resolve; }); }, ...clock });
    autosaver.schedule();
    await clock.tick(1500);
    autosaver.schedule();
    await clock.tick(1500);
    assert.equal(calls, 1);
    release(true);
    await clock.tick(0);
    await clock.tick(1500);
    assert.equal(calls, 2);
});

test("flush grava já; cancel não grava; uma exceção conta como falha", async () => {
    const clock = fakeClock();
    let calls = 0;
    const autosaver = createAutosaver({ save: async () => { calls++; if (calls > 1) throw new Error("rede"); return true; }, ...clock });
    autosaver.schedule();
    assert.equal(await autosaver.flush(), true);
    assert.equal(clock.pending(), 0);
    autosaver.schedule();
    autosaver.cancel();
    await clock.tick(5000);
    assert.equal(calls, 1);
    assert.equal(await autosaver.flush(), false);
});

function setup({ reduced = false } = {}) {
    const doc = new FakeDocument();
    const clock = fakeClock();
    const screen = doc.createElement("article");
    const toolbar = doc.createElement("div");
    toolbar.setAttribute("tabindex", "0");
    const button = command => { const item = doc.createElement("button"); item.setAttribute("data-markdown-command", command); toolbar.append(item); return item; };
    const bold = button("bold");
    const italic = button("italic");
    const heading = doc.createElement("select");
    heading.setAttribute("data-vault-note-heading", "");
    toolbar.append(heading);
    const statusElement = doc.createElement("p");
    const commands = [];
    let expired = 0;
    const sheet = createNoteSheet({
        doc, screen, toolbar, statusElement, editor: { command: name => commands.push(name) },
        onSavedExpired: () => { expired++; }, setTimer: clock.setTimer, clearTimer: clock.clearTimer, reducedMotion: () => reduced
    });
    return { doc, clock, screen, toolbar, bold, italic, heading, statusElement, sheet, commands, expired: () => expired };
}

test("o estado de guardar passa por «A guardar…», «Guardado» durante 2,5 s e erro", async () => {
    const ctx = setup();
    ctx.sheet.showSaving();
    assert.equal(ctx.statusElement.textContent, "A guardar…");
    assert.equal(ctx.screen.getAttribute("data-save-state"), "saving");
    ctx.sheet.showSaved();
    assert.equal(ctx.statusElement.textContent, "Guardado");
    await ctx.clock.tick(SAVED_MARK_MS - 1);
    assert.equal(ctx.expired(), 0);
    await ctx.clock.tick(1);
    assert.equal(ctx.expired(), 1);
    assert.equal(ctx.screen.getAttribute("data-save-state"), null);
    ctx.sheet.showError();
    assert.equal(ctx.screen.getAttribute("data-save-state"), "error");
});

test("uma nova gravação cancela a expiração do «Guardado» anterior", async () => {
    const ctx = setup();
    ctx.sheet.showSaved();
    ctx.sheet.showSaving();
    await ctx.clock.tick(SAVED_MARK_MS);
    assert.equal(ctx.expired(), 0);
    assert.equal(ctx.statusElement.textContent, "A guardar…");
});

test("os atalhos fazem pulsar o botão correspondente uma vez, sem consumir a tecla", async () => {
    const ctx = setup();
    const event = ctx.screen.dispatch("keydown", { key: "b", ctrlKey: true });
    assert.equal(event.defaultPrevented, false);
    assert.equal(ctx.bold.getAttribute("data-pulse"), "");
    assert.equal(ctx.italic.getAttribute("data-pulse"), null);
    ctx.screen.dispatch("keydown", { key: "!", code: "Digit2", ctrlKey: true, shiftKey: true });
    assert.equal(ctx.heading.getAttribute("data-pulse"), "");
    await ctx.clock.tick(300);
    assert.equal(ctx.bold.getAttribute("data-pulse"), null);
});

test("F11 liga o modo de foco em vez do ecrã inteiro do browser", () => {
    const ctx = setup();
    const event = ctx.screen.dispatch("keydown", { key: "F11" });
    assert.equal(event.defaultPrevented, true);
    assert.deepEqual(ctx.commands, ["focus-mode"]);
});

test("abrir a nota marca a folha para subir; com movimento reduzido não há marca nem pulso", async () => {
    const moving = setup();
    moving.sheet.opened();
    assert.equal(moving.screen.getAttribute("data-sheet"), "entering");
    await moving.clock.tick(400);
    assert.equal(moving.screen.getAttribute("data-sheet"), null);

    const still = setup({ reduced: true });
    still.sheet.opened();
    assert.equal(still.screen.getAttribute("data-sheet"), null);
    still.screen.dispatch("keydown", { key: "b", ctrlKey: true });
    assert.equal(still.bold.getAttribute("data-pulse"), null);
});

test("a barra é uma toolbar: um só item no Tab, setas, Home e End, saltando os desativados", () => {
    const ctx = setup();
    const tabbable = () => [ctx.bold, ctx.italic, ctx.heading].map(item => item.getAttribute("tabindex"));
    assert.equal(ctx.toolbar.getAttribute("role"), "toolbar");
    assert.equal(ctx.toolbar.getAttribute("tabindex"), null);
    assert.deepEqual(tabbable(), ["0", "-1", "-1"]);
    ctx.toolbar.dispatch("keydown", { key: "ArrowRight", target: ctx.bold });
    assert.equal(ctx.doc.activeElement, ctx.italic);
    assert.deepEqual(tabbable(), ["-1", "0", "-1"]);
    ctx.toolbar.dispatch("keydown", { key: "End", target: ctx.italic });
    assert.equal(ctx.doc.activeElement, ctx.heading);
    ctx.italic.disabled = true;
    ctx.toolbar.dispatch("keydown", { key: "Home", target: ctx.heading });
    ctx.toolbar.dispatch("keydown", { key: "ArrowRight", target: ctx.bold });
    assert.equal(ctx.doc.activeElement, ctx.heading);
});

test("Markdown hostil não produz elementos ativos nem ligações perigosas", () => {
    const doc = new FakeDocument();
    const container = doc.createElement("div");
    const source = '<img src=x onerror=alert(1)>\n\n<script>alert(1)</script>\n\n[a](javascript:alert(1)) [b](data:text/html,x) ![c](https://a.test/x.svg)';
    renderMarkdownPreview(container, source, doc);
    const tags = container.all().map(node => node.tagName);
    for (const forbidden of ["IMG", "SCRIPT", "IFRAME", "SVG", "OBJECT"]) assert.ok(!tags.includes(forbidden), forbidden);
    for (const link of container.all().filter(node => node.tagName === "A")) assert.match(link.href, /^(https?|mailto):/);
});

test("o código do editor não insere HTML, não avalia texto nem põe estilos em linha", async () => {
    const files = ["Client/ui/note-sheet.js", "Client/security/markdown-note-editor.js",
        ...(await readdir(new URL("Client/ui/", web))).filter(name => name.startsWith("markdown-")).map(name => `Client/ui/${name}`)];
    for (const file of files) {
        const code = (await read(file)).replace(/\/\/.*$/gm, "");
        assert.doesNotMatch(code, /\.innerHTML\s*=|\.outerHTML\s*=|insertAdjacentHTML|\beval\(|new Function|setAttribute\(\s*["']style["']|\.style\./, file);
    }
    const css = await read("wwwroot/css/note-sheet.css");
    assert.doesNotMatch(css, /@import|url\(|unsafe-inline/);
});

test("a folha de estilos é carregada depois de drawer.css e usa 16 px, linha 1,6 e a sans do sistema", async () => {
    const app = await read("Components/App.razor");
    assert.ok(app.indexOf("css/note-sheet.css") > app.indexOf("css/drawer.css"));
    const css = await read("wwwroot/css/note-sheet.css");
    assert.match(css, /font-size:\s*16px;\s*line-height:\s*1\.6/);
    assert.match(css, /font-family:\s*var\(--font-ui\)/);
});

test("todo o movimento da folha está dentro de prefers-reduced-motion: no-preference", async () => {
    const css = await read("wwwroot/css/note-sheet.css");
    const outside = css.slice(0, css.indexOf("@media (prefers-reduced-motion: no-preference)"));
    assert.doesNotMatch(outside, /\b(transition|animation)(-[a-z]+)?\s*:/);
});
