// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import vm from "node:vm";

// Formulários sintéticos: cada campo imita os atributos que o browser expõe ao content script. A deteção do ícone
// (ADR-0107) nunca pode ler valores: cada leitura de `value` é contada.
const context = { globalThis: {} };
context.globalThis = context;
for (const file of ["save-prompt/form-detection.js", "inline/field-detection.js"]) {
    vm.runInNewContext(await readFile(new URL(`../src/${file}`, import.meta.url), "utf8"), context, { filename: file });
}
const detection = context.PocketVaultInlineDetection;

let valueReads = 0;
function input(type, { name = "", id = "", autocomplete = "", placeholder = "", ariaLabel = "", form = null, visible = true, disabled = false, readOnly = false, role = null } = {}) {
    return {
        tagName: "INPUT", type, name, id, autocomplete, disabled, readOnly, visible, form,
        get value() { valueReads++; return "SYNTHETIC-ONLY-valor"; },
        getAttribute(attribute) {
            if (attribute === "placeholder") return placeholder || null;
            if (attribute === "aria-label") return ariaLabel || null;
            if (attribute === "role") return role;
            if (attribute === "autocomplete") return autocomplete || null;
            return null;
        }
    };
}
const find = fields => [...detection.findTargets(fields, { isVisible: field => field.visible !== false })];
const roles = targets => targets.map(target => `${target.role}:${target.kind}`);

test("o módulo é exposto congelado e a lista vazia não tem alvos", () => {
    assert.ok(Object.isFrozen(detection));
    assert.deepEqual(find([]), []);
    assert.deepEqual([...detection.findTargets(null, { isVisible: () => true })], []);
    assert.deepEqual([...detection.findTargets([input("password")], {})], []);
});

test("login com e-mail e password: ícone no utilizador e na password", () => {
    const form = {};
    const user = input("email", { name: "email", autocomplete: "username", form });
    const password = input("password", { name: "password", autocomplete: "current-password", form });
    const targets = find([user, password, input("checkbox", { form }), input("submit", { form })]);
    assert.deepEqual(roles(targets), ["username:login", "password:login"]);
    assert.equal(targets[0].field, user);
    assert.equal(targets[1].field, password);
});

test("login por pistas (sem autocomplete) e só password quando não há utilizador claro", () => {
    const form = {};
    const hinted = find([input("text", { id: "login-user", form }), input("password", { id: "pw", form })]);
    assert.deepEqual(roles(hinted), ["username:login", "password:login"]);
    const only = find([input("password", { name: "Passwd" })]);
    assert.deepEqual(roles(only), ["password:login"]);
});

test("um campo de pesquisa antes da password não é tratado como utilizador", () => {
    const form = {};
    const targets = find([input("text", { name: "q", placeholder: "Pesquisar", form }), input("password", { form })]);
    assert.deepEqual(roles(targets), ["password:login"]);
});

test("criação de conta: new-password ou duas passwords sem marcação dão só o ícone de gerar na primeira", () => {
    const form = {};
    const marked = find([input("email", { form }), input("password", { autocomplete: "new-password", form })]);
    assert.deepEqual(roles(marked), ["password:register"]);
    const a = input("password", { name: "pw", form: {} });
    const pair = find([input("text", { name: "user", form: a.form }), a, input("password", { name: "pw2", form: a.form })]);
    assert.deepEqual(roles(pair), ["password:register"]);
    assert.equal(pair[0].field, a);
});

test("alteração de password (atual + nova) e formulários de três campos não têm ícone", () => {
    const form = {};
    const change = find([input("password", { autocomplete: "current-password", form }), input("password", { autocomplete: "new-password", form })]);
    // new-password presente => criação/alteração: só o campo novo recebe o gerador, nunca o campo atual.
    assert.deepEqual(roles(change), ["password:register"]);
    assert.equal(change[0].field.autocomplete, "new-password");
    const three = find([input("password", { autocomplete: "current-password", form }), input("password", { form }), input("password", { form })]);
    assert.deepEqual(three, []);
    // Três passwords sem qualquer marcação (antiga, nova, confirmar): também sem ícone (B3 da revisão de segurança).
    assert.deepEqual(find([input("password", { form }), input("password", { form }), input("password", { form })]), []);
});

test("campos escondidos, desativados, só de leitura, OTP e pagamento não recebem ícone", () => {
    const form = {};
    assert.deepEqual(find([input("text", { form }), input("password", { form, visible: false })]), []);
    assert.deepEqual(find([input("password", { form, disabled: true })]), []);
    assert.deepEqual(find([input("password", { form, readOnly: true })]), []);
    assert.deepEqual(find([input("password", { name: "otp", form })]), []);
    assert.deepEqual(find([input("password", { autocomplete: "one-time-code", form })]), []);
    assert.deepEqual(find([input("text", { autocomplete: "cc-number", form }), input("password", { form })]), []);
    assert.deepEqual(find([input("text", { name: "cardnumber", form }), input("password", { form })]), []);
});

test("formulários distintos são avaliados à parte e o total de alvos é limitado", () => {
    const fields = [];
    for (let index = 0; index < 5; index++) {
        const form = {};
        fields.push(input("email", { autocomplete: "username", form }), input("password", { autocomplete: "current-password", form }));
    }
    assert.equal(find(fields).length, 4);
    const login = {};
    const register = {};
    const mixed = find([input("email", { form: login }), input("password", { form: login }), input("password", { autocomplete: "new-password", form: register })]);
    assert.deepEqual(roles(mixed), ["username:login", "password:login", "password:register"]);
});

test("MUTATION GUARD: a deteção não lê valores dos campos", () => {
    const form = {};
    valueReads = 0;
    assert.equal(find([input("email", { form }), input("password", { form }), input("password", { autocomplete: "new-password", form: {} })]).length, 3);
    assert.equal(valueReads, 0);
});

// ---- Primeira etapa de um login em duas etapas, campos sem <form> e shadow DOM aberto (ADR-0109) ----
test("primeira etapa de duas: só o utilizador, com autocomplete=username, recebe o ícone de login", () => {
    const form = {};
    assert.deepEqual(roles(find([input("email", { name: "identifier", autocomplete: "username", form })])), ["username:login"]);
    assert.deepEqual(roles(find([input("text", { name: "login_id", autocomplete: "username webauthn", form })])), ["username:login"]);
});

test("um único campo de utilizador por pista (sem autocomplete) também conta, mas não um de newsletter, pesquisa ou código", () => {
    assert.deepEqual(roles(find([input("text", { id: "login-user", form: {} })])), ["username:login"]);
    assert.deepEqual(find([input("email", { name: "newsletter_email", placeholder: "O teu e-mail para a newsletter", form: {} })]), []);
    assert.deepEqual(find([input("text", { name: "q", placeholder: "Pesquisar", form: {} })]), []);
    assert.deepEqual(find([input("text", { name: "otp", autocomplete: "one-time-code", form: {} })]), []);
    assert.deepEqual(find([input("text", { autocomplete: "cc-name", name: "account_holder", form: {} })]), []);
});

test("vários campos de e-mail sem marcação explícita não recebem ícone de utilizador (ambíguo)", () => {
    assert.deepEqual(find([input("email", { name: "email", form: {} }), input("email", { name: "email_confirm", form: {} })]), []);
});

test("criação de conta com e-mail e nome não dá ícone de utilizador (só de login explícito)", () => {
    const form = {};
    assert.deepEqual(find([input("text", { name: "first_name", form }), input("email", { name: "email", form })]), []);
});

test("campos soltos (sem <form>) formam um só grupo e funcionam como um login", () => {
    const fields = [input("email", { autocomplete: "username" }), input("password", { autocomplete: "current-password" })];
    assert.deepEqual(roles(find(fields)), ["username:login", "password:login"]);
});

test("campos em shadow roots distintos são grupos distintos", () => {
    const shadowA = { host: {} };
    const shadowB = { host: {} };
    const fields = [input("email", { autocomplete: "username" }), input("password", { autocomplete: "current-password" })];
    fields[0].getRootNode = () => shadowA;
    fields[1].getRootNode = () => shadowB;
    // Utilizador e password em shadow roots diferentes: cada um é um grupo isolado (sem par, sem ambiguidade).
    assert.deepEqual(roles(find(fields)).sort(), ["password:login", "username:login"]);
    const together = [input("email", { autocomplete: "username" }), input("password", { autocomplete: "current-password" })];
    for (const item of together) item.getRootNode = () => shadowA;
    assert.deepEqual(roles(find(together)), ["username:login", "password:login"]);
});
