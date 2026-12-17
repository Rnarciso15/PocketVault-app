// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Valor de desenvolvimento (HTTPS e loopback de ensaio). O build substitui este ficheiro pelo modo escolhido
// (POCKETVAULT_INLINE_ICON): em produção só HTTPS e, num build dormente, lista vazia. Pedidas em runtime, nunca pré-concedidas.
export const INLINE_ICON_ORIGINS = Object.freeze(["https://*/*", "http://localhost/*", "http://127.0.0.1/*"]);
