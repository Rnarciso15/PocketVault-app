// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso

export function lockControls(root) {
    root.querySelectorAll("button,input,select").forEach(control => control.disabled = true);
}

export function preventPendingCancel(event, pending) {
    if (pending) event.preventDefault();
}
