// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { renderOtpCode } from "../../src/PocketVault.Web/Client/security/otp-code-field.js";

test("renders each numeric OTP character in its own display cell", () => {
    const cells = Array.from({ length: 6 }, () => ({ textContent: "" }));
    const input = {
        value: "12a 3456",
        parentElement: { querySelectorAll: selector => selector === "[data-otp-digit]" ? cells : [] }
    };

    renderOtpCode(input);

    assert.deepEqual(cells.map(cell => cell.textContent), ["1", "2", "3", "4", "5", "6"]);
});

test("clearing the OTP input clears all display cells", () => {
    const cells = Array.from({ length: 6 }, () => ({ textContent: "" }));
    const input = {
        value: "",
        parentElement: { querySelectorAll: () => cells }
    };

    renderOtpCode(input);

    assert.deepEqual(cells.map(cell => cell.textContent), ["", "", "", "", "", ""]);
});

test("only the OTP digit under the focused caret is highlighted", () => {
    const cells = Array.from({ length: 6 }, () => ({ textContent: "", attributes: {}, setAttribute(name, value) { this.attributes[name] = value; }, removeAttribute(name) { delete this.attributes[name]; } }));
    const field = { attributes: {}, setAttribute(name, value) { this.attributes[name] = value; }, removeAttribute(name) { delete this.attributes[name]; }, querySelectorAll: selector => selector === "[data-otp-digit]" ? cells : [] };
    const input = { value: "123", selectionStart: 2, matches: selector => selector === ":focus", parentElement: field };

    renderOtpCode(input);

    assert.deepEqual(cells.map(cell => cell.attributes["data-otp-active"]), [undefined, undefined, "true", undefined, undefined, undefined]);
    assert.equal(field.attributes["data-otp-focused"], "true");

    input.matches = () => false;
    renderOtpCode(input);
    assert.deepEqual(cells.map(cell => cell.attributes["data-otp-active"]), Array(6).fill(undefined));
    assert.equal(field.attributes["data-otp-focused"], undefined);
});

import { bindOtpCodeField, mergePastedDigits, otpDigitsFromText, setOtpInvalid } from "../../src/PocketVault.Web/Client/security/otp-code-field.js";

test("a colagem do código completo descarta separadores e texto e nunca passa de seis dígitos", () => {
    assert.equal(otpDigitsFromText("123 456"), "123456");
    assert.equal(otpDigitsFromText("Código: 123-456"), "123456");
    assert.equal(mergePastedDigits("", 0, 0, "123456789"), "123456");
    assert.equal(mergePastedDigits("12", 2, 2, "3456"), "123456");
    assert.equal(mergePastedDigits("123456", 0, 6, " 654 321 "), "654321");
    assert.equal(mergePastedDigits("12", 1, 1, "x"), "12");
});

test("bindOtpCodeField: a colagem preenche o campo, atualiza as células e limpa o erro", () => {
    const listeners = {};
    const cells = Array.from({ length: 6 }, () => ({ textContent: "", setAttribute() {}, removeAttribute() {} }));
    const field = { attributes: {}, setAttribute(n, v) { this.attributes[n] = v; }, removeAttribute(n) { delete this.attributes[n]; }, querySelectorAll: () => cells };
    const input = {
        value: "", selectionStart: 0, selectionEnd: 0, parentElement: field, attrs: {},
        matches: () => true,
        setAttribute(n, v) { this.attrs[n] = v; }, removeAttribute(n) { delete this.attrs[n]; },
        addEventListener(name, fn) { (listeners[name] ??= []).push(fn); },
        dispatchEvent(event) { for (const fn of listeners[event.type] ?? []) fn(event); return true; }
    };
    bindOtpCodeField(input);
    setOtpInvalid(input, true);
    assert.equal(input.attrs["aria-invalid"], "true");
    assert.equal(field.attributes["data-otp-invalid"], "true");

    let prevented = false;
    for (const fn of listeners.paste) fn({ clipboardData: { getData: () => "Código 123 456" }, preventDefault() { prevented = true; } });
    assert.equal(prevented, true);
    assert.equal(input.value, "123456");
    assert.deepEqual(cells.map(c => c.textContent), ["1", "2", "3", "4", "5", "6"]);
    assert.equal(input.attrs["aria-invalid"], undefined, "editar limpa o estado de erro");
    assert.equal(field.attributes["data-otp-invalid"], undefined);
});
