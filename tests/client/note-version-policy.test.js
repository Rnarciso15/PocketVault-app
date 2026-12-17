// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import {
    MAX_VERSIONS, MAX_VERSION_AGE_MS, SNAPSHOT_INTERVAL_MS, versionPayload, versionsToKeep, shouldSnapshot
} from "../../src/PocketVault.Web/Client/security/note-version-policy.js";

// Testes de CONTRATO do ADR-0072 (proposto): política pura do histórico de versões. Sem armazenamento. Dados sintéticos.

const DAY = 24 * 60 * 60 * 1000;
const NOW = Date.UTC(2026, 10, 11, 12);
const version = (index, ageMs) => ({ versionId: `v${index}`, createdUtc: new Date(NOW - ageMs).toISOString() });

test("limites aceites: 50 versões, 90 dias, no máximo uma versão a cada 10 minutos", () => {
    assert.equal(MAX_VERSIONS, 50);
    assert.equal(MAX_VERSION_AGE_MS, 90 * DAY);
    assert.equal(SNAPSHOT_INTERVAL_MS, 10 * 60 * 1000);
});

test("cria-se uma versão do estado anterior só quando o conteúdo ou o título mudou e passou o intervalo", () => {
    const before = { title: "Plano", content: "a" };
    assert.equal(shouldSnapshot(before, { title: "Plano", content: "a" }, null, NOW), false, "nada mudou");
    assert.equal(shouldSnapshot(before, { title: "Plano", content: "b" }, null, NOW), true, "primeira versão");
    assert.equal(shouldSnapshot(before, { title: "Plano 2", content: "a" }, NOW - 11 * 60 * 1000, NOW), true);
    assert.equal(shouldSnapshot(before, { title: "Plano", content: "b" }, NOW - 5 * 60 * 1000, NOW), false, "gravações seguidas juntam-se");
    assert.equal(shouldSnapshot(before, { title: "Plano", content: "b" }, NOW - 5 * 60 * 1000, NOW, { restoring: true }), true, "restaurar cria sempre versão");
});

test("retenção: as 50 mais recentes e nenhuma com mais de 90 dias, mas a mais recente fica sempre", () => {
    const many = Array.from({ length: 60 }, (_, index) => version(index, index * 60 * 1000));
    const kept = versionsToKeep(many, NOW);
    assert.equal(kept.length, 50);
    assert.deepEqual(kept.map(item => item.versionId), many.slice(0, 50).map(item => item.versionId));
    const old = [version(1, 91 * DAY), version(2, 100 * DAY), version(3, 10 * DAY)];
    assert.deepEqual(versionsToKeep(old, NOW).map(item => item.versionId), ["v3"]);
    assert.deepEqual(versionsToKeep([version(9, 400 * DAY)], NOW).map(item => item.versionId), ["v9"], "a única (mais recente) nunca se perde");
    assert.deepEqual(versionsToKeep([], NOW), []);
});

test("payload em claro da versão (antes de cifrar): esquema 1, só Markdown em texto simples", () => {
    const payload = versionPayload({ noteId: "11111111-1111-4111-8111-111111111111", title: "T", content: "# x", revision: 7n }, NOW);
    assert.deepEqual(Object.keys(payload), ["schema", "noteId", "title", "content", "createdUtc", "sourceRevision"]);
    assert.equal(payload.schema, 1);
    assert.equal(payload.sourceRevision, "7");
    assert.equal(payload.createdUtc, new Date(NOW).toISOString());
    assert.throws(() => versionPayload({ noteId: "x", title: "T", content: "c", revision: 1n }, NOW), /noteId/);
});

test("a política é pura: não cifra, não guarda e não faz pedidos", async () => {
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/note-version-policy.js", import.meta.url), "utf8");
    assert.doesNotMatch(source, /fetch\(|indexedDB|localStorage|crypto\.|encrypt|import /);
});
