// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Teste de escala do cofre Web em MODELO ABERTO: «N utilizadores ligados» convertidos num ritmo de chegada.
// Um utilizador com o cofre aberto faz uma ação em média a cada THINK segundos; N utilizadores ≈ N/THINK pedidos/s.
// (100 → ~1,7/s; 10 000 → ~167/s; 100 000 → ~1 667/s com THINK=60.) Isto mede o que o servidor aguenta a servir a essa
// população já autenticada; NÃO mede ligações TCP inativas, a cerimónia de início de sessão (password/TOTP/email) nem
// uploads grandes. Só contra o host de carga em contentor (loopback); dados sintéticos; recusa hosts não locais.
//
//   k6 run -e USERS=10000 -e THINK=60 -e SEED_FILE=/out/seed.json -e BASE_URL=http://127.0.0.1:8080 web-scale-load.js
//
// Mistura por ação: 70 % leitura (changes 40, lista 20, registo 10), 5 % réplica completa, 10 % sessão, 15 % escrita
// pequena (antiforgery + criar + atualizar). As escritas usam o ritmo por conta de 30/min do produto; por isso o conjunto
// de contas tem de ter tamanho suficiente (ACCOUNTS ≥ pedidos/s ÷ 0,3) para não medir o travão por conta em vez do servidor.
import http from "k6/http";
import { check } from "k6";
import { Counter, Rate, Trend } from "k6/metrics";
import { SharedArray } from "k6/data";

const BASE_URL = (__ENV.BASE_URL || "http://127.0.0.1:8080").replace(/\/$/, "");
const USERS = Number(__ENV.USERS || 100);
const THINK = Number(__ENV.THINK || 60);
const RAMP = __ENV.RAMP || "60s";
const HOLD = __ENV.HOLD || "3m";
const PRE_VUS = Number(__ENV.PRE_VUS || 200);
const MAX_VUS = Number(__ENV.MAX_VUS || 4000);
const WRITE_PCT = Number(__ENV.WRITE_PCT || 15);
const SEED_FILE = __ENV.SEED_FILE;
const TARGET_RATE = Math.max(1, Math.round(USERS / THINK));

if (!/^https?:\/\/(127\.0\.0\.1|localhost|\[::1\])(:\d+)?$/.test(BASE_URL) && __ENV.ALLOW_NON_LOCAL !== "1")
    throw new Error("BASE_URL tem de ser local (loopback do contentor). Nunca apontar à produção.");
if (!SEED_FILE) throw new Error("SEED_FILE é obrigatório.");
const accounts = new SharedArray("accounts", () => JSON.parse(open(SEED_FILE).replace(/^﻿/, "")).accounts);
if (accounts.length < 1) throw new Error("A semente não tem contas.");

http.setResponseCallback(http.expectedStatuses({ min: 200, max: 299 }, 429));

const serverErrors = new Rate("server_errors");
const unexpected = new Rate("unexpected_status");
const rateLimited = new Counter("rate_limited_429");
const actions = new Counter("actions_done");
const ok2xx = new Rate("served_2xx");
const readTime = new Trend("read_ms", true);
const writeTime = new Trend("write_ms", true);

export const options = {
    discardResponseBodies: false,
    scenarios: {
        online_users: {
            executor: "ramping-arrival-rate",
            startRate: 1,
            timeUnit: "1s",
            preAllocatedVUs: PRE_VUS,
            maxVUs: MAX_VUS,
            stages: [
                { duration: RAMP, target: TARGET_RATE },
                { duration: HOLD, target: TARGET_RATE },
                { duration: "10s", target: 0 }
            ],
            gracefulStop: "30s"
        }
    },
    thresholds: {
        server_errors: ["rate<0.001"],
        unexpected_status: ["rate<0.01"],
        dropped_iterations: ["count==0"],
        "http_req_duration{kind:read}": ["p(95)<800"],
        "http_req_duration{kind:write}": ["p(95)<1500"],
        checks: ["rate>0.99"]
    }
};

const ENVELOPE = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8gISIjJCUmJygpKissLS4vMDEyMzQ1Njc4OTo7PD0-P0BBQkNERUZHSElKS0xNTk9QUVJTVFVWV1hZWltcXV5fYGFiY2RlZmdoaWprbG1ub3BxcnN0dXZ3eHl6e3x9fn8";
const json = { "Content-Type": "application/json" };

function uuid() {
    const hex = (n) => Array.from({ length: n }, () => Math.floor(Math.random() * 16).toString(16)).join("");
    return `${hex(8)}-${hex(4)}-4${hex(3)}-${"89ab"[Math.floor(Math.random() * 4)]}${hex(3)}-${hex(12)}`;
}

let logged = 0;
function track(response, kind, expected) {
    serverErrors.add(response.status >= 500);
    ok2xx.add(response.status >= 200 && response.status < 300);
    if (response.status === 429) rateLimited.add(1);
    else {
        const bad = !expected.includes(response.status);
        unexpected.add(bad);
        if (bad && logged < 5) { logged++; console.warn(`inesperado: ${response.request.method} ${response.url.replace(BASE_URL, "").replace(/[0-9a-f]{8}-[0-9a-f-]{27}/g, "{id}")} -> HTTP ${response.status}`); }
    }
    (kind === "write" ? writeTime : readTime).add(response.timings.duration);
    return response;
}

// Cada pedido leva o cookie de sessão da conta escolhida; não há estado partilhado entre iterações (modelo aberto).
function req(account, kind, name, jar) {
    return { tags: { kind, name }, jar, headers: { Cookie: `__Host-PocketVault-Session=${account.session}` }, timeout: "30s" };
}

export default function () {
    const account = accounts[Math.floor(Math.random() * accounts.length)];
    const root = `${BASE_URL}/api/vaults/${account.vaultId}`;
    const jar = new http.CookieJar();
    const roll = Math.random() * 100;
    actions.add(1);

    if (roll < WRITE_PCT) {
        const a = track(http.get(`${BASE_URL}/api/auth/antiforgery`, req(account, "auth", "antiforgery", jar)), "auth", [200]);
        if (a.status !== 200) return;
        const token = a.json("requestToken");
        const headers = { ...json, Cookie: `__Host-PocketVault-Session=${account.session}`, RequestVerificationToken: token, "Idempotency-Key": uuid() };
        const id = uuid();
        const created = track(http.post(`${root}/records/entries`, JSON.stringify({ recordId: id, revision: "1", envelope: ENVELOPE }),
            { tags: { kind: "write", name: "create" }, jar, headers, timeout: "30s" }), "write", [201]);
        check(created, { "create 201/429": (r) => r.status === 201 || r.status === 429 });
        if (created.status === 201) {
            const updated = track(http.put(`${root}/records/entries/${id}`, JSON.stringify({ expectedRevision: "1", revision: "2", envelope: ENVELOPE }),
                { tags: { kind: "write", name: "update" }, jar, headers: { ...headers, "Idempotency-Key": uuid() }, timeout: "30s" }), "write", [200]);
            check(updated, { "update 200/429": (r) => r.status === 200 || r.status === 429 });
        }
    } else if (roll < WRITE_PCT + 10) {
        const s = track(http.get(`${BASE_URL}/api/auth/session`, req(account, "read", "session", jar)), "read", [200]);
        check(s, { "sessão 200/429": (r) => r.status === 200 || r.status === 429 });
    } else if (roll < WRITE_PCT + 15) {
        const r = track(http.get(`${root}/replica`, req(account, "read", "replica", jar)), "read", [200]);
        check(r, { "replica 200/429": (x) => x.status === 200 || x.status === 429 });
    } else {
        const pick = Math.random() * 70;
        let r;
        if (pick < 40) r = track(http.get(`${root}/changes?since=0`, req(account, "read", "changes", jar)), "read", [200]);
        else if (pick < 60) r = track(http.get(`${root}/records/entries?limit=20`, req(account, "read", "list", jar)), "read", [200]);
        else r = track(http.get(`${root}/records/entries/${account.recordIds[Math.floor(Math.random() * account.recordIds.length)]}`, req(account, "read", "get", jar)), "read", [200]);
        check(r, { "leitura 200/429": (x) => x.status === 200 || x.status === 429 });
    }
}

export function handleSummary(data) {
    return { [__ENV.SUMMARY_OUT || "/out/summary.json"]: JSON.stringify(data) };
}
