// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { generatePassword } from "../src/popup/password-generator.js";

function bytesFrom(value) { return size => new Uint8Array(size).fill(value); }

test("generator enforces bounds and includes every requested character category", () => {
    assert.throws(() => generatePassword({ length: 11 }), /INVALID_PASSWORD_LENGTH/);
    assert.throws(() => generatePassword({ length: 65 }), /INVALID_PASSWORD_LENGTH/);
    for (const length of [12, 20, 64]) {
        const value = generatePassword({ length, randomBytes: bytesFrom(17) });
        assert.equal(value.length, length);
        assert.match(value, /[A-Z]/);
        assert.match(value, /[a-z]/);
        assert.match(value, /\d/);
        assert.match(value, /[^A-Za-z0-9]/);
    }
});

test("optional ambiguous characters are excluded and rejection sampling discards biased bytes", () => {
    const values = [new Uint8Array([255]), ...Array.from({ length: 40 }, () => new Uint8Array([18]))];
    const value = generatePassword({ length: 12, excludeAmbiguous: true, randomBytes: () => values.shift() ?? new Uint8Array([18]) });
    assert.equal(value.length, 12);
    assert.doesNotMatch(value, /[Il1O0]/);
    assert.equal(values.length < 40, true);
});
