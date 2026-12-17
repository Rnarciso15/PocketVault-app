// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export function transitionAccountState(state, event) {
    if (!state || !event) return state;
    switch (event.type) {
        case "AUTH_BEGIN":
            return state.status === "SIGNED_OUT" ? { status: "AUTH_PENDING", generation: state.generation } : state;
        case "AUTH_SUCCESS":
            return state.status === "AUTH_PENDING" ? { status: "AUTHENTICATED", generation: state.generation } : state;
        case "AUTH_CANCEL":
        case "AUTH_FAILED":
            return state.status === "AUTH_PENDING" ? { status: "SIGNED_OUT", generation: state.generation } : state;
        case "LOGOUT":
            return { status: "SIGNED_OUT", generation: state.generation + 1 };
        default:
            return state;
    }
}
