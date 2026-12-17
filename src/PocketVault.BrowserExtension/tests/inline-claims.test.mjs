// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createInlineMenuClaims } from "../src/worker/inline-menu-claims.js";

const id = "abcdefghijklmnopabcdefghijklmnop";
const runtime = { id, getURL: path => `chrome-extension://${id}/${path}` };
const NONCE = "123e4567-e89b-12d3-a456-426614174000";
const content = { id, tab: { id: 7 }, frameId: 0, documentId: "doc-top", url: "https://www.example.com/entrar" };
const menu = (kind = "login", extra = {}) => ({ id, tab: { id: 7 }, frameId: 3, documentId: "doc-menu", url: `${runtime.getURL("inline/menu.html")}#${kind}`, ...extra });
const claim = (extra = {}) => ({ type: "INLINE_MENU_CLAIM", requestId: "r1", nonce: NONCE, kind: "login", ...extra });
const hello = (extra = {}) => ({ type: "INLINE_MENU_HELLO", requestId: "r2", nonce: NONCE, ...extra });
const source = { tabId: 7, frameId: 3, documentId: "doc-menu" };

function setup() {
    let clock = 1000;
    const claims = createInlineMenuClaims({ runtime, now: () => clock });
    return { claims, advance: ms => { clock += ms; } };
}

test("fluxo legítimo: reivindicação do content script + HELLO do iframe com o nonce associa o menu uma só vez", () => {
    const { claims } = setup();
    assert.equal(claims.binding(source), null);
    assert.equal(claims.handle(claim(), content).ok, true);
    assert.equal(claims.handle(hello(), menu()).ok, true);
    assert.deepEqual({ kind: claims.binding(source).kind, top: claims.binding(source).topDocumentId }, { kind: "login", top: "doc-top" });
    assert.equal(claims.handle(hello(), menu()).ok, false, "o nonce é de uso único");
});

test("M1: um iframe embutido pela página não tem nonce, por isso nunca é associado", () => {
    const { claims } = setup();
    assert.equal(claims.handle(hello({ nonce: "x".repeat(20) }), menu()).ok, false);
    claims.handle(claim(), content);
    assert.equal(claims.handle(hello({ nonce: "y".repeat(20) }), menu()).ok, false);
    assert.equal(claims.binding(source), null);
});

test("outro frame do menu no mesmo separador, outro documento ou outro separador não herdam a associação", () => {
    const { claims } = setup();
    claims.handle(claim(), content);
    claims.handle(hello(), menu());
    for (const other of [{ ...source, frameId: 4 }, { ...source, documentId: "doc-outro" }, { ...source, tabId: 8 }, { ...source, documentId: null }]) assert.equal(claims.binding(other), null);
});

test("a reivindicação só vale do frame de topo do separador, com página HTTPS/loopback, e o tipo tem de coincidir com o fragmento", () => {
    const { claims } = setup();
    for (const sender of [{ ...content, frameId: 2 }, { ...content, tab: undefined }, { ...content, id: "outraoutraoutraoutraoutraoutraou" }, { ...content, url: "http://www.example.com/" },
        { ...content, url: `${runtime.getURL("popup/index.html")}`, tab: { id: 7 } }, { ...content, documentId: undefined }]) {
        assert.equal(claims.handle(claim(), sender).ok, false);
    }
    assert.equal(claims.handle(claim({ kind: "admin" }), content).ok, false);
    assert.equal(claims.handle(claim({ nonce: "curto" }), content).ok, false);
    assert.equal(claims.handle(claim(), { ...content, url: "http://127.0.0.1:8080/x" }).ok, true);
    assert.equal(claims.handle(hello(), menu("register")).ok, false, "fragmento diferente do tipo reivindicado");
    assert.equal(claims.handle(hello(), menu("login", { frameId: 0 })).ok, false);
});

test("reivindicação e associação expiram", () => {
    const { claims, advance } = setup();
    claims.handle(claim(), content);
    advance(11_000);
    assert.equal(claims.handle(hello(), menu()).ok, false);
    claims.handle(claim(), content);
    claims.handle(hello(), menu());
    advance(131_000);
    assert.equal(claims.binding(source), null);
});

test("uma nova reivindicação ou fechar o separador remove a associação anterior", () => {
    const { claims } = setup();
    claims.handle(claim(), content);
    claims.handle(hello(), menu());
    claims.handle(claim({ nonce: "z".repeat(20) }), content);
    assert.equal(claims.binding(source), null);
    claims.handle(hello({ nonce: "z".repeat(20) }), menu());
    assert.ok(claims.binding(source));
    claims.release(7);
    assert.equal(claims.binding(source), null);
});
