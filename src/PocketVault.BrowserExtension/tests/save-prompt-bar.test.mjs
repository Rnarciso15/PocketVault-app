// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { localizeHtml } from "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { createActivationGate, describePrompt, MIN_DWELL_MS, MIN_VISIBLE_MS, resultMessage } from "../src/save-prompt/bar-model.js";

const html = localizeHtml(await readFile(new URL("../src/save-prompt/bar.html", import.meta.url), "utf8"));
const css = await readFile(new URL("../src/save-prompt/bar.css", import.meta.url), "utf8");

test("MUTATION GUARD: gate refuses untrusted events", () => {
    let clock = 0;
    const gate = createActivationGate({ now: () => clock, visibilitySupported: true });
    gate.onVisibility(true);
    gate.onPointer(true);
    clock += MIN_VISIBLE_MS + 1;
    assert.equal(gate.allows({ isTrusted: false }, "SAVE"), false);
    assert.equal(gate.allows({ isTrusted: true }, "SAVE"), true);
});

test("gate requires continuous visibility for a minimum time", () => {
    let clock = 0;
    const gate = createActivationGate({ now: () => clock, visibilitySupported: true });
    assert.equal(gate.allows({ isTrusted: true }, "SAVE"), false, "nunca visível");
    gate.onVisibility(true);
    gate.onPointer(true);
    clock += MIN_VISIBLE_MS - 1;
    assert.equal(gate.allows({ isTrusted: true }, "SAVE"), false, "acabou de aparecer");
    clock += 2;
    assert.equal(gate.allows({ isTrusted: true }, "NEVER"), true);
    gate.onVisibility(false);
    assert.equal(gate.allows({ isTrusted: true }, "SAVE"), false, "coberta ou transparente");
    gate.onVisibility(true);
    clock += 10;
    assert.equal(gate.allows({ isTrusted: true }, "SAVE"), false, "o tempo recomeça");
    assert.ok(MIN_DWELL_MS >= 400 && MIN_DWELL_MS < MIN_VISIBLE_MS);
    assert.ok(MIN_VISIBLE_MS >= 500);
});

test("without IntersectionObserver v2 only dismissive actions are allowed", () => {
    const gate = createActivationGate({ now: () => 10_000, visibilitySupported: false });
    for (const action of ["SAVE", "UPDATE", "NEVER", "EDIT"]) assert.equal(gate.allows({ isTrusted: true }, action), false, action);
    for (const action of ["NOT_NOW", "CLOSE"]) assert.equal(gate.allows({ isTrusted: true }, action), true, action);
    assert.equal(gate.allows({ isTrusted: false }, "NOT_NOW"), false);
});

test("describePrompt builds constant accessible labels and the right actions", () => {
    const offer = describePrompt({ state: "OFFER", host: "login.example.com", username: "ana", kind: "login", canUpdate: false, suggestedName: "login.example.com" });
    assert.equal(offer.title, "Guardar password?");
    assert.match(offer.description, /login\.example\.com/);
    assert.equal(offer.primary, "SAVE");
    assert.deepEqual(offer.menu, ["NOT_NOW", "EDIT", "NEVER", "CLOSE_MENU"]);
    const update = describePrompt({ state: "OFFER", host: "login.example.com", username: "ana", kind: "change", canUpdate: true, suggestedName: "x" });
    assert.equal(update.title, "Atualizar password?");
    assert.equal(update.primary, "UPDATE", "uma só ação principal por contexto");
    assert.deepEqual(update.menu, ["NOT_NOW", "SAVE_NEW", "EDIT", "NEVER", "CLOSE_MENU"]);
    const locked = describePrompt({ state: "LOCKED_NOTICE", host: "login.example.com", username: "", kind: "login", canUpdate: false, suggestedName: "x" });
    assert.equal(locked.title, "Desbloqueia o PocketVault para guardar");
    assert.equal(locked.primary, "CLOSE");
    assert.deepEqual(locked.menu, []);
    assert.equal(describePrompt(null), null);
    assert.equal(describePrompt({ state: "OFFER", host: 7 }), null);
});

test("result messages are generic pt-PT sentences", () => {
    assert.match(resultMessage("WRITE_UNAVAILABLE"), /só tem acesso de leitura/);
    assert.match(resultMessage("NEVER_SAVED"), /Definições/);
    assert.equal(typeof resultMessage("anything-else"), "string");
});

test("bar page: alertdialog with constant names, no inline script/style, local resources only", () => {
    assert.match(html, /<html lang="pt-PT"/);
    assert.match(html, /role="alertdialog"/);
    assert.match(html, /aria-labelledby="prompt-title"/);
    assert.match(html, /aria-describedby="prompt-description"/);
    assert.match(html, /role="status"/);
    assert.doesNotMatch(html, /\sstyle=|<style|\son[a-z]+=|javascript:|https?:\/\//i);
    assert.doesNotMatch(html, /autofocus/);
    assert.match(html, /<script type="module" src="bar\.js"><\/script>/);
    for (const label of ["Guardar", "Agora não", "Nunca para este site", "Atualizar password", "Editar", "Fechar"]) assert.match(html, new RegExp(`>${label}<`));
    for (const label of ["Nome", "Utilizador", "Pasta"]) assert.match(html, new RegExp(`<label[^>]*>${label}</label>`));
});

test("bar CSS: forced-colors, reduced motion and 24px+ targets", () => {
    assert.match(css, /@media \(forced-colors: active\)/);
    assert.match(css, /@media \(prefers-reduced-motion: reduce\)/);
    const heights = [...css.matchAll(/min-height:\s*(\d+)px/g)].map(match => Number(match[1]));
    assert.ok(heights.length > 0 && heights.every(value => value >= 24));
    assert.doesNotMatch(css, /@import|url\(\s*["']?https?:/);
});
