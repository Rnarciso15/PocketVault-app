// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Teste de carga k6 das superfícies públicas do cofre Web (sem autenticação, sem escrita).
// Só contra um host local ou descartável: o script recusa qualquer outro BASE_URL.
//   k6 run -e BASE_URL=http://127.0.0.1:5276 scripts/loadtest/web-public-load.js
//   k6 run -e BASE_URL=http://127.0.0.1:5276 -e VUS=100 -e DURATION=2m scripts/loadtest/web-public-load.js
import http from "k6/http";
import { check, group, sleep } from "k6";
import { Counter, Rate } from "k6/metrics";

const BASE_URL = (__ENV.BASE_URL || "http://127.0.0.1:5276").replace(/\/$/, "");
const VUS = Number(__ENV.VUS || 100);
const DURATION = __ENV.DURATION || "2m";
const RAMP = __ENV.RAMP || "30s";

if (!/^https?:\/\/(127\.0\.0\.1|localhost|\[::1\]|host\.docker\.internal)(:\d+)?$/.test(BASE_URL) && __ENV.ALLOW_NON_LOCAL !== "1") {
    throw new Error("BASE_URL tem de ser local (127.0.0.1/localhost, ou host.docker.internal quando o k6 corre por Docker). Nunca apontar à produção.");
}

const serverErrors = new Rate("server_errors");
const rateLimited = new Counter("rate_limited_429");

export const options = {
    scenarios: {
        visitors: {
            executor: "ramping-vus",
            startVUs: 0,
            stages: [
                { duration: RAMP, target: VUS },
                { duration: DURATION, target: VUS },
                { duration: "15s", target: 0 }
            ],
            gracefulRampDown: "10s"
        }
    },
    thresholds: {
        http_req_failed: ["rate<0.01"],
        server_errors: ["rate==0"],
        "http_req_duration{kind:page}": ["p(95)<800"],
        "http_req_duration{kind:static}": ["p(95)<300"],
        "http_req_duration{kind:api}": ["p(95)<500"]
    }
};

const PAGES = ["/", "/entrar"];
const STATIC = ["/app.css", "/css/base.css", "/images/pocketvault-primary-blue.png", "/manifest.webmanifest", "/favicon.png"];
const API = ["/api/auth/antiforgery", "/api/auth/session"];

function track(response) {
    serverErrors.add(response.status >= 500);
    if (response.status === 429) rateLimited.add(1);
    return response;
}

export default function () {
    group("pages", () => {
        for (const path of PAGES) {
            const response = track(http.get(BASE_URL + path, { tags: { kind: "page" } }));
            check(response, { "página 200": (r) => r.status === 200 });
        }
    });
    group("static", () => {
        for (const path of STATIC) {
            const response = track(http.get(BASE_URL + path, { tags: { kind: "static" } }));
            check(response, { "estático 200/304": (r) => r.status === 200 || r.status === 304 });
        }
    });
    group("api anónima", () => {
        for (const path of API) {
            // 200 (antiforgery), 401 (sem sessão) ou 429 (limite de pedidos) são respostas corretas; 5xx não.
            const response = track(http.get(BASE_URL + path, { tags: { kind: "api" } }));
            check(response, { "sem erro de servidor": (r) => r.status < 500 });
        }
    });
    sleep(1 + Math.random() * 2);
}
