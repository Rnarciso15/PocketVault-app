// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { readFile } from "node:fs/promises";
import { AdminApi } from "../../src/PocketVault.Web/Client/admin/api.js";

const source = name => readFile(new URL(`../../src/PocketVault.Web/Client/admin/${name}`, import.meta.url), "utf8");

test("the KPI view only presents server numbers: no HTML injection, storage, console or arithmetic on counts", async () => {
    const text = await source("kpis.js");
    assert.doesNotMatch(text, /innerHTML|outerHTML|insertAdjacentHTML|document\.write|localStorage|sessionStorage|indexedDB|console\.|eval\(|new Function/);
    // O browser não converte nem soma contagens: só formata o que o servidor devolve (a única divisão é bytes -> MB para apresentar).
    assert.doesNotMatch(text, /reduce\(|\.length\s*\*|accounts\.[a-z]+\s*[-+*/]\s*accounts/);
    assert.match(text, /\/kpis\?days=/);
});

test("the KPI view states how to read the numbers in Portuguese (tu) and English", async () => {
    const text = await source("kpis.js");
    for (const key of ["submissions-are-not-unique-participants", "voluntary-samples-do-not-represent-the-market",
        "desktop-installations-without-account-are-not-visible", "sync-activity-cannot-distinguish-desktop-from-web"])
        assert.equal(text.split(`'${key}':`).length - 1, 2, `${key} must have exactly one pt and one en text`);
    assert.match(text, /Tenta novamente/);
    assert.doesNotMatch(text, /Tente novamente|Confirme/);
});

test("the KPI view is reachable only for accounts that can read customer support and requires fresh MFA to export", async () => {
    const text = await source("kpis.js");
    assert.match(text, /hasPermission\(session, 8\)/);
    assert.match(text, /hasRecentMfa\(session\)/);
    const dashboard = await source("dashboard.js");
    assert.match(dashboard, /allowed\(8\) \? \["customers", "feedback", "beta"\]/);
    assert.match(dashboard, /if \(!allowed\(8\)\) return \[text\(t\("noAccess"\)\)\]/);
    assert.match(dashboard, /mountKpis\(container/);
});

test("CSV downloads accept only the feedback and KPI export paths", async () => {
    const calls = [];
    const csv = { ok: true, status: 200, headers: { get: () => "text/csv; charset=utf-8" }, blob: async () => new Blob(["a"]) };
    const api = new AdminApi(async url => { calls.push(url); return csv; });
    globalThis.URL.createObjectURL ??= () => "blob:synthetic"; globalThis.URL.revokeObjectURL ??= () => {};
    globalThis.document = { createElement: () => ({ click() {}, remove() {} }), body: { append() {} } };
    await api.downloadCsv("/kpis/export?days=30");
    assert.deepEqual(calls, ["/api/admin/kpis/export?days=30"]);
    await assert.rejects(() => api.downloadCsv("/commercial/history"), TypeError);
    await assert.rejects(() => api.downloadCsv("/kpis/x/export?x=1"), TypeError);
    delete globalThis.document;
});

test("the feedback panel offers explicit retention deletion with MFA and confirmation, and the KPI view shows no personal data", async () => {
    const text = await source("feedback.js");
    assert.match(text, /request\('\/feedback\/retention','POST',\{confirm:true\}\)/);
    assert.match(text, /freshMfa\(\)\|\|!window\.confirm\(t\('confirmRetention'\)\)/);
    const kpis = await source("kpis.js");
    assert.doesNotMatch(kpis, /password|comment|accountId|deviceName/i);
});
