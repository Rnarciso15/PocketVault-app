// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { isValidSiteKey } from "./site.js";

const KEY = "savePromptNeverSites";
const MAX_SITES = 500;

// Lista local e não sensível de hosts normalizados em que o utilizador escolheu «Nunca para este
// site». Só contém hosts validados; valores corrompidos no storage são ignorados.
export function createNeverList({ storage }) {
    if (!storage?.local) throw new TypeError("LOCAL_STORAGE_UNAVAILABLE");
    async function list() {
        const stored = (await storage.local.get(KEY))?.[KEY];
        return Array.isArray(stored) ? [...new Set(stored.filter(isValidSiteKey))].slice(0, MAX_SITES) : [];
    }
    return Object.freeze({
        list,
        async has(host) { return isValidSiteKey(host) && (await list()).includes(host); },
        async add(host) {
            if (!isValidSiteKey(host)) throw new Error("INVALID_SITE");
            const current = await list();
            if (current.includes(host)) return;
            if (current.length >= MAX_SITES) throw new Error("NEVER_LIST_FULL");
            await storage.local.set({ [KEY]: [...current, host].sort() });
        },
        async remove(host) {
            if (!isValidSiteKey(host)) throw new Error("INVALID_SITE");
            const current = await list();
            await storage.local.set({ [KEY]: current.filter(item => item !== host) });
        }
    });
}
