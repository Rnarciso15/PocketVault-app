// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Locks the vault when nobody is using it. It decides only *when*; locking itself is the page's
// own path, which clears every decrypted value.
//
// Two rules. The page has been hidden for longer than a short grace, and nothing has been touched for
// a long while. The grace is short but not zero: on a phone the way to use a password is to leave
// the page and paste it somewhere else, and locking on the first switch would ask for the master
// password, and a second of Argon2id, every single time.
//
// Timers are not trusted. A phone suspends a page and its timers with it, so every rule is also
// checked against the clock at the moment the page comes back or is touched.
export const HIDDEN_GRACE_MS = 60_000;
export const IDLE_MS = 15 * 60_000;

const ACTIVITY = ["pointerdown", "keydown", "input", "wheel"];

export function createAutoLock({ doc, lock, isUnlocked, now = Date.now, schedule = setTimeout, clearSchedule = clearTimeout, hiddenGraceMs = HIDDEN_GRACE_MS, idleMs = IDLE_MS, warn = null, warnMs = 30_000 }) {
    let lastActivity = 0;
    let hiddenAt = null;
    let timer = null;
    let disposed = false;
    let warning = false;

    const stopTimer = () => { if (timer !== null) { clearSchedule(timer); timer = null; } };

    const deadline = () => {
        const idle = lastActivity + (typeof idleMs === "function" ? idleMs() : idleMs);
        return hiddenAt === null ? idle : Math.min(idle, hiddenAt + hiddenGraceMs);
    };
    const expired = () => now() >= deadline();

    function check() {
        if (!disposed && isUnlocked() && expired()) lock();
    }

    // One timer, always aimed at the nearest deadline. Activity moves the deadline without touching
    // the timer: when it fires early, the check finds nothing expired and aims again.
    function plan() {
        if (disposed) return;
        stopTimer();
        let wait = Math.max(deadline() - now(), 0);
        if (warn) {
            // Nos últimos segundos avisa com contagem, um tique por segundo; antes disso espera até lá.
            const left = wait;
            warning = left > 0 && left <= warnMs;
            warn(warning ? Math.ceil(left / 1000) : null);
            wait = warning ? Math.min(left, 1000) : left > warnMs ? left - warnMs : left;
        }
        timer = schedule(() => {
            timer = null;
            check();
            if (isUnlocked()) plan();
        }, wait);
    }

    function arm() {
        if (disposed) return;
        lastActivity = now();
        hiddenAt = doc?.visibilityState === "hidden" ? now() : null;
        plan();
    }

    function disarm() {
        stopTimer();
        hiddenAt = null;
        warning = false;
        warn?.(null);
    }

    function visibilityChanged() {
        if (disposed) return;
        if (!isUnlocked()) return;
        if (doc.visibilityState === "hidden") {
            hiddenAt = now();
            plan();
            return;
        }
        // Back on the page: judged now, against the clock, before anything else happens.
        check();
        hiddenAt = null;
        if (isUnlocked()) plan();
    }
    doc?.addEventListener?.("visibilitychange", visibilityChanged);

    const activityHandlers = [];
    for (const type of ACTIVITY) {
        const handler = () => {
            if (disposed) return;
            if (!isUnlocked()) return;
            // A touch after the deadline must not rescue a vault that should already be locked.
            if (expired()) { lock(); return; }
            lastActivity = now();
            // Mexer durante a contagem cancela o aviso e volta a apontar o relógio.
            if (warning) plan();
        };
        activityHandlers.push([type, handler]);
        doc?.addEventListener?.(type, handler, { capture: true, passive: true });
    }

    function dispose() {
        if (disposed) return;
        disposed = true;
        disarm();
        doc?.removeEventListener?.("visibilitychange", visibilityChanged);
        for (const [type, handler] of activityHandlers) doc?.removeEventListener?.(type, handler, { capture: true });
    }

    return Object.freeze({ arm, disarm, check, dispose });
}
