// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { otpauthHref } from "../../src/PocketVault.Web/Client/security/otpauth-href.js";

test("só o esquema otpauth: é aceite no link de inscrição TOTP", () => {
    const ok = "otpauth://totp/PocketVault:synthetic?secret=JBSWY3DPEHPK3PXP&issuer=PocketVault";
    assert.equal(otpauthHref(ok), ok);
    for (const bad of ["javascript:alert(1)", "data:text/html,x", "https://exemplo.invalido/x", "//exemplo.invalido", "otpauth", "", null, undefined, 5, {}])
        assert.equal(otpauthHref(bad), null, String(bad));
    assert.equal(otpauthHref("otpauth://totp/" + "a".repeat(3000)), null);
});
