// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { inflateRawSync } from "node:zlib";
import { buildZip } from "../pack.mjs";

test("the zip is deterministic and its entries inflate to the original bytes", () => {
    const entries = [{ name: "a/b.txt", data: Buffer.from("olá") }, { name: "m.json", data: Buffer.from("{}") }];
    const first = buildZip(entries), second = buildZip(entries);
    assert.deepEqual(first, second);
    assert.equal(first.readUInt32LE(0), 0x04034b50);
    const size = first.readUInt32LE(18), nameLength = first.readUInt16LE(26);
    assert.equal(inflateRawSync(first.subarray(30 + nameLength, 30 + nameLength + size)).toString("utf8"), "olá");
    assert.equal(first.readUInt16LE(first.length - 22 + 10), 2);
});
