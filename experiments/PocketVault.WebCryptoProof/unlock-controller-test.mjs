// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";

const {
    unlockFromPasswordInput
} = await import(
    "../../src/PocketVault.Web/Client/security/unlock-controller.js"
);

const emptyPasswordInput = {
    value: ""
};

await assert.rejects(
    () => unlockFromPasswordInput(
        emptyPasswordInput,
        null
    )
);

assert.equal(
    emptyPasswordInput.value,
    ""
);

const nonEmptyPasswordInput = {
    value: "synthetic-secret"
};

await assert.rejects(
    () => unlockFromPasswordInput(
        nonEmptyPasswordInput,
        null
    )
);

assert.equal(
    nonEmptyPasswordInput.value,
    ""
);

await assert.rejects(
    () => unlockFromPasswordInput(
        null,
        null
    ),
    TypeError
);

console.log(
    "PASS: controller clears the password input before unlock failure."
);

console.log(
    "PASS: controller rejects an invalid password input."
);
