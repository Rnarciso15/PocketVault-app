// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createOffscreenMessageRouter } from "../src/offscreen/message-router.js";

const extensionId = "abcdefghijklmnopabcdefghijklmnop";
const runtime = { id: extensionId, getURL: value => `chrome-extension://${extensionId}/${value}` };
const sender = { id: extensionId, url: runtime.getURL("worker/index.js") };
const operationId = "copy_operation_123";

test("abandoned offscreen clipboard preparation is cancelled and router state expires", async () => {
    let generation = 4;
    const cancelled = [];
    let commits = 0;
    const handlers = {
        PREPARE_CREDENTIAL_PASSWORD_COPY: message => ({ operationId: message.operationId, generation: message.generation }),
        COMMIT_CREDENTIAL_PASSWORD_COPY: () => { commits++; return { copied: true }; },
        CANCEL_CREDENTIAL_PASSWORD_COPY: message => { cancelled.push(message.operationId); }
    };
    const route = createOffscreenMessageRouter({ runtime, handlers, getGeneration: () => generation, invalidateGeneration: value => { generation = value; }, pendingCopyTtlMs: 5 });
    const prepare = { protocolVersion: 1, requestId: "copy_prepare_01", type: "PREPARE_CREDENTIAL_PASSWORD_COPY", generation,
        operationId, vaultId: "vault-a", pageUrl: "https://example.com/login", entryId: "123e4567-e89b-12d3-a456-426614174000",
        envelope: "b3BhcXVl", allowSubdomains: false };
    const result = await route(prepare, sender);
    assert.equal(result.type, "CREDENTIAL_COPY_PREPARED");
    await new Promise(resolve => setTimeout(resolve, 20));
    assert.deepEqual(cancelled, [operationId]);
    const commit = await route({ protocolVersion: 1, requestId: "copy_commit_01", type: "COMMIT_CREDENTIAL_PASSWORD_COPY", generation, operationId }, sender);
    assert.equal(commit.error, "INVALID_MESSAGE");
    assert.equal(commits, 0);
});
