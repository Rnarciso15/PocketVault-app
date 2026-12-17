// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// HTTPS em geral; HTTP só em loopback, para ensaios locais. Pedidas em runtime, nunca pré-concedidas.
export const SAVE_PROMPT_ORIGINS = Object.freeze(["https://*/*", "http://localhost/*", "http://127.0.0.1/*"]);
