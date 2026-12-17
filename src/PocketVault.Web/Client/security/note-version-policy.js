// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Política pura do histórico de versões das notas — contrato do ADR-0072 (PROPOSTO).
//
// Não cifra, não guarda e não é chamada pela interface: o armazenamento (tipo de registo `note-versions`, migração,
// endpoints, réplica local, backups) depende de aprovação e revisão de segurança. Isto fixa só as regras que qualquer
// implementação (Web ou Desktop) tem de cumprir, com testes de contrato em tests/client/note-version-policy.test.js.

export const MAX_VERSIONS = 50;
export const MAX_VERSION_AGE_MS = 90 * 24 * 60 * 60 * 1000;
export const SNAPSHOT_INTERVAL_MS = 10 * 60 * 1000;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/// Guardar `before` como versão ao gravar `after`? Só se o título ou o conteúdo mudou e a última versão desta nota tem
/// pelo menos SNAPSHOT_INTERVAL_MS (gravações seguidas juntam-se). Restaurar cria sempre versão do estado substituído.
export function shouldSnapshot(before, after, lastSnapshotMs, nowMs, { restoring = false } = {}) {
    if (!before || (before.title === after?.title && before.content === after?.content)) return false;
    if (restoring || lastSnapshotMs === null || lastSnapshotMs === undefined) return true;
    return nowMs - lastSnapshotMs >= SNAPSHOT_INTERVAL_MS;
}

/// Versões a manter de uma nota: as MAX_VERSIONS mais recentes com no máximo MAX_VERSION_AGE_MS; a mais recente fica sempre.
export function versionsToKeep(versions, nowMs) {
    const sorted = [...versions].sort((a, b) => Date.parse(b.createdUtc) - Date.parse(a.createdUtc));
    const kept = sorted.slice(0, MAX_VERSIONS).filter(item => nowMs - Date.parse(item.createdUtc) <= MAX_VERSION_AGE_MS);
    if (kept.length === 0 && sorted.length > 0) kept.push(sorted[0]);
    return kept;
}

/// Payload em claro de uma versão (esquema 1), antes de ser cifrado com o envelope de registos já aceite.
export function versionPayload({ noteId, title, content, revision }, nowMs) {
    if (typeof noteId !== "string" || !GUID.test(noteId)) throw new Error("noteId inválido.");
    return {
        schema: 1,
        noteId,
        title: String(title ?? ""),
        content: String(content ?? ""),
        createdUtc: new Date(nowMs).toISOString(),
        sourceRevision: String(revision ?? 0)
    };
}
