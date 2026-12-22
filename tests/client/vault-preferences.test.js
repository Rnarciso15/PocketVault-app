import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { createClipboardCleaner, createPreferences } from "../../src/PocketVault.Web/Client/ui/preferences.js";

const root = () => ({ attributes: new Map(), setAttribute(name, value) { this.attributes.set(name, value); }, removeAttribute(name) { this.attributes.delete(name); } });

test("preferências: valores desconhecidos voltam ao de origem e o bloqueio nunca passa dos 15 minutos", () => {
    const element = root();
    const stored = new Map([["pocketvault.pref.lockMinutes", "600"], ["pocketvault.pref.theme", "light"]]);
    const preferences = createPreferences({ storage: { getItem: key => stored.get(key) ?? null, setItem: (key, value) => stored.set(key, value) }, doc: { documentElement: element } });
    preferences.apply();
    assert.equal(preferences.idleMs(), 15 * 60_000);
    assert.equal(element.attributes.get("data-theme"), "light");
    preferences.set("lockMinutes", "1");
    preferences.set("theme", "system");
    preferences.set("motion", "reduced");
    assert.equal(preferences.idleMs(), 60_000);
    assert.equal(element.attributes.get("data-theme"), "dark");
    assert.equal(element.attributes.get("data-motion"), "reduced");
});

test("área de transferência: só apaga o que copiou, passado o tempo ou ao bloquear", async () => {
    let content = "";
    const writes = [];
    const clipboard = { readText: async () => content, writeText: async value => { content = value; writes.push(value); } };
    let run = null;
    const cleaner = createClipboardCleaner({ clipboard, delayMs: () => 30_000, schedule: action => { run = action; return 1; }, cancel: () => {} });
    content = "sintética";
    cleaner.track("sintética");
    content = "outra coisa";
    run();
    await cleaner.flush();
    assert.deepEqual(writes, []);
    content = "sintética";
    cleaner.track("sintética");
    await cleaner.flush();
    assert.equal(content, "");
    await cleaner.flush();
    assert.equal(writes.length, 1);
});

test("o tema claro define as mesmas cores que os textos e fundos usam, com contraste AA", async () => {
    const tokens = await readFile(new URL("../../src/PocketVault.Web/wwwroot/tokens.css", import.meta.url), "utf8");
    const block = tokens.match(/html\[data-theme="light"\] \{([^}]*)\}/)[1];
    const value = Object.fromEntries([...block.matchAll(/--(?:pv-color-)?([a-z0-9-]+):\s*(#[0-9A-Fa-f]{6});/g)].map(match => [match[1], match[2]]));
    const luminance = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
        .map(c => c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4)
        .reduce((sum, c, i) => sum + c * [0.2126, 0.7152, 0.0722][i], 0);
    const ratio = (a, b) => { const [x, y] = [luminance(a), luminance(b)].sort((m, n) => n - m); return (x + 0.05) / (y + 0.05); };
    for (const text of ["text-primary", "text-secondary", "text-tertiary", "accent-text", "status-danger", "status-success", "status-warning", "hue-1", "hue-2", "hue-3", "hue-4", "hue-5", "hue-6", "hue-7", "hue-8"])
        for (const surface of ["surface-app-base", "surface-app-level-1", "surface-page", "surface-primary"])
            assert.ok(ratio(value[text], value[surface]) >= 4.5, `${text} sobre ${surface}: ${ratio(value[text], value[surface]).toFixed(2)}`);
});

test("o bloqueio automático avisa nos últimos 30 segundos e mexer cancela o aviso", async () => {
    const { createAutoLock } = await import("../../src/PocketVault.Web/Client/security/auto-lock.js");
    let time = 0, next = null, locked = false;
    const listeners = {};
    const warnings = [];
    const lock = createAutoLock({
        doc: { visibilityState: "visible", addEventListener: (type, handler) => { listeners[type] = handler; }, removeEventListener: () => {} },
        lock: () => { locked = true; }, isUnlocked: () => !locked, now: () => time, idleMs: () => 60_000,
        schedule: (action, delay) => { next = { action, delay }; return 1; }, clearSchedule: () => {},
        warn: seconds => warnings.push(seconds)
    });
    const advance = () => { time += next.delay; next.action(); };
    lock.arm();
    assert.equal(next.delay, 30_000);
    advance();
    assert.equal(warnings.at(-1), 30);
    advance();
    assert.equal(warnings.at(-1), 29);
    listeners.keydown();
    assert.equal(warnings.at(-1), null);
    advance();
    while (!locked) advance();
    assert.equal(time, 31_000 + 60_000);
});
