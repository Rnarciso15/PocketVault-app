// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import vm from "node:vm";

// Formulários sintéticos: cada campo imita os atributos que o browser expõe ao content script.
const source = await readFile(new URL("../src/save-prompt/form-detection.js", import.meta.url), "utf8");
const context = { globalThis: {} };
context.globalThis = context;
vm.runInNewContext(source, context, { filename: "form-detection.js" });
const detection = context.PocketVaultSavePromptDetection;

function input(type, { name = "", id = "", autocomplete = "", value = "", placeholder = "", ariaLabel = "", role = null, visible = true } = {}) {
    return {
        tagName: "INPUT", type, name, id, autocomplete, value, disabled: false, readOnly: false, visible,
        getAttribute(attribute) {
            if (attribute === "placeholder") return placeholder || null;
            if (attribute === "aria-label") return ariaLabel || null;
            if (attribute === "role") return role;
            if (attribute === "autocomplete") return autocomplete || null;
            return null;
        }
    };
}
const classify = fields => detection.classifyFields(fields, { isVisible: field => field.visible !== false });

test("detection module is exposed frozen and without side effects", () => {
    assert.ok(Object.isFrozen(detection));
    assert.equal(typeof detection.classifyFields, "function");
});

test("typical login with email and password is a login", () => {
    const user = input("email", { name: "email", autocomplete: "username", value: "ana@example.test" });
    const password = input("password", { name: "password", autocomplete: "current-password", value: "Synthetic-1" });
    const result = classify([user, password, input("checkbox", { name: "remember" }), input("submit")]);
    assert.equal(result.kind, "login");
    assert.equal(result.username, "ana@example.test");
    assert.equal(result.password, "Synthetic-1");
});

test("login by hints without autocomplete", () => {
    const result = classify([input("text", { id: "login-user", value: "ana" }), input("password", { id: "pw", value: "Synthetic-1" })]);
    assert.equal(result.kind, "login");
    assert.equal(result.username, "ana");
});

test("autocomplete=off is only a hint and does not suppress a login", () => {
    const result = classify([input("text", { name: "username", autocomplete: "off", value: "ana" }), input("password", { name: "password", autocomplete: "off", value: "Synthetic-1" })]);
    assert.equal(result?.kind, "login");
});

test("password-only step (two-step login) keeps an empty username", () => {
    const result = classify([input("password", { name: "Passwd", value: "Synthetic-1" })]);
    assert.equal(result.kind, "login");
    assert.equal(result.username, "");
});

test("registration with confirmation is a register", () => {
    const result = classify([
        input("email", { name: "email", value: "ana@example.test" }),
        input("password", { name: "password", autocomplete: "new-password", value: "Synthetic-New-1" }),
        input("password", { name: "password_confirmation", autocomplete: "new-password", value: "Synthetic-New-1" })
    ]);
    assert.equal(result.kind, "register");
    assert.equal(result.password, "Synthetic-New-1");
});

test("registration with mismatching confirmation is not offered", () => {
    assert.equal(classify([
        input("email", { name: "email", value: "ana@example.test" }),
        input("password", { name: "password", value: "Synthetic-New-1" }),
        input("password", { name: "confirm", value: "Synthetic-New-2" })
    ]), null);
});

test("single new-password field is a register", () => {
    const result = classify([input("email", { name: "email", value: "ana@example.test" }), input("password", { autocomplete: "new-password", value: "Synthetic-New-1" })]);
    assert.equal(result.kind, "register");
});

test("change password with current + new + confirm marked by autocomplete", () => {
    const result = classify([
        input("password", { name: "old", autocomplete: "current-password", value: "Synthetic-Old-1" }),
        input("password", { name: "new", autocomplete: "new-password", value: "Synthetic-New-1" }),
        input("password", { name: "confirm", autocomplete: "new-password", value: "Synthetic-New-1" })
    ]);
    assert.equal(result.kind, "change");
    assert.equal(result.password, "Synthetic-New-1");
    assert.equal("currentPassword" in result, false, "a password atual nunca é devolvida");
});

test("change password with three unmarked fields uses the odd one out as current", () => {
    const result = classify([
        input("password", { name: "a", value: "Synthetic-Old-1" }),
        input("password", { name: "b", value: "Synthetic-New-1" }),
        input("password", { name: "c", value: "Synthetic-New-1" })
    ]);
    assert.equal(result.kind, "change");
    assert.equal(result.password, "Synthetic-New-1");
});

test("change with current + new (no confirm) needs explicit autocomplete", () => {
    const explicit = classify([
        input("password", { autocomplete: "current-password", value: "Synthetic-Old-1" }),
        input("password", { autocomplete: "new-password", value: "Synthetic-New-1" })
    ]);
    assert.equal(explicit.kind, "change");
    assert.equal(explicit.password, "Synthetic-New-1");
    assert.equal(classify([input("password", { value: "Synthetic-Old-1" }), input("password", { value: "Synthetic-New-1" })]), null);
});

test("change with new and confirm different is not offered", () => {
    assert.equal(classify([
        input("password", { autocomplete: "current-password", value: "Synthetic-Old-1" }),
        input("password", { autocomplete: "new-password", value: "Synthetic-New-1" }),
        input("password", { autocomplete: "new-password", value: "Synthetic-New-2" })
    ]), null);
});

test("three distinct unmarked passwords are ambiguous", () => {
    assert.equal(classify([input("password", { value: "a-1" }), input("password", { value: "b-2" }), input("password", { value: "c-3" })]), null);
});

test("more than three passwords are ambiguous", () => {
    assert.equal(classify(Array.from({ length: 4 }, () => input("password", { value: "Synthetic-1" }))), null);
});

test("payment forms are never offered, even with password-typed fields", () => {
    for (const fields of [
        [input("text", { autocomplete: "cc-number", value: "4111111111111111" }), input("password", { autocomplete: "cc-csc", value: "123" })],
        [input("text", { name: "email", value: "ana@example.test" }), input("password", { value: "Synthetic-1" }), input("text", { autocomplete: "cc-exp", value: "12/30" })],
        [input("password", { name: "cvv", value: "123" })],
        [input("password", { id: "card-cvc", value: "123" })],
        [input("text", { name: "username", value: "ana" }), input("password", { value: "Synthetic-1" }), input("text", { name: "iban", value: "PT50000000000000000000000" })],
        [input("text", { name: "username", value: "ana", autocomplete: "off" }), input("password", { name: "card_number", autocomplete: "off", value: "4111" })]
    ]) assert.equal(classify(fields), null);
});

test("one-time codes and 2FA fields are ignored", () => {
    assert.equal(classify([input("text", { autocomplete: "one-time-code", value: "123456" })]), null);
    assert.equal(classify([input("password", { autocomplete: "one-time-code", value: "123456" })]), null);
    assert.equal(classify([input("password", { name: "otp", value: "123456" })]), null);
    assert.equal(classify([input("password", { name: "totp_code", value: "123456" })]), null);
    assert.equal(classify([input("password", { name: "pin", value: "1234" })]), null);
    assert.equal(classify([input("tel", { name: "mfa", value: "123456" })]), null);
});

test("login form with an extra OTP field still detects the login password only", () => {
    const result = classify([
        input("text", { name: "username", value: "ana" }),
        input("password", { name: "password", value: "Synthetic-1" }),
        input("text", { name: "otp", autocomplete: "one-time-code", value: "123456" })
    ]);
    assert.equal(result.kind, "login");
    assert.equal(result.password, "Synthetic-1");
});

test("search fields are not usernames and search-only forms are ignored", () => {
    assert.equal(classify([input("search", { name: "q", value: "query" })]), null);
    const result = classify([input("search", { name: "q", value: "query" }), input("text", { role: "searchbox", name: "user-search", value: "x" }), input("password", { value: "Synthetic-1" })]);
    assert.equal(result.kind, "login");
    assert.equal(result.username, "");
});

test("several username candidates without explicit autocomplete are ambiguous", () => {
    assert.equal(classify([
        input("text", { name: "username", value: "ana" }),
        input("email", { name: "email", value: "ana@example.test" }),
        input("password", { value: "Synthetic-1" })
    ]), null);
});

test("explicit username autocomplete wins over hint candidates", () => {
    const result = classify([
        input("text", { name: "login_hint", value: "x" }),
        input("email", { name: "email", autocomplete: "username", value: "ana@example.test" }),
        input("password", { value: "Synthetic-1" })
    ]);
    assert.equal(result.username, "ana@example.test");
});

test("empty, hidden, disabled or oversized passwords are ignored", () => {
    assert.equal(classify([input("text", { name: "username", value: "ana" }), input("password", { value: "" })]), null);
    assert.equal(classify([input("text", { name: "username", value: "ana" }), input("password", { value: "Synthetic-1", visible: false })]), null);
    const disabled = input("password", { value: "Synthetic-1" });
    disabled.disabled = true;
    assert.equal(classify([disabled]), null);
    assert.equal(classify([input("password", { value: "x".repeat(4097) })]), null);
    assert.equal(classify([input("text", { name: "username", value: "u".repeat(2049) }), input("password", { value: "Synthetic-1" })]), null);
});

test("hostile field objects never throw", () => {
    const hostile = { get type() { throw new Error("boom"); } };
    assert.equal(classify([hostile, null, 7, input("password", { value: "Synthetic-1" })])?.kind, "login");
    assert.equal(detection.classifyFields(null, { isVisible: () => true }), null);
    assert.equal(detection.classifyFields([input("password", { value: "x" })], { isVisible: () => { throw new Error("x"); } }), null);
});

test("result exposes only kind, username, password and the field references", () => {
    const result = classify([input("text", { name: "username", value: "ana" }), input("password", { value: "Synthetic-1" })]);
    assert.deepEqual(Object.keys(result).sort(), ["kind", "password", "passwordField", "username", "usernameField"]);
});
