// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { endpoint, normalizeServerOrigin } from './server-origin.js';

export const ENTRY_WRITE_SCOPE = 'vault.read vault.entries.write';
const idPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;
const revision = value => typeof value === 'string' && /^[1-9][0-9]{0,18}$/.test(value) && BigInt(value) <= 9223372036854775807n;

// Só recebe envelopes cifrados; a autorização efetiva, quota e CAS continuam no servidor.
export function createEntryUpload({ account, serverOrigin, getScope, fetch: fetcher = globalThis.fetch, uuid = () => crypto.randomUUID() }) {
    const origin = normalizeServerOrigin(serverOrigin);
    const pending = new Map();
    return async ({ vaultId, entryId, envelope, update, expectedRevision = null }) => {
        if (!idPattern.test(vaultId) || !idPattern.test(entryId) || typeof envelope !== 'string'
            || envelope.length < 1 || envelope.length > 1_400_000 || !/^[A-Za-z0-9_-]+$/.test(envelope)
            || typeof update !== 'boolean' || update && (!revision(expectedRevision) || expectedRevision === '9223372036854775807')) return { ok: false };
        if (await getScope() !== ENTRY_WRITE_SCOPE) return { ok: false };
        const token = await account.getAccessToken();
        if (!token) return { ok: false };
        const next = update ? (BigInt(expectedRevision) + 1n).toString() : '1';
        const body = JSON.stringify(update ? { expectedRevision, revision: next, envelope } : { recordId: entryId, revision: next, envelope });
        const route = `/api/vaults/${vaultId}/records/entries${update ? `/${entryId}` : ''}`;
        const fingerprint = `${route}:${body}`;
        if (!pending.has(fingerprint)) {
            if (pending.size >= 20) return { ok: false };
            const key = uuid();
            if (!idPattern.test(key)) return { ok: false };
            pending.set(fingerprint, key);
        }
        let response;
        try { response = await fetcher(endpoint(origin, route), { method: update ? 'PUT' : 'POST', credentials: 'omit', cache: 'no-store', redirect: 'error', headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json', 'Idempotency-Key': pending.get(fingerprint) }, body }); }
        catch { return { ok: false }; }
        if (response.status === 401) { pending.clear(); await account.logout(); return { ok: false }; }
        if (response.status >= 500 || response.status === 429) return { ok: false };
        pending.delete(fingerprint);
        return { ok: response.status === (update ? 200 : 201) };
    };
}
