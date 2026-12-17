// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export const PROTOCOL_VERSION = 1;

export const POPUP_MESSAGE_TYPES = Object.freeze([
    "GET_STATUS", "GET_VAULT_STATUS", "LIST_VAULTS", "AUTH_START", "AUTH_COMPLETE", "AUTH_CANCEL", "AUTH_LOGOUT", "PREPARE_VAULT_UNLOCK", "CANCEL_PREPARED_UNLOCK", "VAULT_UNLOCK", "LOCK", "GET_VAULT_MODE", "SELECT_VAULT_MODE", "LIST_MATCHING_CREDENTIALS", "FILL_CREDENTIAL", "COPY_CREDENTIAL_PASSWORD", "SEARCH_CREDENTIALS", "COPY_SEARCH_PASSWORD",
    "SAVE_PROMPT_SETTINGS", "SAVE_PROMPT_SET_ENABLED", "SAVE_PROMPT_NEVER_REMOVE", "INLINE_ICON_SETTINGS", "INLINE_ICON_SET_ENABLED"
]);

// Menu do ícone nos campos de login (iframe inline/menu.html, ADR-0107): só leitura do estado, listagem das credenciais do
// separador e preenchimento por escolha explícita. Nunca desbloqueia (a password mestra não passa por aqui), nunca copia
// para a área de transferência e nunca escreve no cofre. INLINE_FILL_PASSWORD entrega ao separador uma password gerada
// localmente (não a guarda).
export const INLINE_MENU_MESSAGE_TYPES = Object.freeze([
    "GET_STATUS", "GET_VAULT_STATUS", "LIST_VAULTS", "LIST_MATCHING_CREDENTIALS", "FILL_CREDENTIAL", "INLINE_FILL_PASSWORD"
]);
export const INLINE_PASSWORD_MIN = 12;
export const INLINE_PASSWORD_MAX = 64;

export const WORKER_MESSAGE_TYPES = Object.freeze([
    "GET_VAULT_STATUS", "SYNC_LOCKED_GENERATION", "PREPARE_VAULT_UNLOCK", "CANCEL_PREPARED_UNLOCK", "UNLOCK_VAULT", "LOCK_VAULT", "FIND_MATCHING_ENTRIES", "GET_CREDENTIAL_FOR_FILL", "PREPARE_CREDENTIAL_PASSWORD_COPY", "COMMIT_CREDENTIAL_PASSWORD_COPY", "CANCEL_CREDENTIAL_PASSWORD_COPY",
    "COMPARE_SAVE_CANDIDATE", "ENCRYPT_SAVE_CANDIDATE", "SEARCH_ENTRIES", "PREPARE_SEARCH_PASSWORD_COPY"
]);

export const MAX_REQUEST_ID_LENGTH = 64;
export const MAX_PASSWORD_LENGTH = 4096;
export const MAX_HEADER_LENGTH = 1_100_000;
export const MAX_GENERATION = Number.MAX_SAFE_INTEGER;
export const PREPARED_UNLOCK_TTL_MS = 60_000;
export const MIN_OPERATION_ID_LENGTH = 16;
export const MAX_OPERATION_ID_LENGTH = 64;
