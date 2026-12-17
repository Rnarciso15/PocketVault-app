// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { localizeHtml } from "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { accountStatusLabel, vaultStatusLabel } from "../src/popup/status-labels.js";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

function contrastRatio(foreground, background) {
    const luminance = (hex) => {
        const normalized = hex.slice(1).length === 3 ? `#${[...hex.slice(1)].map((channel) => channel + channel).join("")}` : hex;
        const channels = normalized.match(/[0-9a-f]{2}/gi).map((channel) => parseInt(channel, 16) / 255);
        const linear = channels.map((channel) => channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4);
        return 0.2126 * linear[0] + 0.7152 * linear[1] + 0.0722 * linear[2];
    };
    const first = luminance(foreground);
    const second = luminance(background);
    return (Math.max(first, second) + 0.05) / (Math.min(first, second) + 0.05);
}

test("popup exposes Portuguese account, vault, and password labels", async () => {
    const html = localizeHtml(await readFile(path.join(root, "src/popup/index.html"), "utf8"));

    assert.match(html, /<span id="account-status" class="status" role="status">Sem sessão<\/span>/);
    assert.match(html, /<span id="vault-status" class="status vault-state" role="status">Bloqueado<\/span>/);
    assert.match(html, /<label for="master-password">Password principal<\/label>/);
});

test("signed-out panel is outside the authenticated hidden container", async () => {
    const html = localizeHtml(await readFile(path.join(root, "src/popup/index.html"), "utf8")).replace(/\r\n/g, "\n");
    const signedOutStart = html.indexOf('<div id="signed-out-state"');
    const authenticatedStart = html.indexOf('<div id="authenticated-state"');
    const signedOutEnd = html.indexOf('\n        </div>\n\n        <div id="authenticated-state"', signedOutStart);

    assert.notEqual(signedOutStart, -1);
    assert.notEqual(authenticatedStart, -1);
    assert.notEqual(signedOutEnd, -1);
    assert.ok(signedOutStart < signedOutEnd && signedOutEnd < authenticatedStart);
    assert.match(html.slice(authenticatedStart), /id="vault-locked-view"/);
});

test("popup uses an external stylesheet with compact layout and visible keyboard focus", async () => {
    const html = localizeHtml(await readFile(path.join(root, "src/popup/index.html"), "utf8"));
    assert.match(html, /<link rel="stylesheet" href="pv-tokens\.css">\s*<link rel="stylesheet" href="popup\.css">/);
    assert.match(html, /<img class="brand-icon" src="\.\.\/assets\/PocketVault-48\.png" alt="">/);
    assert.match(html, /<p id="message" class="message" role="status" aria-live="polite"><\/p>/);
    assert.match(html, /id="view-credentials"/);
    assert.match(html, /id="view-generator"/);
    assert.match(html, /id="view-settings"/);
    assert.doesNotMatch(html, /\sstyle=/i);

    const css = await readFile(path.join(root, "src/popup/popup.css"), "utf8");
    assert.match(css, /:focus-visible/);
    assert.doesNotMatch(css, /prefers-color-scheme|color-scheme:\s*light/i, "identidade só grafite: sem modo claro");
    assert.match(css, /color-scheme:\s*dark/);
    assert.match(css, /outline:\s*3px solid var\(--pv-color-focus-ring\)/);
    assert.doesNotMatch(css, /#[0-9a-f]{3,8}\b/i, "o popup consome tokens do Design System: sem cores literais");
    // Largura fixa: com `min(380px, 100vw)` o popup real do Chrome abria com ~140 px.
    assert.match(css, /width:\s*380px/);
    assert.match(css, /min-width:\s*380px/);
    assert.doesNotMatch(css, /100vw/);
    assert.match(css, /min-height:\s*360px/);
    assert.match(css, /max-height:\s*600px/);
    assert.match(css, /\.view-frame\s*\{[^}]*min-height:\s*180px/);
    assert.doesNotMatch(css, /100vh/);
    assert.match(css, /\.view\s*\{[^}]*overflow:\s*auto/);
    assert.doesNotMatch(css, /\.message:empty\s*\{[^}]*display\s*:\s*none/i);
});

// Identidade só grafite: as cores do popup vêm dos tokens do Design System (design-system/generated/extension-tokens.css).
async function popupPalette() {
    const tokens = await readFile(path.join(root, "../../design-system/generated/extension-tokens.css"), "utf8");
    const hex = Object.fromEntries([...tokens.matchAll(/--(pv-[a-z0-9-]+):\s*(#[0-9a-f]{6})\s*;/gi)].map((m) => [m[1], m[2]]));
    const css = await readFile(path.join(root, "src/popup/popup.css"), "utf8");
    const rootBlock = css.match(/:root\s*\{([^}]+)\}/i)?.[1] ?? "";
    const resolve = (name) => {
        const reference = rootBlock.match(new RegExp(`--${name}:\\s*var\\(--(pv-[a-z0-9-]+)\\)`, "i"))?.[1];
        assert.ok(reference, `--${name} deve referenciar um token do Design System`);
        assert.ok(hex[reference], `token --${reference} em falta ou com valor não opaco`);
        return hex[reference];
    };
    return { css, hex, resolve };
}

test("interactive control borders meet 3:1 non-text contrast on the graphite surfaces", async () => {
    const { resolve } = await popupPalette();
    const border = resolve("control-border");
    for (const surface of ["surface", "canvas", "surface-muted"]) {
        assert.ok(contrastRatio(border, resolve(surface)) >= 3, `borda de controlo sobre ${surface}`);
    }
});

test("essential popup text colors meet WCAG AA 4.5:1 on the graphite theme", async () => {
    const { hex, resolve } = await popupPalette();
    const assertAa = (label, foreground, background) => {
        const ratio = contrastRatio(foreground, background);
        assert.ok(ratio >= 4.5, `${label}: contraste ${ratio.toFixed(2)}:1, esperado >= 4.5:1`);
    };
    for (const background of ["surface", "canvas", "surface-muted"]) assertAa(`texto muted em ${background}`, resolve("muted"), resolve(background));
    assertAa("texto principal", resolve("text"), resolve("surface"));
    assertAa("estado do cofre", hex["pv-color-text-draft"], resolve("accent-soft"));
    assertAa("texto accent", resolve("accent"), resolve("surface"));
    assertAa("texto danger", resolve("danger"), resolve("surface"));
    assertAa("texto success", resolve("success"), resolve("surface"));
    assertAa("botão principal", hex["pv-color-text-on-accent"], hex["pv-color-accent-fill"]);
    assertAa("botão principal em hover", hex["pv-color-text-on-accent"], hex["pv-color-accent-fill-hover"]);
});

test("keyboard focus indicator meets 3:1 against popup surfaces", async () => {
    const { hex, resolve } = await popupPalette();
    for (const surface of ["surface", "canvas", "surface-muted", "accent-soft"]) {
        assert.ok(contrastRatio(hex["pv-color-focus-ring"], resolve(surface)) >= 3, `focus sobre ${surface}`);
    }
});

test("account and vault states have Portuguese live-region labels", () => {
    assert.equal(accountStatusLabel("SIGNED_OUT"), "Sem sessão");
    assert.equal(accountStatusLabel("AUTHENTICATED"), "Com sessão");
    assert.equal(accountStatusLabel("unexpected"), "Estado de sessão desconhecido");
    assert.equal(vaultStatusLabel("LOCKED"), "Bloqueado");
    assert.equal(vaultStatusLabel("UNLOCKING"), "A desbloquear");
    assert.equal(vaultStatusLabel("UNLOCKED"), "Desbloqueado");
    assert.equal(vaultStatusLabel("unexpected"), "Estado do cofre desconhecido");
});
