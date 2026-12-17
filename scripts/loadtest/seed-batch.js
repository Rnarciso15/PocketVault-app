// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Semente em lote para o modo contentor: chama POST /__loadtest/seed (só loopback; o k6 partilha o espaço de rede do
// contentor Web) até existirem TOTAL contas e escreve /out/seed.json (sessões sintéticas; apagado pelo script de corrida).
import http from "k6/http";

const BASE_URL = __ENV.BASE_URL || "http://127.0.0.1:8080";
const TOTAL = Number(__ENV.TOTAL || 100);
const BATCH = Number(__ENV.BATCH || 250);
const RECORDS = Number(__ENV.RECORDS || 10);
const LOGIN = __ENV.LOGIN === "1" ? 1 : 0;
const OUT = __ENV.OUT || "/out/seed.json";

export const options = { vus: 1, iterations: 1, setupTimeout: "40m" };
export default function () {}

export function setup() {
    const accounts = [];
    let loginPassword = null;
    const started = Date.now();
    while (accounts.length < TOTAL) {
        const n = Math.min(BATCH, TOTAL - accounts.length);
        const r = http.post(`${BASE_URL}/__loadtest/seed?n=${n}&records=${RECORDS}&login=${LOGIN}`, null, { timeout: "900s" });
        if (r.status !== 200) throw new Error(`seed falhou: HTTP ${r.status}`);
        if (LOGIN) loginPassword = r.json("loginPassword");
        for (const a of r.json("accounts")) accounts.push({ email: a.email, vaultId: a.vaultId, session: a.session, recordIds: a.recordIds });
        console.log(`semente: ${accounts.length}/${TOTAL} (${Math.round((Date.now() - started) / 1000)} s)`);
    }
    return { accounts, loginPassword };
}

export function handleSummary(data) {
    if (!data.setup_data || !data.setup_data.accounts) throw new Error("setup_data indisponível no handleSummary");
    return { [OUT]: JSON.stringify(data.setup_data) };
}
