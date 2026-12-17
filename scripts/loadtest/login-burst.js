// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Rajada de inícios de sessão (passo da password) contra o host de carga em contentor, com dados 100 % sintéticos.
// Cada iteração: GET /api/auth/antiforgery + POST /api/auth/login/password com a password real (hash do produto) da
// conta semeada. O passo TOTP não é medido (a credencial TOTP semeada é fictícia). Em paralelo, «espectadores»
// já ligados fazem leituras com a sessão semeada, para medir se a rajada os atrasa.
//
//   ORIGINS=many  cada início de sessão chega com um X-Forwarded-For próprio (o host só confia no loopback, ver
//                 docker-compose.login.yml): equivale a muitas pessoas em IPs diferentes → mede a capacidade.
//   ORIGINS=one   todos vêm do mesmo IP → mede o limite por origem (20/min), que deve devolver 429 depressa.
import http from "k6/http";
import { check } from "k6";
import { Counter, Rate, Trend } from "k6/metrics";
import { SharedArray } from "k6/data";

const BASE_URL = (__ENV.BASE_URL || "http://127.0.0.1:8080").replace(/\/$/, "");
const LOGINS_PER_MIN = Number(__ENV.LOGINS_PER_MIN || 100);
const DURATION = __ENV.DURATION || "60s";
const READ_RATE = Number(__ENV.READ_RATE || 20);
const ORIGINS = __ENV.ORIGINS || "many";
const SEED_FILE = __ENV.SEED_FILE;
const MAX_VUS = Number(__ENV.MAX_VUS || 2000);

if (!/^https?:\/\/(127\.0\.0\.1|localhost|\[::1\])(:\d+)?$/.test(BASE_URL)) throw new Error("BASE_URL tem de ser local.");
if (!SEED_FILE) throw new Error("SEED_FILE é obrigatório.");
const seed = JSON.parse(open(SEED_FILE).replace(/^﻿/, ""));
const accounts = new SharedArray("accounts", () => JSON.parse(open(SEED_FILE).replace(/^﻿/, "")).accounts);
const PASSWORD = seed.loginPassword;
if (!PASSWORD) throw new Error("A semente não tem password de login (semear com login=1).");

http.setResponseCallback(http.expectedStatuses({ min: 200, max: 299 }, 429));

const loginOk = new Counter("login_200");
const loginLimited = new Counter("login_429");
const loginOther = new Counter("login_other");
const serverErrors = new Rate("server_errors");
const loginTime = new Trend("login_ms", true);
const readTime = new Trend("bystander_read_ms", true);

export const options = {
    scenarios: {
        login_burst: {
            executor: "constant-arrival-rate", rate: LOGINS_PER_MIN, timeUnit: "1m", duration: DURATION,
            preAllocatedVUs: Math.min(MAX_VUS, 100), maxVUs: MAX_VUS, exec: "login", gracefulStop: "30s"
        },
        bystanders: {
            executor: "constant-arrival-rate", rate: READ_RATE, timeUnit: "1s", duration: DURATION,
            preAllocatedVUs: 20, maxVUs: 200, exec: "bystander", gracefulStop: "30s"
        }
    },
    thresholds: {
        server_errors: ["rate<0.001"],
        bystander_read_ms: ["p(95)<800"],
        dropped_iterations: ["count==0"]
    }
};

function fakeIp() {
    // Pool de /24 em 10.x.y.z (privado); o pool é grande o bastante para que nenhum IP passe de 20 pedidos/min.
    const n = Math.floor(Math.random() * 4000000);
    return `10.${(n >> 16) & 255}.${(n >> 8) & 255}.${(n & 255) || 1}`;
}

export function login() {
    const account = accounts[Math.floor(Math.random() * accounts.length)];
    const extra = ORIGINS === "many" ? { "X-Forwarded-For": fakeIp() } : {};
    const jar = new http.CookieJar();
    const a = http.get(`${BASE_URL}/api/auth/antiforgery`, { jar, headers: extra, tags: { name: "antiforgery" }, timeout: "30s" });
    serverErrors.add(a.status >= 500);
    if (a.status !== 200) { if (a.status === 429) loginLimited.add(1); else loginOther.add(1); return; }
    const token = a.json("requestToken");
    const r = http.post(`${BASE_URL}/api/auth/login/password`, JSON.stringify({ email: account.email, password: PASSWORD }),
        { jar, headers: { "Content-Type": "application/json", RequestVerificationToken: token, ...extra }, tags: { name: "login" }, timeout: "30s" });
    serverErrors.add(r.status >= 500);
    loginTime.add(r.timings.duration);
    if (r.status === 200) loginOk.add(1); else if (r.status === 429) loginLimited.add(1); else loginOther.add(1);
    check(r, { "login 200/429": (x) => x.status === 200 || x.status === 429 });
}

export function bystander() {
    const account = accounts[Math.floor(Math.random() * accounts.length)];
    const r = http.get(`${BASE_URL}/api/vaults/${account.vaultId}/changes?since=0`,
        { headers: { Cookie: `__Host-PocketVault-Session=${account.session}` }, tags: { name: "bystander-changes" }, timeout: "30s" });
    serverErrors.add(r.status >= 500);
    readTime.add(r.timings.duration);
    check(r, { "leitura 200/429": (x) => x.status === 200 || x.status === 429 });
}

export function handleSummary(data) {
    return { [__ENV.SUMMARY_OUT || "/out/summary.json"]: JSON.stringify(data) };
}
