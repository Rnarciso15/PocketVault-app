// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { withEditedMetadata } from "../../src/PocketVault.Web/Client/security/document-metadata.js";

// Dados sintéticos apenas.
const original = Object.freeze({
    documentId: "11111111-1111-1111-1111-111111111111",
    contentId: "22222222-2222-2222-2222-222222222222",
    fileName: "antigo.pdf",
    description: "antiga",
    mediaType: "application/pdf",
    sizeBytes: 1234,
    contentSha256: "ab".repeat(32),
    totalChunks: 3,
    createdUtc: 1_780_000_000_000,
    updatedUtc: 1_780_100_000_000,
    linkedEntryIds: ["33333333-3333-3333-3333-333333333333"],
    ciphertextBytes: 99
});
const NOW = 1_793_000_000_000;

test("apara o nome e a descrição e atualiza updatedUtc", () => {
    const edited = withEditedMetadata(original, { fileName: "  a.pdf ", description: "  nota  " }, NOW);
    assert.equal(edited.fileName, "a.pdf");
    assert.equal(edited.description, "nota");
    assert.equal(edited.updatedUtc, NOW);
});

test("descrição só com espaços passa a null", () => {
    assert.equal(withEditedMetadata(original, { fileName: "a.pdf", description: "   " }, NOW).description, null);
});

test("nome vazio ou demasiado longo é recusado", () => {
    assert.throws(() => withEditedMetadata(original, { fileName: "   ", description: "" }, NOW), /fileName/);
    assert.throws(() => withEditedMetadata(original, { fileName: "x".repeat(261), description: "" }, NOW), /fileName/);
    assert.doesNotThrow(() => withEditedMetadata(original, { fileName: "x".repeat(260), description: "" }, NOW));
});

test("não muta o original e devolve um objeto congelado", () => {
    const edited = withEditedMetadata(original, { fileName: "b.pdf", description: "" }, NOW);
    assert.notEqual(edited, original);
    assert.ok(Object.isFrozen(edited));
    assert.equal(original.fileName, "antigo.pdf");
    assert.equal(original.description, "antiga");
    assert.equal(original.updatedUtc, 1_780_100_000_000);
});

test("preserva todos os restantes campos", () => {
    const edited = withEditedMetadata(original, { fileName: "b.pdf", description: "" }, NOW);
    for (const key of ["documentId", "contentId", "mediaType", "sizeBytes", "contentSha256", "totalChunks", "createdUtc", "linkedEntryIds", "ciphertextBytes"])
        assert.deepEqual(edited[key], original[key], key);
});

test("recusa / \ e : no nome, mas aceita pontos e espaços", () => {
    for (const bad of ["a/b.pdf", "a\\b.pdf", "a:b.pdf"])
        assert.throws(() => withEditedMetadata(original, { fileName: bad, description: "" }, NOW), /fileName/, bad);
    assert.equal(withEditedMetadata(original, { fileName: "Relatório final v2.0.pdf", description: "" }, NOW).fileName, "Relatório final v2.0.pdf");
});

test("recusa um carimbo que não seja um inteiro seguro (milissegundos Unix)", () => {
    for (const bad of ["2026-10-29T12:00:00.000Z", 1.5, NaN, undefined, null])
        assert.throws(() => withEditedMetadata(original, { fileName: "a.pdf", description: "" }, bad), /updatedUtc/);
});
