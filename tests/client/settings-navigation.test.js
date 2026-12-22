// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { expandAccountPanels } from "./account-markup.js";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const vault = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
const account = expandAccountPanels(await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Account.razor", import.meta.url), "utf8"));
const shellCss = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/shell.css", import.meta.url), "utf8");
const tokens = await readFile(new URL("../../src/PocketVault.Web/wwwroot/tokens.css", import.meta.url), "utf8");
const accountEntry = await readFile(new URL("../../src/PocketVault.Web/Client/entries/account.js", import.meta.url), "utf8");
const icons = await readFile(new URL("../../src/PocketVault.Web/Client/ui/icons.js", import.meta.url), "utf8");

test("vault navigation combines account and settings and exposes help", () => {
    assert.match(vault, /href="\/account"[^>]*aria-label="Conta e definições"/);
    assert.doesNotMatch(vault, /href="\/account#settings"/);
    assert.match(vault, /href="\/guide\/index\.html"[^>]*aria-label="Ajuda"/);
    assert.match(icons, /\bhelp:/);
    assert.match(shellCss, /\[data-vault-demo="true"\] \[href\^="\/account"\]/);
});

test("account settings is graphite only: no theme toggle, fixed dark theme, still reachable at #settings", () => {
    assert.match(account, /id="settings"/);
    assert.match(account, /data-vault-theme="dark"/);
    assert.doesNotMatch(account, /data-vault-theme-toggle/);
    assert.doesNotMatch(accountEntry, /theme/i);
    assert.doesNotMatch(tokens, /\.account-page\[data-vault-theme="light"\]/);
});

test("account page uses the P brand mark, not the historic padlock", () => {
    assert.match(account, /<img class="account-mark" src="\/images\/pocketvault-primary-blue\.png" alt=""/);
    assert.doesNotMatch(account, /M12 3a5 5 0 0 0-5 5v3H5v10h14V11h-2V8a5 5 0 0 0-5-5Z/);
});

test("account page styling uses only tokens, a white-on-dark-blue primary action and reduced motion", async () => {
    const css = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/account.css", import.meta.url), "utf8");
    assert.doesNotMatch(css.replace(/\/\*[\s\S]*?\*\//g, ""), /#[0-9a-fA-F]{3,8}|rgba?\(|hsla?\(/);
    assert.match(css, /\.account-button--primary[\s\S]*?background: var\(--accent-fill\);[\s\S]*?color: var\(--on-accent\)/);
    assert.match(css, /prefers-reduced-motion: reduce/);
    assert.match(css, /:focus-visible/);
    assert.doesNotMatch(account, /\sstyle=/);
});
