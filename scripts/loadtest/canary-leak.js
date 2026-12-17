// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Fase F — fugas de segredos: envia valores-canário únicos (passwords, emails, tokens, segredos de cofre sintéticos) por
// todos os caminhos de autenticação e de erro e escreve a lista de canários em /out/canaries.json. O script de corrida
// procura depois cada canário nos registos do contentor Web (nível Trace) e nos ficheiros de saída. Dados 100 % sintéticos.
import http from "k6/http";

const BASE_URL = __ENV.BASE_URL || "http://127.0.0.1:8080";
const SEED = JSON.parse(open(__ENV.SEED_FILE).replace(/^﻿/, ""));
const json = { "Content-Type": "application/json" };
const hex = (n) => Array.from({ length: n }, () => Math.floor(Math.random() * 16).toString(16)).join("");
const KINDS = ["bad-antiforgery", "bearer", "bootstrap", "broken-json-email", "broken-json-pwd", "email-register", "email-reset", "email-unknown", "entry-id", "envelope", "envelope-update", "form-body", "header", "idem", "invite", "no-antiforgery", "path", "pwd-register", "pwd-reset", "pwd-unknown", "pwd-wrong", "query", "record-id", "recovery", "reset-token", "session-cookie", "too-long", "totp", "vault-id", "wrong-type"];
export function setup() { return { canaries: KINDS.map((kind) => ({ kind, value: `CANARY-${kind}-${hex(20)}` })) }; }

export const options = { vus: 1, iterations: 1 };

export default function (data) {
    const canary = (kind) => data.canaries.find((c) => c.kind === kind).value;
    const jar = new http.CookieJar();
    const token = http.get(`${BASE_URL}/api/auth/antiforgery`, { jar }).json("requestToken");
    const h = { ...json, RequestVerificationToken: token };
    const post = (path, body, headers = h) => http.post(`${BASE_URL}${path}`, typeof body === "string" ? body : JSON.stringify(body), { jar, headers, tags: { name: path } });

    // Login com password errada para um email existente e para um inexistente.
    post("/api/auth/login/password", { email: SEED.accounts[0].email, password: canary("pwd-wrong") });
    post("/api/auth/login/password", { email: `${canary("email-unknown").toLowerCase()}@example.invalid`, password: canary("pwd-unknown") });
    // Registo, recuperação e reposição com canários.
    post("/api/auth/register/begin", { email: `${canary("email-register").toLowerCase()}@example.invalid`, password: canary("pwd-register"), bootstrapCode: canary("bootstrap"), inviteCode: canary("invite") });
    post("/api/auth/password-reset/request", { email: `${canary("email-reset").toLowerCase()}@example.invalid` });
    post("/api/auth/password-reset/complete", { token: canary("reset-token"), password: canary("pwd-reset") });
    post("/api/auth/login/totp", { challengeId: "00000000-0000-0000-0000-000000000000", code: canary("totp").replace(/\D/g, "").slice(0, 6) || "123456" });
    post("/api/auth/login/recovery", { challengeId: "00000000-0000-0000-0000-000000000000", code: canary("recovery") });
    // Corpos inválidos que contêm canários: JSON truncado, tipos errados, grande demais, tipo de conteúdo errado.
    post("/api/auth/login/password", `{"email":"${canary("broken-json-email")}","password":"${canary("broken-json-pwd")}`);
    post("/api/auth/login/password", { email: 12345, password: { nested: canary("wrong-type") } });
    post("/api/auth/login/password", { email: "a@example.invalid", password: canary("too-long") + "x".repeat(70000) });
    post("/api/auth/login/password", `email=a&password=${canary("form-body")}`, { "Content-Type": "application/x-www-form-urlencoded", RequestVerificationToken: token });
    // Antiforgery em falta e token inválido, cabeçalhos com canários.
    http.post(`${BASE_URL}/api/auth/login/password`, JSON.stringify({ email: "a@example.invalid", password: canary("no-antiforgery") }), { headers: json });
    http.post(`${BASE_URL}/api/auth/login/password`, JSON.stringify({ email: "a@example.invalid", password: "x" }), { headers: { ...json, RequestVerificationToken: canary("bad-antiforgery") } });
    http.get(`${BASE_URL}/api/auth/session`, { headers: { Cookie: `__Host-PocketVault-Session=${canary("session-cookie")}` } });
    http.get(`${BASE_URL}/api/auth/session`, { headers: { Authorization: `Bearer ${canary("bearer")}`, "X-Canary": canary("header") } });
    // Cofre: gravação com envelope e ids canário (rotas e corpos errados), com uma sessão válida.
    const cookie = `__Host-PocketVault-Session=${SEED.accounts[0].session}`;
    const vault = SEED.accounts[0].vaultId;
    http.post(`${BASE_URL}/api/vaults/${vault}/records/entries`, JSON.stringify({ recordId: canary("record-id"), revision: "1", envelope: canary("envelope") }), { headers: { ...h, Cookie: cookie }, jar });
    http.get(`${BASE_URL}/api/vaults/${canary("vault-id")}/replica`, { headers: { Cookie: cookie } });
    http.get(`${BASE_URL}/api/vaults/${vault}/records/entries/${canary("entry-id")}`, { headers: { Cookie: cookie } });
    http.put(`${BASE_URL}/api/vaults/${vault}/records/entries/${SEED.accounts[0].recordIds[0]}`, JSON.stringify({ expectedRevision: "1", revision: "2", envelope: canary("envelope-update") }), { headers: { ...h, Cookie: cookie, "Idempotency-Key": canary("idem") }, jar });
    // Rota inexistente com o canário no caminho e na query.
    http.get(`${BASE_URL}/api/${canary("path")}?q=${canary("query")}`);
    return;
}

export function handleSummary(data) {
    return { "/out/canaries.json": JSON.stringify(data.setup_data.canaries) };
}
