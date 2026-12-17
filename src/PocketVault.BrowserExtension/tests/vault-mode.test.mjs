// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { availableVaultModes, createVaultModeStore, VaultMode } from "../src/mode/vault-mode.js";

function storage(initial = {}) {
    const values = { ...initial };
    return { local: {
        async get(key) { return { [key]: values[key] }; },
        async set(value) { Object.assign(values, value); }
    }};
}

test("Web is the default and Desktop cannot be selected before a local connection is available", async () => {
    const modes = createVaultModeStore({ storage: storage() });
    assert.equal(await modes.get(), VaultMode.WEB);
    assert.deepEqual(availableVaultModes(), { web: true, desktop: false });
    await assert.rejects(modes.select(VaultMode.DESKTOP), /DESKTOP_MODE_UNAVAILABLE/);
    assert.equal(await modes.select(VaultMode.WEB), VaultMode.WEB);
});
