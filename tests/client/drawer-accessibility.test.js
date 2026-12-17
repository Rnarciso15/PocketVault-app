// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import {
    focusFirstDrawerControl,
    registerDrawerResizeListener,
    restoreDrawerFocus,
    setDrawerModalState,
    trapDrawerTab
} from "../../src/PocketVault.Web/Client/ui/drawer-accessibility.js";

function control({ disabled = false, hidden = false, rects = 1 } = {}) {
    return {
        disabled,
        hidden,
        focusCalls: 0,
        isConnected: true,
        getClientRects: () => Array(rects).fill({}),
        closest: selector => selector === "[hidden]" && hidden ? {} : null,
        focus() { this.focusCalls += 1; }
    };
}

function drawerWith(controls) {
    const drawer = {
        controls,
        activeElement: null,
        contains: element => controls.includes(element),
        querySelectorAll: () => controls,
        setAttribute() {},
        removeAttribute() {},
        focus() { this.focusCalls = (this.focusCalls ?? 0) + 1; }
    };
    const document = { get activeElement() { return drawer.activeElement; } };
    for (const item of controls) item.closest = selector => selector === "[hidden]" && item.hidden ? {} : null;
    return { drawer, document };
}

function keyEvent(key, { shiftKey = false } = {}) {
    return { key, shiftKey, prevented: false, preventDefault() { this.prevented = true; } };
}

test("focuses the first visible, enabled control in the drawer", () => {
    const hidden = control({ hidden: true });
    const disabled = control({ disabled: true });
    const visible = control();
    const { drawer } = drawerWith([hidden, disabled, visible]);

    focusFirstDrawerControl(drawer);

    assert.equal(hidden.focusCalls, 0);
    assert.equal(disabled.focusCalls, 0);
    assert.equal(visible.focusCalls, 1);
});

test("Tab from the last control wraps to the first", () => {
    const first = control(), last = control();
    const { drawer, document } = drawerWith([first, last]);
    drawer.activeElement = last;
    const event = keyEvent("Tab");

    trapDrawerTab(event, drawer, document);

    assert.equal(event.prevented, true);
    assert.equal(first.focusCalls, 1);
});

test("Shift+Tab from the first control wraps to the last", () => {
    const first = control(), last = control();
    const { drawer, document } = drawerWith([first, last]);
    drawer.activeElement = first;
    const event = keyEvent("Tab", { shiftKey: true });

    trapDrawerTab(event, drawer, document);

    assert.equal(event.prevented, true);
    assert.equal(last.focusCalls, 1);
});

test("Tab returns focus to the drawer if focus escaped its modal boundary", () => {
    const first = control(), last = control(), outside = control();
    const { drawer, document } = drawerWith([first, last]);
    drawer.activeElement = outside;
    const event = keyEvent("Tab");

    trapDrawerTab(event, drawer, document);

    assert.equal(event.prevented, true);
    assert.equal(first.focusCalls, 1);
});

test("only a modal drawer makes the navigation and main content inert", () => {
    const drawer = { attributes: {}, setAttribute(key, value) { this.attributes[key] = value; }, removeAttribute(key) { delete this.attributes[key]; } };
    const nav = { inert: false }, main = { inert: false };

    setDrawerModalState(drawer, [nav, main], true, "vault-entry-heading");
    assert.equal(drawer.attributes.role, "dialog");
    assert.equal(drawer.attributes["aria-modal"], "true");
    assert.equal(drawer.attributes["aria-labelledby"], "vault-entry-heading");
    assert.equal(nav.inert, true);
    assert.equal(main.inert, true);

    setDrawerModalState(drawer, [nav, main], false);
    assert.equal("role" in drawer.attributes, false);
    assert.equal("aria-modal" in drawer.attributes, false);
    assert.equal(nav.inert, false);
    assert.equal(main.inert, false);
});

test("returns focus to the opener, its re-rendered equivalent, or a safe fallback", () => {
    const opener = control(), replacement = control(), fallback = control();

    restoreDrawerFocus(opener, fallback);
    opener.isConnected = false;
    restoreDrawerFocus(opener, fallback, replacement);
    replacement.isConnected = false;
    restoreDrawerFocus(opener, fallback, replacement);

    assert.equal(opener.focusCalls, 1);
    assert.equal(replacement.focusCalls, 1);
    assert.equal(fallback.focusCalls, 1);
});

test("resize listeners stop firing after repeated disposal", () => {
    const view = new EventTarget();
    let calls = 0;
    const disposeFirst = registerDrawerResizeListener(view, () => calls += 1);
    const disposeSecond = registerDrawerResizeListener(view, () => calls += 1);

    view.dispatchEvent(new Event("resize"));
    disposeFirst();
    disposeFirst();
    view.dispatchEvent(new Event("resize"));
    disposeSecond();
    view.dispatchEvent(new Event("resize"));

    assert.equal(calls, 3);
});
