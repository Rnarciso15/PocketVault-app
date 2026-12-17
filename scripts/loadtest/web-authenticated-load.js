// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Teste de carga k6 do fluxo AUTENTICADO do cofre Web: leitura/sincronização, escritas pequenas e uploads de documentos.
// Só contra o PocketVault.LoadTestHost (host local, base descartável, dados sintéticos); recusa hosts não locais.
// As contas e sessões vêm de um ficheiro de semente criado por Run-LoadTest.ps1 (POST /__loadtest/seed no host):
//   k6 run -e BASE_URL=http://127.0.0.1:5290 -e SEED_FILE=C:\temp\seed.json scripts/loadtest/web-authenticated-load.js
// Por Docker: BASE_URL=http://host.docker.internal:5290 e SEED_FILE=/out/seed.json (ver Run-LoadTest.ps1).
//
// Cada VU é um utilizador (uma conta). As rotas de cofre têm limite de 30 pedidos/min por conta e origem (constante de
// segurança), por isso o ritmo por omissão é o de uma pessoa (THINK_MIN..THINK_MAX segundos entre ações); respostas 429
// são contadas à parte (rate_limited_429) e não contam como falha. Envelopes e blocos são bytes aleatórios opacos: o
// servidor nunca decifra, nada aqui implementa criptografia.
import http from "k6/http";
import { check, group, sleep } from "k6";
import { Counter, Rate, Trend } from "k6/metrics";

const BASE_URL = (__ENV.BASE_URL || "http://127.0.0.1:5290").replace(/\/$/, "");
const VUS = Number(__ENV.VUS || 100);
const DURATION = __ENV.DURATION || "2m30s";
const RAMP = __ENV.RAMP || "30s";
const THINK_MIN = Number(__ENV.THINK_MIN || 5);
const THINK_MAX = Number(__ENV.THINK_MAX || 10);
const READ_WEIGHT = Number(__ENV.READ_WEIGHT || 60);
const WRITE_WEIGHT = Number(__ENV.WRITE_WEIGHT || 25); // o resto é upload
const BIG_PCT = Number(__ENV.BIG_PCT || 5);            // percentagem de uploads com 3,5 MiB (4 blocos)
const MEDIUM_PCT = Number(__ENV.MEDIUM_PCT || 15);     // percentagem de uploads com 1,5 MiB (2 blocos)
const SEED_FILE = __ENV.SEED_FILE;

const LOCAL_HOST = /^https?:\/\/(127\.0\.0\.1|localhost|\[::1\]|host\.docker\.internal)(:\d+)?$/;
if (!LOCAL_HOST.test(BASE_URL) && __ENV.ALLOW_NON_LOCAL !== "1") {
    throw new Error("BASE_URL tem de ser local (127.0.0.1/localhost/host.docker.internal). Nunca apontar à produção.");
}
if (!SEED_FILE) throw new Error("SEED_FILE é obrigatório (criado por Run-LoadTest.ps1 a partir de /__loadtest/seed).");
const seed = JSON.parse(open(SEED_FILE).replace(/^﻿/, ""));
if (!seed.accounts || seed.accounts.length < 1) throw new Error("A semente não tem contas.");

// 2xx e 429 são respostas esperadas; qualquer outra conta como falha em http_req_failed.
http.setResponseCallback(http.expectedStatuses({ min: 200, max: 299 }, 429));

const serverErrors = new Rate("server_errors");
const unexpected = new Rate("unexpected_status");
const rateLimited = new Counter("rate_limited_429");
const uploads = new Counter("uploads_committed");
const uploadedBytes = new Counter("uploaded_ciphertext_bytes");
const uploadDuration = new Trend("upload_total_duration", true);

export const options = {
    // A sessão e o cookie antiforgery vivem na jar do VU durante todo o teste (por omissão o k6 limpa-a a cada iteração).
    noCookiesReset: true,
    scenarios: {
        users: {
            executor: "ramping-vus",
            startVUs: 0,
            stages: [
                { duration: RAMP, target: VUS },
                { duration: DURATION, target: VUS },
                { duration: "15s", target: 0 }
            ],
            gracefulRampDown: "30s",
            gracefulStop: "60s"
        }
    },
    thresholds: {
        server_errors: ["rate==0"],
        http_req_failed: ["rate<0.01"],
        unexpected_status: ["rate<0.01"],
        "http_req_duration{kind:read}": ["p(95)<800"],
        "http_req_duration{kind:write}": ["p(95)<1500"],
        "http_req_duration{kind:upload}": ["p(95)<1500"],
        checks: ["rate>0.99"]
    }
};

const CHUNK = 1024 * 1024;
const OVERHEAD = 66 + 12 + 16;

function randomBuffer(bytes) {
    const words = new Uint32Array(Math.ceil(bytes / 4));
    for (let i = 0; i < words.length; i++) words[i] = Math.floor(Math.random() * 4294967296);
    return words.buffer.slice(0, bytes);
}
const BLOCK = randomBuffer(CHUNK + OVERHEAD); // reutilizado por pedido; não é conteúdo real nem chave.
const ENVELOPES = [randomBuffer(120), randomBuffer(160), randomBuffer(200)];

const ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
function b64url(buffer) {
    const bytes = new Uint8Array(buffer);
    let out = "";
    for (let i = 0; i < bytes.length; i += 3) {
        const n = (bytes[i] << 16) | ((bytes[i + 1] || 0) << 8) | (bytes[i + 2] || 0);
        out += ALPHABET[(n >> 18) & 63] + ALPHABET[(n >> 12) & 63];
        if (i + 1 < bytes.length) out += ALPHABET[(n >> 6) & 63];
        if (i + 2 < bytes.length) out += ALPHABET[n & 63];
    }
    return out;
}
function uuid() {
    const hex = (n) => Array.from({ length: n }, () => Math.floor(Math.random() * 16).toString(16)).join("");
    return `${hex(8)}-${hex(4)}-4${hex(3)}-${"89ab"[Math.floor(Math.random() * 4)]}${hex(3)}-${hex(12)}`;
}
const envelope = () => b64url(ENVELOPES[Math.floor(Math.random() * ENVELOPES.length)]);

// Estado por VU (cada VU é um runtime isolado).
let me = null;
let token = null;
const myEntries = []; // { id, revision }

let logged = 0;
const LOG_UNEXPECTED = Number(__ENV.LOG_UNEXPECTED || 10); // quantas respostas inesperadas cada VU regista (diagnóstico)
// 503 com `replica-busy` é a contrapressão desenhada (I4: no máximo N leituras da réplica em simultâneo, com Retry-After): conta
// como limitação, não como erro do servidor nem como resposta inesperada. Qualquer outro 503 continua a ser erro.
const isReplicaBusy = (response) => response.status === 503 && response.headers["Retry-After"] !== undefined
    && typeof response.body === "string" && response.body.includes("replica-busy");
function track(response, expected) {
    const busy = isReplicaBusy(response);
    serverErrors.add(response.status >= 500 && !busy);
    if (response.status === 429 || busy) rateLimited.add(1);
    else {
        const bad = !expected.includes(response.status);
        unexpected.add(bad);
        if (bad && logged < LOG_UNEXPECTED) { logged++; console.warn(`inesperado: ${response.request.method} ${response.url.replace(BASE_URL, "").replace(/[0-9a-f]{8}-[0-9a-f-]{27}/g, "{id}")} -> HTTP ${response.status}`); }
    }
    return response;
}

function params(kind, name, extra = {}) {
    return { tags: { kind, name }, headers: { ...(extra.headers || {}) }, timeout: extra.timeout || "60s" };
}
function writeHeaders(extra = {}) {
    return { RequestVerificationToken: token, "Idempotency-Key": uuid(), ...extra };
}
const json = { "Content-Type": "application/json" };

function login() {
    const account = seed.accounts[(__VU - 1) % seed.accounts.length];
    me = account;
    const jar = http.cookieJar();
    jar.set(BASE_URL, "__Host-PocketVault-Session", account.session, { path: "/" });
    const response = http.get(`${BASE_URL}/api/auth/antiforgery`, params("auth", "antiforgery"));
    track(response, [200]);
    check(response, { "antiforgery 200": (r) => r.status === 200 });
    token = response.status === 200 ? response.json("requestToken") : null;
    const session = http.get(`${BASE_URL}/api/auth/session`, params("auth", "session"));
    track(session, [200]);
    check(session, { "sessão autenticada": (r) => r.status === 200 && r.json("authenticated") === true });
}

function readJourney() {
    const root = `${BASE_URL}/api/vaults/${me.vaultId}`;
    group("leitura e sincronização", () => {
        // O primeiro carregamento do cofre no browser: réplica cifrada completa.
        const replica = track(http.get(`${root}/replica`, params("read", "replica")), [200]);
        check(replica, { "replica 200/429/busy": (r) => r.status === 200 || r.status === 429 || isReplicaBusy(r) });
        const changes = track(http.get(`${root}/changes?since=0`, params("read", "changes")), [200]);
        check(changes, { "changes 200/429": (r) => r.status === 200 || r.status === 429 });
        const list = track(http.get(`${root}/records/entries?limit=20`, params("read", "list")), [200]);
        check(list, { "list 200/429": (r) => r.status === 200 || r.status === 429 });
        const id = me.recordIds[Math.floor(Math.random() * me.recordIds.length)];
        const one = track(http.get(`${root}/records/entries/${id}`, params("read", "get")), [200]);
        check(one, { "get 200/429": (r) => r.status === 200 || r.status === 429 });
    });
}

function writeJourney() {
    const root = `${BASE_URL}/api/vaults/${me.vaultId}/records/entries`;
    group("escritas pequenas", () => {
        const id = uuid();
        const created = track(http.post(root, JSON.stringify({ recordId: id, revision: "1", envelope: envelope() }),
            { ...params("write", "create"), headers: writeHeaders(json) }), [201]);
        check(created, { "create 201/429": (r) => r.status === 201 || r.status === 429 });
        if (created.status !== 201) return;
        let revision = 1;
        const updated = track(http.put(`${root}/${id}`, JSON.stringify({ expectedRevision: String(revision), revision: String(revision + 1), envelope: envelope() }),
            { ...params("write", "update"), headers: writeHeaders(json) }), [200]);
        check(updated, { "update 200/429": (r) => r.status === 200 || r.status === 429 });
        if (updated.status === 200) revision++;
        // Dois em cada três registos novos são apagados no fim (tombstone), para o cofre não crescer sem fim.
        if (Math.random() < 0.67) {
            const deleted = track(http.del(`${root}/${id}`, JSON.stringify({ expectedRevision: String(revision), revision: String(revision + 1) }),
                { ...params("write", "delete"), headers: writeHeaders(json) }), [204]);
            check(deleted, { "delete 204/429": (r) => r.status === 204 || r.status === 429 });
        }
    });
}

function pickDocumentBytes() {
    const roll = Math.random() * 100;
    if (roll < BIG_PCT) return 3.5 * CHUNK;
    if (roll < BIG_PCT + MEDIUM_PCT) return 1.5 * CHUNK;
    return 4096 + Math.floor(Math.random() * 196608); // 4 a 200 KiB: um só bloco
}

function uploadJourney() {
    const root = `${BASE_URL}/api/vaults/${me.vaultId}`;
    group("upload de documento", () => {
        const started = Date.now();
        const total = Math.floor(pickDocumentBytes());
        const chunks = Math.ceil(total / CHUNK);
        const contentId = uuid();
        const begin = track(http.post(`${root}/documents/${contentId}`, JSON.stringify({ totalChunks: chunks, totalContentBytes: total }),
            { ...params("upload", "begin"), headers: writeHeaders(json) }), [201]);
        check(begin, { "begin 201/429": (r) => r.status === 201 || r.status === 429 });
        if (begin.status !== 201) return;

        let bytes = 0;
        for (let index = 0; index < chunks; index++) {
            const plain = Math.min(CHUNK, total - index * CHUNK);
            const size = plain + OVERHEAD;
            const body = size === BLOCK.byteLength ? BLOCK : BLOCK.slice(0, size);
            const put = track(http.put(`${root}/documents/${contentId}/chunks/${index}`, body,
                { ...params("upload", "chunk"), headers: writeHeaders({ "Content-Type": "application/octet-stream" }) }), [201]);
            check(put, { "chunk 201/429": (r) => r.status === 201 || r.status === 429 });
            if (put.status !== 201) { abort(root, contentId); return; }
            bytes += size;
        }
        const commit = track(http.post(`${root}/documents/${contentId}/commit`, JSON.stringify({ header: b64url(randomBuffer(64)) }),
            { ...params("upload", "commit"), headers: writeHeaders(json) }), [200]);
        check(commit, { "commit 200/429": (r) => r.status === 200 || r.status === 429 });
        if (commit.status !== 200) { abort(root, contentId); return; }

        const recordId = uuid();
        const record = track(http.post(`${root}/records/documents`, JSON.stringify({ recordId, revision: "1", envelope: envelope(), contentId }),
            { ...params("upload", "doc-record"), headers: writeHeaders(json) }), [201]);
        check(record, { "doc-record 201/429": (r) => r.status === 201 || r.status === 429 });
        if (record.status === 201) {
            uploads.add(1);
            uploadedBytes.add(bytes);
            uploadDuration.add(Date.now() - started);
            // Descarregar o primeiro bloco de volta (20%) e apagar metade dos documentos (liberta a quota).
            if (Math.random() < 0.2) {
                const down = track(http.get(`${root}/documents/${contentId}/chunks/0`, params("read", "doc-chunk")), [200]);
                check(down, { "doc-chunk 200/429": (r) => r.status === 200 || r.status === 429 });
            }
            if (Math.random() < 0.5) {
                const removed = track(http.del(`${root}/records/documents/${recordId}`, JSON.stringify({ expectedRevision: "1", revision: "2", contentId }),
                    { ...params("write", "doc-delete"), headers: writeHeaders(json) }), [204]);
                check(removed, { "doc-delete 204/429": (r) => r.status === 204 || r.status === 429 });
            }
        }
    });
}

// Desiste de um upload a meio (liberta lease e reserva de quota): é o que um cliente faz depois de um 429/erro.
function abort(root, contentId) {
    const idempotencyKey = uuid();
    let response;
    for (let attempt = 0; attempt < 2; attempt++) {
        response = track(http.del(`${root}/documents/${contentId}`, null,
            { ...params("upload", "abort"), headers: writeHeaders({ "Idempotency-Key": idempotencyKey }) }), [204, 404]);
        if ([204, 404].includes(response.status) || response.status !== 429 || attempt === 1) break;
        const retryAfter = Number(response.headers["Retry-After"] ?? response.headers["retry-after"]);
        sleep(Number.isFinite(retryAfter) && retryAfter > 0 ? Math.min(retryAfter, 60) + 0.1 : 1);
    }
    check(response, { "abort 204/404 after rate-limit retry": (r) => [204, 404].includes(r.status) });
}

export default function () {
    if (me === null) login();
    if (token === null) { sleep(2); login(); return; }
    const roll = Math.random() * 100;
    if (roll < READ_WEIGHT) readJourney();
    else if (roll < READ_WEIGHT + WRITE_WEIGHT) writeJourney();
    else uploadJourney();
    sleep(THINK_MIN + Math.random() * (THINK_MAX - THINK_MIN));
}

// O host só aceita /__loadtest/* a partir de loopback; a partir de um contentor Docker responde 403. A verificação
// autoritativa é feita por Run-LoadTest.ps1 depois do k6; aqui é só um aviso quando a rota está acessível.
export function teardown() {
    const response = http.get(`${BASE_URL}/__loadtest/verify`, { tags: { kind: "teardown" } });
    if (response.status !== 200) {
        console.warn(`verify indisponível a partir do k6 (HTTP ${response.status}); Run-LoadTest.ps1 faz a verificação final.`);
        return;
    }
    const v = response.json();
    console.log(`verify: leasesActive=${v.leasesActive} reservationsStuck=${v.reservationsStuck} contentsUploading=${v.contentsUploading} sqlDeadlocks=${v.sqlDeadlocksTotal}`);
    check(v, {
        "sem leases ativas": (x) => x.leasesActive === 0,
        "sem reservas de quota presas": (x) => x.reservationsStuck === 0,
        "sem uploads por fechar": (x) => x.contentsUploading === 0,
        "contador global corresponde à soma independente": (x) => x.storageCounterMatches === true
    });
}
