// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Sonda de memória da leitura da réplica: um cofre grande (registos «entries» de 512 KiB, bytes aleatórios opacos) lido por
// 1 e depois N leitores concorrentes. A réplica lê o cofre inteiro (transação Serializable) e serializa-o numa resposta
// JSON; com um limite de memória (perfil monsterasp-premium) vê-se se aproxima ou ultrapassa o teto.
//
//   node scripts/loadtest/replica-stress.mjs --base http://127.0.0.1:5290 [--mb 100] [--readers 3] [--out resumo.json]
//
// Só contra um host local (LoadTestHost). Quem mede o pico de memória do processo é Run-LoadTest.ps1 (-Mode replica).
import { writeFileSync } from "node:fs";

const args = Object.fromEntries(process.argv.slice(2).reduce((pairs, value, index, all) =>
    value.startsWith("--") ? [...pairs, [value.slice(2), all[index + 1] ?? "true"]] : pairs, []));
const BASE = (args.base ?? "http://127.0.0.1:5290").replace(/\/$/, "");
const MB = Number(args.mb ?? 100);
const READERS = Number(args.readers ?? 3);
if (!/^https?:\/\/(127\.0\.0\.1|localhost|\[::1\])(:\d+)?$/.test(BASE)) { console.error("RECUSADO: --base tem de ser local."); process.exit(2); }

const ENVELOPE = 512 * 1024;
const records = Math.ceil((MB * 1024 * 1024) / ENVELOPE);
const seedResponse = await fetch(`${BASE}/__loadtest/seed?n=${READERS}&records=${records}&envelope=${ENVELOPE}`, { method: "POST" });
if (seedResponse.status !== 200) { console.error("semente HTTP " + seedResponse.status); process.exit(1); }
const accounts = (await seedResponse.json()).accounts;
console.log(`${accounts.length} cofres de ~${MB} MiB (${records} registos de 512 KiB cada)`);

async function read(account) {
    const started = performance.now();
    try {
        const response = await fetch(`${BASE}/api/vaults/${account.vaultId}/replica`, { headers: { Cookie: `__Host-PocketVault-Session=${account.session}` } });
        const buffer = await response.arrayBuffer();
        const result = { status: response.status, bytes: buffer.byteLength, ms: Math.round(performance.now() - started) };
        // 413 («replica-too-large») e 503 («replica-busy», limite de leituras simultâneas) são respostas esperadas desta sonda.
        if (response.status === 413 || response.status === 503) {
            try { result.error = JSON.parse(new TextDecoder().decode(buffer)).error; } catch { /* corpo não JSON */ }
        }
        return result;
    } catch (error) {
        return { status: 0, error: error.cause?.code ?? error.message, ms: Math.round(performance.now() - started) };
    }
}

const results = { single: await read(accounts[0]), concurrent: await Promise.all(accounts.map(read)) };
console.log("1 leitor:", JSON.stringify(results.single));
console.log(`${READERS} leitores (cofres distintos):`, JSON.stringify(results.concurrent));
// Um segundo ciclo com todos a ler o MESMO cofre ao mesmo tempo (um utilizador com vários separadores/dispositivos).
results.sameVault = await Promise.all(Array.from({ length: READERS }, () => read(accounts[0])));
console.log(`${READERS} leitores (mesmo cofre):`, JSON.stringify(results.sameVault));
if (args.out) writeFileSync(args.out, JSON.stringify({ mb: MB, readers: READERS, results }, null, 2));
const all = [results.single, ...results.concurrent, ...results.sameVault];
const byStatus = all.reduce((counts, r) => ({ ...counts, [r.status]: (counts[r.status] ?? 0) + 1 }), {});
console.log("Respostas por estado:", JSON.stringify(byStatus));
const expected = (r) => r.status === 200 || r.status === 429 || (r.status === 413 && r.error === "replica-too-large") || (r.status === 503 && r.error === "replica-busy");
const failed = all.filter((r) => !expected(r));
process.exit(failed.length === 0 ? 0 : 1);
