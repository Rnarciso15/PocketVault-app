// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { countInRange, createPwnedChecker, sha1Parts } from "../../src/PocketVault.Web/Client/security/pwned-check.js";

test("SHA-1 dividido em prefixo e sufixo (vetor público de «password»)", async () => {
    const parts = await sha1Parts("password");
    assert.equal(parts.prefix, "5BAA6");
    assert.equal(parts.suffix, "1E4C9B93F3F0682250B6CF8331B7EE68FD8");
    await assert.rejects(sha1Parts(""));
});

test("a contagem ignora enchimento, linhas inválidas e maiúsculas/minúsculas", () => {
    const suffix = "1E4C9B93F3F0682250B6CF8331B7EE68FD8";
    assert.equal(countInRange(`AAAA:1\r\n${suffix.toLowerCase()}:42\r\n`, suffix), 42);
    assert.equal(countInRange(`${suffix}:0\r\nlixo`, suffix), 0);
    assert.equal(countInRange(`${suffix}:abc`, suffix), 0);
    assert.equal(countInRange("", suffix), 0);
});

test("só o prefixo é pedido e o resultado vem da comparação local; uma falha nunca vira «segura»", async () => {
    const asked = [];
    const checker = createPwnedChecker({ fetchRange: async prefix => { asked.push(prefix); return "1E4C9B93F3F0682250B6CF8331B7EE68FD8:9001\r\n"; } });
    assert.equal(await checker.check("password"), 9001);
    assert.equal(await checker.check("synthetic-never-seen-12345"), 0);
    assert.ok(asked.every(prefix => /^[0-9A-F]{5}$/.test(prefix)));
    await assert.rejects(createPwnedChecker({ fetchRange: async () => { throw new Error("rede"); } }).check("password"));
});
