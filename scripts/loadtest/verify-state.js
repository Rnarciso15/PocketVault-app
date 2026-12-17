// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Lê GET /__loadtest/verify (invariantes de quota, reservas, leases, erros do servidor) e escreve /out/.../verify.json.
import http from "k6/http";
const BASE_URL = __ENV.BASE_URL || "http://127.0.0.1:8080";
export const options = { vus: 1, iterations: 1, setupTimeout: "5m" };
export default function () {}
export function setup() {
    const r = http.get(`${BASE_URL}/__loadtest/verify`, { timeout: "240s" });
    if (r.status !== 200) throw new Error(`verify falhou: HTTP ${r.status}`);
    return r.json();
}
export function handleSummary(data) { return { [__ENV.OUT || "/out/verify.json"]: JSON.stringify(data.setup_data || {}) }; }
