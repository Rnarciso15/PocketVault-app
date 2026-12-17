// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createAutoLock } from "../../src/PocketVault.Web/Client/security/auto-lock.js";

test("dispose removes auto-lock listeners and stops timers", () => {
    const doc = new EventTarget();
    Object.defineProperty(doc, "visibilityState", { value: "visible", writable: true });
    let time = 0;
    let locks = 0;
    const timers = new Map();
    let nextTimer = 0;
    const autoLock = createAutoLock({
        doc,
        lock: () => locks += 1,
        isUnlocked: () => true,
        now: () => time,
        schedule: callback => { const id = ++nextTimer; timers.set(id, callback); return id; },
        clearSchedule: id => timers.delete(id),
        idleMs: 10
    });

    autoLock.arm();
    autoLock.dispose();
    autoLock.dispose();
    time = 11;
    doc.dispatchEvent(new Event("pointerdown"));
    doc.visibilityState = "hidden";
    doc.dispatchEvent(new Event("visibilitychange"));

    assert.equal(locks, 0);
    assert.equal(timers.size, 0);
});
