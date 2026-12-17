// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// O módulo WebAssembly do Argon2id é um recurso estático do servidor. Se não chegar ao browser (recusa, rede, cache
// partida), o desbloqueio tem de dizer isso em vez de parecer uma password errada ou um erro genérico.
export class KdfAssetLoadError extends Error {
    constructor(status) { super(`Falha ao carregar o módulo Argon2id (HTTP ${status}).`); this.name = "KdfAssetLoadError"; }
}

export function kdfAssetErrorMessage(error) {
    return error?.name === "KdfAssetLoadError"
        ? "Não foi possível carregar o módulo de segurança que abre o cofre. Atualiza a página e tenta de novo; se continuar, termina a sessão e entra outra vez."
        : null;
}
