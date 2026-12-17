// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Verificador de fumo do fluxo autenticado, SEM k6: semeia contas sintéticas no PocketVault.LoadTestHost, faz leitura,
// escritas e upload de documentos (begin, blocos, commit, registo, leitura, remoção) com 1 e depois N clientes
// concorrentes, e no fim verifica quotas, reservas, leases e erros do servidor através de /__loadtest/verify.
//
//   node scripts/loadtest/smoke-check.mjs --base http://127.0.0.1:5290 [--clients 20] [--big-mb 5] [--records 5] [--cold 20] [--contention 6] [--out resumo.json]
//
// Só contra um host local (127.0.0.1/localhost) com dados sintéticos. Os envelopes e blocos são bytes aleatórios opacos:
// o servidor nunca decifra, por isso nada aqui implementa criptografia. Código de saída 0 só se tudo passar.
import { randomBytes, randomUUID } from "node:crypto";
import { writeFileSync } from "node:fs";

const args = Object.fromEntries(process.argv.slice(2).reduce((pairs, value, index, all) =>
    value.startsWith("--") ? [...pairs, [value.slice(2), all[index + 1] ?? "true"]] : pairs, []));
const BASE = (args.base ?? "http://127.0.0.1:5290").replace(/\/$/, "");
const CLIENTS = Number(args.clients ?? 20);
const BIG_MB = Number(args["big-mb"] ?? 5);
const CONTENTION = Number(args.contention ?? 6);
const COLD = Number(args.cold ?? 20);
const RECORDS = Number(args.records ?? 5);
if (!/^https?:\/\/(127\.0\.0\.1|localhost|\[::1\])(:\d+)?$/.test(BASE)) {
    console.error("RECUSADO: --base tem de ser local (127.0.0.1/localhost).");
    process.exit(2);
}

const CHUNK = 1024 * 1024;
const OVERHEAD = 66 + 12 + 16;
const b64url = (bytes) => Buffer.from(bytes).toString("base64").replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
const timings = new Map();
const statusCounts = new Map();
const failures = [];
let rateLimited = 0;
let replicaBusy = 0;

async function call(client, name, method, path, { body, json, expect, headers = {}, write = false } = {}) {
    const requestHeaders = { Cookie: client.cookie, ...headers };
    if (write) {
        requestHeaders.RequestVerificationToken = client.token;
        requestHeaders["Idempotency-Key"] = headers["Idempotency-Key"] ?? randomUUID();
    }
    let payload = body;
    if (json !== undefined) { payload = JSON.stringify(json); requestHeaders["Content-Type"] = "application/json"; }
    const started = performance.now();
    const response = await fetch(BASE + path, { method, headers: requestHeaders, body: payload });
    const buffer = Buffer.from(await response.arrayBuffer());
    const elapsed = performance.now() - started;
    if (!timings.has(name)) timings.set(name, []);
    timings.get(name).push(elapsed);
    const key = `${name} ${response.status}`;
    statusCounts.set(key, (statusCounts.get(key) ?? 0) + 1);
    if (response.status === 429) rateLimited++;
    // 503 da réplica ocupada é o limite de proteção por processo (ReplicaReadGate, por omissão 2 leituras): esperado sob concorrência, com Retry-After.
    const replicaIsBusy = response.status === 503 && name === "read.replica" && response.headers.has("retry-after");
    if (replicaIsBusy) replicaBusy++;
    const allowed = expect ?? [200];
    if (!allowed.includes(response.status) && response.status !== 429 && !replicaIsBusy) {
        failures.push(`${name}: HTTP ${response.status} (esperado ${allowed.join("/")}) ${buffer.toString("utf8", 0, 120)}`);
    }
    return { status: response.status, buffer, response, json: () => JSON.parse(buffer.toString("utf8")) };
}

async function openClient(account) {
    const cookie = `__Host-PocketVault-Session=${account.session}`;
    const response = await fetch(BASE + "/api/auth/antiforgery", { headers: { Cookie: cookie } });
    if (response.status !== 200) throw new Error("antiforgery HTTP " + response.status);
    const token = (await response.json()).requestToken;
    const antiforgeryCookie = response.headers.getSetCookie().map((value) => value.split(";")[0]).join("; ");
    return { ...account, cookie: `${cookie}; ${antiforgeryCookie}`, token };
}

function plan(totalBytes) {
    const chunks = Math.ceil(totalBytes / CHUNK);
    return { chunks, sizes: Array.from({ length: chunks }, (_, i) => Math.min(CHUNK, totalBytes - i * CHUNK) + OVERHEAD) };
}

async function abortUpload(client, contentId, label) {
    const idempotencyKey = randomUUID();
    for (let attempt = 0; attempt < 2; attempt++) {
        const result = await call(client, `${label}.abort`, "DELETE",
            `/api/vaults/${client.vaultId}/documents/${contentId}`,
            { expect: [204, 404], write: true, headers: { "Idempotency-Key": idempotencyKey } });
        if (result.status === 204 || result.status === 404) return;
        if (result.status !== 429 || attempt === 1) break;

        const retryAfter = Number(result.response.headers.get("Retry-After"));
        await new Promise((resolve) => setTimeout(resolve, (Number.isFinite(retryAfter) && retryAfter > 0 ? retryAfter : 1) * 1000 + 100));
    }
    failures.push(`${label}.abort: upload cleanup was rejected`);
}

async function uploadDocument(client, totalBytes, label) {
    const contentId = randomUUID();
    const { chunks, sizes } = plan(totalBytes);
    const root = `/api/vaults/${client.vaultId}`;
    const begin = await call(client, `${label}.begin`, "POST", `${root}/documents/${contentId}`,
        { json: { totalChunks: chunks, totalContentBytes: totalBytes }, expect: [201], write: true });
    if (begin.status === 429) return { rateLimited: true };
    if (begin.status !== 201) return { failed: true };
    const data = sizes.map((size) => randomBytes(size));
    for (let index = 0; index < chunks; index++) {
        const put = await call(client, `${label}.chunk`, "PUT", `${root}/documents/${contentId}/chunks/${index}`,
            { body: data[index], expect: [201], write: true, headers: { "Content-Type": "application/octet-stream" } });
        if (put.status === 429) {
            await abortUpload(client, contentId, label);
            return { rateLimited: true, contentId };
        }
    }
    // Repetir o mesmo bloco com os mesmos bytes tem de ser inofensivo (200).
    await call(client, `${label}.chunk-replay`, "PUT", `${root}/documents/${contentId}/chunks/0`,
        { body: data[0], expect: [200], write: true, headers: { "Content-Type": "application/octet-stream" } });
    const commitKey = randomUUID();
    const header = b64url(randomBytes(64));
    const commit = await call(client, `${label}.commit`, "POST", `${root}/documents/${contentId}/commit`,
        { json: { header }, expect: [200], write: true, headers: { "Idempotency-Key": commitKey } });
    if (commit.status === 429) {
        await abortUpload(client, contentId, label);
        return { rateLimited: true, contentId };
    }
    // O mesmo pedido com a mesma chave tem de responder igual (repetição idempotente).
    await call(client, `${label}.commit-replay`, "POST", `${root}/documents/${contentId}/commit`,
        { json: { header }, expect: [200], write: true, headers: { "Idempotency-Key": commitKey } });
    const recordId = randomUUID();
    const record = await call(client, `${label}.doc-record`, "POST", `${root}/records/documents`,
        { json: { recordId, revision: "1", envelope: b64url(randomBytes(200)), contentId }, expect: [201], write: true });
    return { contentId, recordId, data, header, recordCreated: record.status === 201 };
}

async function scenario(client, { bigBytes = 0, label = "doc" } = {}) {
    const root = `/api/vaults/${client.vaultId}`;
    // Leitura / sincronização.
    const replica = await call(client, "read.replica", "GET", `${root}/replica`);
    if (replica.status === 200) {
        const body = replica.json();
        if (body.entries?.length !== client.recordIds.length) failures.push(`read.replica: ${body.entries?.length} entradas, esperadas ${client.recordIds.length}`);
    }
    await call(client, "read.changes", "GET", `${root}/changes?since=0`);
    await call(client, "read.list", "GET", `${root}/records/entries?limit=10`);
    await call(client, "read.get", "GET", `${root}/records/entries/${client.recordIds[0]}`);

    // Escritas pequenas: criar, atualizar, apagar.
    const entry = randomUUID();
    await call(client, "write.create", "POST", `${root}/records/entries`,
        { json: { recordId: entry, revision: "1", envelope: b64url(randomBytes(160)) }, expect: [201], write: true });
    await call(client, "write.update", "PUT", `${root}/records/entries/${entry}`,
        { json: { expectedRevision: "1", revision: "2", envelope: b64url(randomBytes(170)) }, expect: [200], write: true });
    await call(client, "write.delete", "DELETE", `${root}/records/entries/${entry}`,
        { json: { expectedRevision: "2", revision: "3" }, expect: [204], write: true });

    // Upload pequeno, leitura de volta e remoção.
    const small = await uploadDocument(client, 4096, label);
    if (small.contentId && small.recordCreated) {
        const meta = await call(client, "read.doc-meta", "GET", `${root}/documents/${small.contentId}`);
        if (meta.status === 200 && meta.json().state !== "committed") failures.push("read.doc-meta: estado diferente de committed");
        const chunk = await call(client, "read.doc-chunk", "GET", `${root}/documents/${small.contentId}/chunks/0`);
        if (chunk.status === 200 && !chunk.buffer.equals(small.data[0])) failures.push("read.doc-chunk: bytes devolvidos diferem dos enviados");
        await call(client, "write.doc-delete", "DELETE", `${root}/records/documents/${small.recordId}`,
            { json: { expectedRevision: "1", revision: "2", contentId: small.contentId }, expect: [204], write: true });
    }
    if (bigBytes > 0) {
        const big = await uploadDocument(client, bigBytes, "bigdoc");
        if (big.contentId && big.recordCreated) {
            const last = plan(bigBytes).chunks - 1;
            const chunk = await call(client, "read.bigdoc-chunk", "GET", `${root}/documents/${big.contentId}/chunks/${last}`);
            if (chunk.status === 200 && !chunk.buffer.equals(big.data[last])) failures.push("read.bigdoc-chunk: bytes diferem");
        }
    }
}

const percentile = (values, p) => { const sorted = [...values].sort((a, b) => a - b); return sorted[Math.min(sorted.length - 1, Math.ceil(p * sorted.length) - 1)]; };

async function phase(name, task) {
    const started = performance.now();
    await task();
    const seconds = (performance.now() - started) / 1000;
    console.log(`fase ${name}: ${seconds.toFixed(2)} s`);
    return seconds;
}

async function main() {
    const total = 1 + CLIENTS + 1;
    const seedResponse = await fetch(`${BASE}/__loadtest/seed?n=${total}&records=${RECORDS}`, { method: "POST" });
    if (seedResponse.status !== 200) throw new Error("semente HTTP " + seedResponse.status);
    const seed = await seedResponse.json();
    const accounts = seed.accounts;
    console.log(`semeadas ${accounts.length} contas sintéticas (quota ${seed.quotaBytes} bytes)`);
    const clients = await Promise.all(accounts.map(openClient));
    const phases = {};

    phases.single = await phase("1 cliente (inclui documento de " + BIG_MB + " MiB)", () => scenario(clients[0], { bigBytes: BIG_MB * CHUNK, label: "doc" }));
    phases.concurrent = await phase(`${CLIENTS} clientes concorrentes`, () => Promise.all(clients.slice(1, 1 + CLIENTS).map((client) => scenario(client))));
    // Contenção: vários uploads simultâneos da MESMA conta disputam o lock de quota (ADR-0066).
    const hot = clients[clients.length - 1];
    phases.contention = await phase(`${CONTENTION} uploads simultâneos na mesma conta`, () =>
        Promise.all(Array.from({ length: CONTENTION }, (_, i) => uploadDocument(hot, 4096, "contention"))));

    // Aguarda o fim das tarefas em segundo plano antes de verificar.
    await new Promise((resolve) => setTimeout(resolve, 1500));
    const verify = await (await fetch(`${BASE}/__loadtest/verify`)).json();

    const summary = [];
    for (const [name, values] of [...timings].sort()) {
        summary.push({ operacao: name, n: values.length, p50: +percentile(values, 0.5).toFixed(1), p95: +percentile(values, 0.95).toFixed(1), max: +Math.max(...values).toFixed(1) });
    }
    console.table(summary);
    console.log("estados:", Object.fromEntries([...statusCounts].sort()));

    const checks = [
        ["leases ativas = 0", verify.leasesActive === 0],
        ["reservas de quota presas = 0", verify.reservationsStuck === 0],
        ["reservas ativas = 0", verify.reservationsActive === 0],
        ["conteúdos em upload = 0", verify.contentsUploading === 0],
        ["contador global corresponde à soma independente", verify.storageCounterMatches === true],
        ["sem erros registados no servidor", Object.keys(verify.serverErrorLogs ?? {}).length === 0],
        ["sem pedidos inesperados", failures.length === 0],
        ["blocos em disco presentes para os conteúdos confirmados", verify.contentsCommitted === 0 || verify.documentFilesOnDisk > 0]
    ];
    for (const [label, ok] of checks) console.log(`${ok ? "OK    " : "FALHOU"} ${label}`);
    if (failures.length) console.log("falhas:\n  " + failures.slice(0, 20).join("\n  "));
    console.log(`429 observados: ${rateLimited}`);
    console.log(`503 replica-busy (limite de proteção, esperado): ${replicaBusy}`);
    console.log("verify:", JSON.stringify(verify));

    // Fase informativa: arranque a frio. Contas novas (sem linha de lock de quota) e cofres vazios fazem o primeiro registo
    // todas ao mesmo tempo. Não conta para o código de saída: documenta o comportamento do produto.
    let cold = null;
    if (COLD > 0) {
        const coldSeedResponse = await fetch(`${BASE}/__loadtest/seed?n=${COLD}&records=0&warmLocks=0`, { method: "POST" });
        const coldClients = await Promise.all((await coldSeedResponse.json()).accounts.map(openClient));
        const before = await (await fetch(`${BASE}/__loadtest/verify`)).json();
        const codes = new Map();
        await phase(`${COLD} primeiros registos simultâneos (contas novas, cofres vazios)`, () => Promise.all(coldClients.map(async (client) => {
            const response = await call(client, "cold.first-write", "POST", `/api/vaults/${client.vaultId}/records/entries`,
                { json: { recordId: randomUUID(), revision: "1", envelope: b64url(randomBytes(160)) }, expect: [201, 500, 503], write: true });
            codes.set(response.status, (codes.get(response.status) ?? 0) + 1);
        })));
        const after = await (await fetch(`${BASE}/__loadtest/verify`)).json();
        cold = { statusCodes: Object.fromEntries(codes), deadlocksDelta: (after.sqlDeadlocksTotal ?? 0) - (before.sqlDeadlocksTotal ?? 0), serverErrorLogs: after.serverErrorLogs };
        console.log("arranque a frio:", JSON.stringify(cold));
    }

    if (args.out) writeFileSync(args.out, JSON.stringify({ phases, summary, statusCounts: Object.fromEntries(statusCounts), rateLimited, verify, cold, failures, checks: checks.map(([l, ok]) => ({ l, ok })) }, null, 2));
    process.exit(checks.every(([, ok]) => ok) ? 0 : 1);
}

main().catch((error) => { console.error("ERRO:", error.message); process.exit(1); });
