// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { findLoginFields, isSafeFillContext } from "../src/autofill/login-form.js";

test("finds username and password only in a HTTPS top-level login form", () => {
    const password = { type: "password", disabled: false, readOnly: false };
    const username = { type: "email", name: "email", autocomplete: "username", disabled: false, readOnly: false };
    const form = { querySelectorAll: () => [username, password] };
    const document = { forms: [form] };
    assert.equal(isSafeFillContext({ protocol: "https:", isTopFrame: true }), true);
    assert.deepEqual(findLoginFields(document), { username, password });
});

test("refuses HTTP, frames and password-only fields", () => {
    assert.equal(isSafeFillContext({ protocol: "http:", isTopFrame: true }), false);
    assert.equal(isSafeFillContext({ protocol: "https:", isTopFrame: false }), false);
    assert.equal(findLoginFields({ forms: [{ querySelectorAll: () => [{ type: "password", disabled: false, readOnly: false }] }] }), null);
});
