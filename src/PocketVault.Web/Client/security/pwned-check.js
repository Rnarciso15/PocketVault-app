// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Verificação opcional de passwords expostas por k-anonimato (ADR-0113). O SHA-1 calcula-se aqui; só os 5 primeiros
// caracteres seguem para o servidor (que os reencaminha para o serviço) e a comparação do sufixo é local. A password e o
// hash completo nunca saem do browser nem são registados. SHA-1 é o formato do serviço, não uma escolha criptográfica do cofre.

/// Devolve { prefix, suffix } do SHA-1 em maiúsculas hexadecimais (5 + 35 caracteres).
export async function sha1Parts(password, subtle = globalThis.crypto?.subtle) {
    if (typeof password !== "string" || password.length === 0 || !subtle) throw new Error("Request failed.");
    const bytes = new TextEncoder().encode(password);
    try {
        const hash = new Uint8Array(await subtle.digest("SHA-1", bytes));
        const hex = Array.from(hash, byte => byte.toString(16).padStart(2, "0")).join("").toUpperCase();
        return Object.freeze({ prefix: hex.slice(0, 5), suffix: hex.slice(5) });
    } finally { bytes.fill(0); }
}

/// Procura o sufixo no texto devolvido (linhas SUFIXO:CONTAGEM). Linhas de enchimento têm contagem 0 e linhas inválidas ignoram-se.
export function countInRange(text, suffix) {
    for (const raw of String(text ?? "").split("\n")) {
        const line = raw.trim();
        const colon = line.indexOf(":");
        if (colon !== suffix.length || line.slice(0, colon).toUpperCase() !== suffix.toUpperCase()) continue;
        const count = /^\d{1,10}$/.test(line.slice(colon + 1)) ? Number(line.slice(colon + 1)) : 0;
        return count > 0 ? count : 0;
    }
    return 0;
}

/// `fetchRange(prefix)` devolve o texto da resposta e lança em falha: um erro nunca vira «segura».
export function createPwnedChecker({ fetchRange, subtle } = {}) {
    return Object.freeze({
        async check(password) {
            const { prefix, suffix } = await sha1Parts(password, subtle);
            return countInRange(await fetchRange(prefix), suffix);
        }
    });
}
