// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { consumePasswordResetToken } from "../../src/PocketVault.Web/Client/security/account-password-recovery.js";

test("password reset token is read from the fragment and removed from browser history", () => {
    const path = { hash: `#reset=${"A".repeat(43)}`, pathname: "/account/password-reset", search: "", };
    const history = { state: { keep: true }, replaced: null, replaceState(state, title, url) { this.replaced = { state, title, url }; } };

    assert.equal(consumePasswordResetToken(path, history), "A".repeat(43));
    assert.deepEqual(history.replaced, { state: { keep: true }, title: "", url: "/account/password-reset" });
});

test("password reset fragment is cleared even when its token is invalid", () => {
    const path = { hash: "#reset=short", pathname: "/en/account/password-reset", search: "?reset=another-secret" };
    let replaced;
    const history = { state: null, replaceState(_state, _title, url) { replaced = url; } };

    assert.equal(consumePasswordResetToken(path, history), null);
    assert.equal(replaced, "/en/account/password-reset");
});

test("password reset page explains account password transmission without collecting the master password", async () => {
    const markup = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/AccountPasswordRecovery.razor", import.meta.url), "utf8");
    assert.match(markup, /palavra-passe da conta é enviada ao servidor.*mesmo valor será enviado/i);
    assert.match(markup, /account password is sent to the server.*same value will be sent/i);
    assert.doesNotMatch(markup, /data-password-reset-master|name="masterPassword"/i);
});
