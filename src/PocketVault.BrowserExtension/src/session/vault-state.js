// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
function locked(state, generation = state.generation + 1) {
    return { status: "LOCKED", generation };
}

export function transitionVaultState(state, event) {
    if (!state || !event) return state;
    switch (event.type) {
        case "PREPARE_BEGIN": {
            if (!event.operationId || !event.vaultId || !["LOCKED", "PREPARING", "PREPARED", "UNLOCKING"].includes(state.status)) return state;
            const generation = state.status === "LOCKED" ? state.generation : state.generation + 1;
            return { status: "PREPARING", generation, operationId: event.operationId, vaultId: event.vaultId };
        }
        case "PREPARE_SUCCESS":
            return state.status === "PREPARING" && event.operationId === state.operationId && event.generation === state.generation && Number.isSafeInteger(event.expiresAt)
                ? { ...state, status: "PREPARED", expiresAt: event.expiresAt } : state;
        case "UNLOCK_BEGIN":
            if (state.status === "LOCKED" && event.operationId === undefined) return { status: "UNLOCKING", generation: state.generation };
            if (state.status !== "PREPARED" || event.operationId !== state.operationId || event.generation !== state.generation) return state;
            return event.now >= state.expiresAt ? locked(state) : { ...state, status: "UNLOCKING" };
        case "UNLOCK_SUCCESS":
            return state.status === "UNLOCKING" && event.generation === state.generation && (event.operationId === undefined || event.operationId === state.operationId)
                ? { status: "UNLOCKED", generation: state.generation } : state;
        case "UNLOCK_FAILED":
        case "UNLOCK_CANCEL":
            if (state.status !== "UNLOCKING" || event.generation !== state.generation || (event.operationId !== undefined && event.operationId !== state.operationId)) return state;
            return event.operationId === undefined ? { status: "LOCKED", generation: state.generation } : locked(state);
        case "VAULT_CHANGED":
        case "CONTEXT_LOST":
        case "LOGOUT":
        case "LOCK":
        case "PREPARE_EXPIRED":
            return ["LOCKED"].includes(state.status) && event.type !== "LOGOUT" ? state : locked(state);
        case "LOCK_BEGIN":
            if (state.status === "LOCKED") return state;
            if (["PREPARING", "PREPARED", "UNLOCKING"].includes(state.status)) return locked(state);
            return { status: "LOCKING", generation: state.generation + 1 };
        case "LOCK_COMPLETE":
            return state.status === "LOCKING" && event.generation === state.generation ? { status: "LOCKED", generation: state.generation } : state;
        default:
            return state;
    }
}
