// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const FOCUSABLE = "a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex='-1'])";

export function registerDrawerResizeListener(view, listener) {
    if (!view?.addEventListener || !view?.removeEventListener) return () => {};

    view.addEventListener("resize", listener);
    let disposed = false;
    return () => {
        if (disposed) return;
        disposed = true;
        view.removeEventListener("resize", listener);
    };
}

function visibleAndEnabled(element) {
    return !element.disabled
        && !element.closest("[hidden]")
        && !element.closest("[inert]")
        && element.getAttribute?.("aria-hidden") !== "true"
        && element.getClientRects().length > 0;
}

export function focusFirstDrawerControl(drawer) {
    const first = [...drawer.querySelectorAll(FOCUSABLE)].find(visibleAndEnabled);
    if (first) first.focus();
    else drawer.focus();
}

export function trapDrawerTab(event, drawer, document) {
    if (event.key !== "Tab") return;

    const controls = [...drawer.querySelectorAll(FOCUSABLE)].filter(visibleAndEnabled);
    const first = controls[0];
    const last = controls.at(-1);

    if (!first) {
        event.preventDefault();
        drawer.focus();
    } else if (!drawer.contains(document.activeElement)) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
    } else if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
    }
}

export function setDrawerModalState(drawer, background, modal, labelledBy = null) {
    for (const element of background) element.inert = modal;

    if (modal) {
        drawer.setAttribute("role", "dialog");
        drawer.setAttribute("aria-modal", "true");
        if (labelledBy) drawer.setAttribute("aria-labelledby", labelledBy);
        else drawer.removeAttribute("aria-labelledby");
    } else {
        drawer.removeAttribute("role");
        drawer.removeAttribute("aria-modal");
        drawer.removeAttribute("aria-labelledby");
    }
}

export function restoreDrawerFocus(origin, fallback, replacement = null) {
    const originIsAvailable = origin?.isConnected && !origin.closest?.("[inert]");
    const replacementIsAvailable = replacement?.isConnected && !replacement.closest?.("[inert]");
    (originIsAvailable ? origin : replacementIsAvailable ? replacement : fallback)?.focus();
}
