// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Verifica em JS (Node/WebCrypto) os vetores gerados pelo C# e escreve interop/web-kit-interop-js-v1.json para o C# verificar.
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";
import * as kit from "./kit-core.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const v = JSON.parse(readFileSync(join(here, "../interop/web-kit-interop-v1.json"), "utf8"));
const b = kit.fromHex;
const vaultId = kit.guid(v.vaultId), vaultKeyId = kit.guid(v.vaultKeyId), recoveryId = kit.guid(v.recoveryId);

test("HKDF-SHA256 (RFC 5869, caso 1)", async () => {
    const okm = await kit.hkdf(b("0b".repeat(22)), b("000102030405060708090a0b0c"), b("f0f1f2f3f4f5f6f7f8f9"), 42);
    assert.equal(kit.hex(okm), v.hkdfRfc5869Case1);
});

test("codificação do código PVKR1: formato e parse idênticos ao C#", () => {
    assert.equal(kit.formatCode(b(v.kitKey)), v.code);
    assert.deepEqual(Array.from(kit.parseCode(v.code.toLowerCase().replaceAll("-", " "))), Array.from(b(v.kitKey)));
    const tampered = v.code.slice(0, -1) + "B"; // "B" tem bits de preenchimento ≠ 0
    assert.equal(kit.parseCode(tampered), null, "preenchimento não nulo tem de ser recusado");
    assert.equal(kit.parseCode("PVKR1-AAAA"), null);
});

test("derivação do escalar e da chave pública de prova = C#", async () => {
    const scalar = await kit.deriveScalar(b(v.kitKey), vaultId, recoveryId);
    assert.equal(kit.hex(scalar), v.proofScalar);
    assert.equal(kit.hex(await kit.publicKeyFromScalar(scalar)), v.proofPublicKey);
});

test("descriptor PVKR v1: construção byte a byte igual e recuperação da VEK (código real do BrowserCore)", async () => {
    const descriptor = await kit.buildDescriptor({ kitKey: b(v.kitKey), vek: b(v.vek), vaultId, vaultKeyId, recoveryId, generation: 1, nonce: b(v.kitNonce) });
    assert.equal(kit.hex(descriptor), v.descriptor);
    assert.equal(descriptor.length, 191);
    assert.equal(kit.hex(kit.pvkrAad(1, vaultId, vaultKeyId, recoveryId)), v.pvkrAad);
    assert.equal(kit.hex(await kit.openDescriptor(b(v.descriptor), b(v.kitKey))), v.vek);
    await assert.rejects(kit.openDescriptor(b(v.descriptor), new Uint8Array(32)));
    // Um descriptor adulterado (geração no AAD) deixa de abrir.
    const bad = b(v.descriptor); bad[12] ^= 1;
    await assert.rejects(kit.openDescriptor(bad, b(v.kitKey)));
});

test("cabeçalho Web: PVHC + embrulho da VEK com a chave-mestra iguais ao C#", async () => {
    const header = { formatVersion: 2, schemaVersion: 1, vaultId, kdfAlgorithm: 1, kdfParameters: { memoryKiB: 262144, iterations: 3, parallelism: 4 }, salt: b(v.salt), vaultKeyId, wrappedVaultKey: b(v.wrappedVaultKey) };
    const wrapped = await kit.wrapHeader(header, b(v.masterKey), b(v.vek), b(v.headerNonce));
    assert.equal(kit.hex(wrapped), v.wrappedVaultKey);
    assert.equal(kit.hex(await kit.openHeader(header, b(v.masterKey))), v.vek);
});

test("mensagem de prova, hashes e verificação cruzada de assinaturas", async () => {
    const headerDto = { formatVersion: 2, schemaVersion: 1, vaultId, kdfAlgorithm: 1, kdfMemoryKiB: 262144, kdfIterations: 3, kdfParallelism: 4, salt: b(v.salt), vaultKeyId, wrappedVaultKey: b(v.wrappedVaultKey) };
    const hh = await kit.headerHash(headerDto);
    const kh = await kit.kitHash(b(v.descriptor), b(v.proofPublicKey));
    assert.equal(kit.hex(hh), v.headerHash);
    assert.equal(kit.hex(kh), v.kitHash);
    const message = kit.proofMessage(kit.ProofAction.RecoverHeader, b(v.challengeNonce), vaultId, 0, recoveryId, 1, hh, kh);
    assert.equal(kit.hex(message), v.proofMessage);
    // A assinatura do C# verifica em WebCrypto; a do JS é escrita para o C# verificar.
    assert.ok(await kit.verify(b(v.proofPublicKey), message, b(v.csharpSignature)));
    const jsSig = await kit.sign(b(v.proofScalar), message);
    assert.equal(jsSig.length, 64);
    assert.ok(await kit.verify(b(v.proofPublicKey), message, jsSig));
    const tamperedMsg = message.slice(); tamperedMsg[40] ^= 1;
    assert.equal(await kit.verify(b(v.proofPublicKey), tamperedMsg, jsSig), false);
    writeFileSync(join(here, "../interop/web-kit-interop-js-v1.json"), JSON.stringify({
        description: "Saída do JS (Node/WebCrypto) para verificação no C#; assinatura ECDSA não determinística",
        jsSignature: kit.hex(jsSig),
        jsDescriptor: kit.hex(await kit.buildDescriptor({ kitKey: b(v.kitKey), vek: b(v.vek), vaultId, vaultKeyId, recoveryId, generation: 1, nonce: b(v.kitNonce) })),
        jsWrappedVaultKey: v.wrappedVaultKey === kit.hex(await kit.wrapHeader({ formatVersion: 2, schemaVersion: 1, vaultId, kdfAlgorithm: 1, kdfParameters: { memoryKiB: 262144, iterations: 3, parallelism: 4 }, salt: b(v.salt), vaultKeyId, wrappedVaultKey: new Uint8Array(1) }, b(v.masterKey), b(v.vek), b(v.headerNonce))) ? v.wrappedVaultKey : "MISMATCH",
        jsProofPublicKey: kit.hex(await kit.publicKeyFromScalar(await kit.deriveScalar(b(v.kitKey), vaultId, recoveryId)))
    }, null, 2) + "\n");
});
