// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { CONSENT_KEY, OPTIONAL_CATEGORIES, TEXT_VERSION, createConsentStore } from "../../design-system/components/consent/consent-banner.js";

// Base partilhada do banner de cookies/armazenamento local: lógica da escolha, sem DOM.

const now = () => new Date("2026-11-11T10:00:00.000Z");

function memoryStorage(initial = {}) {
    const data = new Map(Object.entries(initial));
    return {
        data,
        getItem: key => (data.has(key) ? data.get(key) : null),
        setItem: (key, value) => { data.set(key, String(value)); },
        removeItem: key => { data.delete(key); }
    };
}

const store = (storage, extra = {}) => createConsentStore({ storage: () => storage, now, optionalCategories: ["analytics"], ...extra });

test("hoje não existe nenhuma categoria opcional e nada opcional está ativo por omissão", () => {
    assert.deepEqual(OPTIONAL_CATEGORIES, []);
    const sut = store(memoryStorage());
    assert.equal(sut.read(), null);
    assert.equal(sut.isAllowed("analytics"), false);
    assert.equal(sut.isAllowed("necessary"), true);
});

test("recusar guarda a escolha com chave própria, versão do texto e data, e mantém as opcionais desligadas", () => {
    const storage = memoryStorage();
    const decision = store(storage).save("declined");
    assert.deepEqual([...storage.data.keys()], [CONSENT_KEY]);
    assert.equal(CONSENT_KEY, "pocketvault.consent");
    const saved = JSON.parse(storage.data.get(CONSENT_KEY));
    assert.deepEqual(saved, { schema: 1, textVersion: TEXT_VERSION, choice: "declined", categories: { analytics: false }, at: "2026-11-11T10:00:00.000Z" });
    assert.deepEqual(decision, saved);
    assert.equal(store(storage).isAllowed("analytics"), false);
});

test("aceitar liga as categorias opcionais declaradas e só essas", () => {
    const storage = memoryStorage();
    store(storage).save("accepted");
    const reread = store(storage);
    assert.equal(reread.read().choice, "accepted");
    assert.equal(reread.isAllowed("analytics"), true);
    assert.equal(reread.isAllowed("marketing"), false);
});

test("uma escolha feita com outra versão do texto, ou ilegível, volta a perguntar", () => {
    const stale = { schema: 1, textVersion: "2020-01-01", choice: "accepted", categories: { analytics: true }, at: "2020-01-01T00:00:00.000Z" };
    assert.equal(store(memoryStorage({ [CONSENT_KEY]: JSON.stringify(stale) })).read(), null);
    assert.equal(store(memoryStorage({ [CONSENT_KEY]: JSON.stringify(stale) })).isAllowed("analytics"), false);
    for (const bad of ["{", "null", "[]", "\"accepted\"", JSON.stringify({ ...stale, textVersion: TEXT_VERSION, choice: "maybe" })])
        assert.equal(store(memoryStorage({ [CONSENT_KEY]: bad })).read(), null, bad);
});

test("valores adulterados não ligam categorias: só um booleano true numa escolha aceite conta", () => {
    const tampered = { schema: 1, textVersion: TEXT_VERSION, choice: "declined", categories: { analytics: true }, at: "2026-11-11T10:00:00.000Z" };
    assert.equal(store(memoryStorage({ [CONSENT_KEY]: JSON.stringify(tampered) })).isAllowed("analytics"), false);
    const loose = { ...tampered, choice: "accepted", categories: { analytics: "yes" } };
    assert.equal(store(memoryStorage({ [CONSENT_KEY]: JSON.stringify(loose) })).isAllowed("analytics"), false);
});

test("sem armazenamento (bloqueado, a lançar ou ausente) a escolha dura só nesta página e nada rebenta", () => {
    const throwing = { getItem() { throw new Error("bloqueado"); }, setItem() { throw new Error("bloqueado"); } };
    for (const provider of [() => throwing, () => { throw new Error("acesso negado"); }, () => null]) {
        const sut = createConsentStore({ storage: provider, now, optionalCategories: ["analytics"] });
        assert.equal(sut.read(), null);
        sut.save("declined");
        assert.equal(sut.read().choice, "declined");
        assert.equal(sut.isAllowed("analytics"), false);
    }
});

test("a lógica partilhada não tem rede, cookies nem HTML dinâmico", () => {
    const source = readFileSync(new URL("../../design-system/components/consent/consent-banner.js", import.meta.url), "utf8");
    for (const forbidden of [/\bfetch\s*\(/, /XMLHttpRequest/, /sendBeacon/, /WebSocket/, /EventSource/, /new Image\b/, /document\.cookie/, /innerHTML|outerHTML|insertAdjacentHTML/, /\beval\s*\(|new Function/, /https?:\/\/(?!www\.w3\.org)/, /\bimport\s*\(/, /^import\s/m])
        assert.doesNotMatch(source, forbidden, String(forbidden));
});
