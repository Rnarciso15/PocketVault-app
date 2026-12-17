// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { createAutoLock, HIDDEN_GRACE_MS, IDLE_MS } from "../../src/PocketVault.Web/Client/security/auto-lock.js";

// A clock and a document the test drives by hand. Timers are recorded, not run: the point is that the
// rules hold even when the platform never fires them, as on a suspended phone.
function fixture() {
    const handlers = new Map();
    const timers = new Map();
    let nextTimer = 1;
    const state = { time: 1_000_000, unlocked: true, locks: 0 };
    const doc = {
        visibilityState: "visible",
        addEventListener(type, handler) { handlers.set(type, handler); },
        fire(type) { handlers.get(type)?.(); }
    };
    const lock = createAutoLock({
        doc,
        lock: () => { state.locks += 1; state.unlocked = false; },
        isUnlocked: () => state.unlocked,
        now: () => state.time,
        schedule: (callback, wait) => { const id = nextTimer++; timers.set(id, { callback: () => { timers.delete(id); callback(); }, wait }); return id; },
        clearSchedule: id => { timers.delete(id); }
    });
    return { state, doc, lock, timers, advance(ms) { state.time += ms; }, hide() { doc.visibilityState = "hidden"; doc.fire("visibilitychange"); }, show() { doc.visibilityState = "visible"; doc.fire("visibilitychange"); } };
}

{
    // A short trip to paste a password somewhere else does not lock the vault.
    const f = fixture();
    f.lock.arm();
    f.hide();
    f.advance(HIDDEN_GRACE_MS - 1);
    f.show();
    assert.equal(f.state.locks, 0, "back within the grace: still unlocked");
}

{
    // A longer one does, and it is judged by the clock on return, with no timer having fired.
    const f = fixture();
    f.lock.arm();
    f.hide();
    f.advance(HIDDEN_GRACE_MS);
    f.show();
    assert.equal(f.state.locks, 1, "hidden past the grace: locked when the page comes back");
}

{
    // Nothing touched for the idle time locks it, again without any timer having fired.
    const f = fixture();
    f.lock.arm();
    f.advance(IDLE_MS);
    f.doc.fire("pointerdown");
    assert.equal(f.state.locks, 1, "a touch after the deadline does not rescue the vault");
}

{
    // Activity moves the deadline.
    const f = fixture();
    f.lock.arm();
    f.advance(IDLE_MS - 1000);
    f.doc.fire("keydown");
    f.advance(IDLE_MS - 1000);
    f.lock.check();
    assert.equal(f.state.locks, 0, "activity pushes the idle deadline back");
    f.advance(1000);
    f.lock.check();
    assert.equal(f.state.locks, 1);
}

{
    // The timer aims at the nearest deadline, and firing it early only aims again.
    const f = fixture();
    f.lock.arm();
    const [[, first]] = [...f.timers.entries()];
    assert.equal(first.wait, IDLE_MS, "visible: the idle deadline");
    f.advance(1000);
    f.doc.fire("input");
    f.hide();
    const [[, second]] = [...f.timers.entries()];
    assert.equal(second.wait, HIDDEN_GRACE_MS, "hidden: the shorter, grace deadline");
    second.callback();
    assert.equal(f.state.locks, 0, "a timer firing early does not lock");
    assert.equal(f.timers.size, 1, "and aims again");
    f.advance(HIDDEN_GRACE_MS);
    [...f.timers.values()][0].callback();
    assert.equal(f.state.locks, 1, "fired on time it locks");
    assert.equal(f.timers.size, 0, "and stops planning once locked");
}

{
    // Locked, nothing is watched; disarmed, no timer is left behind.
    const f = fixture();
    f.state.unlocked = false;
    f.hide();
    f.advance(HIDDEN_GRACE_MS * 10);
    f.show();
    f.doc.fire("keydown");
    assert.equal(f.state.locks, 0);
    const g = fixture();
    g.lock.arm();
    g.lock.disarm();
    assert.equal(g.timers.size, 0, "disarm clears the timer");
}

console.log("Auto-lock tests passed.");
