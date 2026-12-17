// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { transitionAccountState } from "../src/session/account-state.js";
import { transitionVaultState } from "../src/session/vault-state.js";

test("account state accepts the sign-in sequence and fails closed on cancel/logout", () => {
    let state = { status: "SIGNED_OUT", generation: 0 };
    state = transitionAccountState(state, { type: "AUTH_BEGIN" });
    assert.deepEqual(state, { status: "AUTH_PENDING", generation: 0 });
    state = transitionAccountState(state, { type: "AUTH_SUCCESS" });
    assert.equal(state.status, "AUTHENTICATED");
    state = transitionAccountState(state, { type: "LOGOUT" });
    assert.deepEqual(state, { status: "SIGNED_OUT", generation: 1 });
    assert.deepEqual(transitionAccountState(state, { type: "AUTH_CANCEL" }), state);
});

test("vault lock invalidates generation synchronously and stale unlock cannot restore access", () => {
    let state = { status: "LOCKED", generation: 0 };
    state = transitionVaultState(state, { type: "UNLOCK_BEGIN" });
    assert.equal(state.status, "UNLOCKING");
    state = transitionVaultState(state, { type: "UNLOCK_SUCCESS", generation: 0 });
    assert.equal(state.status, "UNLOCKED");
    state = transitionVaultState(state, { type: "LOCK_BEGIN" });
    assert.deepEqual(state, { status: "LOCKING", generation: 1 });
    assert.deepEqual(transitionVaultState(state, { type: "UNLOCK_SUCCESS", generation: 0 }), state);
    assert.equal(transitionVaultState(state, { type: "LOCK_COMPLETE", generation: 1 }).status, "LOCKED");
});

test("invalid transitions and failed or cancelled unlocks remain locked", () => {
    const locked = { status: "LOCKED", generation: 0 };
    assert.deepEqual(transitionVaultState(locked, { type: "UNLOCK_SUCCESS", generation: 0 }), locked);
    assert.deepEqual(transitionVaultState(locked, { type: "LOCK_COMPLETE", generation: 0 }), locked);
    const pending = transitionVaultState(locked, { type: "UNLOCK_BEGIN" });
    assert.deepEqual(transitionVaultState(pending, { type: "UNLOCK_FAILED", generation: 0 }), locked);
    assert.deepEqual(transitionVaultState(pending, { type: "UNLOCK_CANCEL", generation: 0 }), locked);
});

test("prepared unlock state invalidates on vault change, cancellation, expiry and context loss", () => {
    let state = { status: "LOCKED", generation: 0 };
    state = transitionVaultState(state, { type: "PREPARE_BEGIN", operationId: "op-a", vaultId: "vault-a" });
    assert.deepEqual(state, { status: "PREPARING", generation: 0, operationId: "op-a", vaultId: "vault-a" });
    state = transitionVaultState(state, { type: "PREPARE_SUCCESS", operationId: "op-a", generation: 0, expiresAt: 60_000 });
    assert.equal(state.status, "PREPARED");
    assert.deepEqual(transitionVaultState(state, { type: "PREPARE_SUCCESS", operationId: "old", generation: 0, expiresAt: 60_000 }), state);
    state = transitionVaultState(state, { type: "UNLOCK_BEGIN", operationId: "op-a", generation: 0, now: 59_999 });
    assert.equal(state.status, "UNLOCKING");
    state = transitionVaultState(state, { type: "UNLOCK_CANCEL", operationId: "op-a", generation: 0 });
    assert.deepEqual(state, { status: "LOCKED", generation: 1 });
    assert.deepEqual(transitionVaultState(state, { type: "UNLOCK_SUCCESS", operationId: "op-a", generation: 0 }), state);

    let concurrent = { status: "LOCKED", generation: 0 };
    concurrent = transitionVaultState(concurrent, { type: "PREPARE_BEGIN", operationId: "op-old", vaultId: "vault-a" });
    concurrent = transitionVaultState(concurrent, { type: "PREPARE_SUCCESS", operationId: "op-old", generation: 0, expiresAt: 100 });
    concurrent = transitionVaultState(concurrent, { type: "UNLOCK_BEGIN", operationId: "op-old", generation: 0, now: 50 });
    concurrent = transitionVaultState(concurrent, { type: "PREPARE_BEGIN", operationId: "op-new", vaultId: "vault-b" });
    assert.deepEqual(concurrent, { status: "PREPARING", generation: 1, operationId: "op-new", vaultId: "vault-b" });
    assert.deepEqual(transitionVaultState(concurrent, { type: "UNLOCK_SUCCESS", operationId: "op-old", generation: 0 }), concurrent);

    state = transitionVaultState(state, { type: "PREPARE_BEGIN", operationId: "op-b", vaultId: "vault-b" });
    state = transitionVaultState(state, { type: "PREPARE_SUCCESS", operationId: "op-b", generation: 1, expiresAt: 10 });
    assert.deepEqual(transitionVaultState(state, { type: "UNLOCK_BEGIN", operationId: "op-b", generation: 1, now: 10 }), { status: "LOCKED", generation: 2 });
    assert.deepEqual(transitionVaultState(state, { type: "VAULT_CHANGED", vaultId: "vault-c" }), { status: "LOCKED", generation: 2 });
    assert.deepEqual(transitionVaultState(state, { type: "CONTEXT_LOST" }), { status: "LOCKED", generation: 2 });
});

test("lock and logout during unlock revoke generation and discard prepared metadata", () => {
    let state = { status: "LOCKED", generation: 4 };
    state = transitionVaultState(state, { type: "PREPARE_BEGIN", operationId: "op-c", vaultId: "vault-c" });
    state = transitionVaultState(state, { type: "PREPARE_SUCCESS", operationId: "op-c", generation: 4, expiresAt: 100 });
    state = transitionVaultState(state, { type: "UNLOCK_BEGIN", operationId: "op-c", generation: 4, now: 50 });
    state = transitionVaultState(state, { type: "LOGOUT" });
    assert.deepEqual(state, { status: "LOCKED", generation: 5 });
    assert.deepEqual(transitionVaultState(state, { type: "UNLOCK_SUCCESS", operationId: "op-c", generation: 4 }), state);
});
