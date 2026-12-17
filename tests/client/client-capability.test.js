// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// ADR-0063, modo observação: o que o cliente Web declara tem de coincidir com o que o Desktop (C#) declara, e a
// extensão MV3 não ganha nada. Só dados sintéticos.
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { CLIENT_CAPABILITY, CLIENT_CAPABILITY_HEADER } from "../../src/PocketVault.Web/Client/security/vault-records-transport.js";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const read = relative => fs.readFileSync(path.join(root, relative), "utf8");

test("o cabeçalho e o valor do browser coincidem com PocketVault.Core.Vaults.ClientCapability", () => {
    const source = read("src/PocketVault.Core/Vaults/ClientCapability.cs");
    assert.equal(source.match(/HeaderName\s*=\s*"([^"]+)"/)[1], CLIENT_CAPABILITY_HEADER);
    assert.equal(source.match(/PreservesUnknownMembers\s*=\s*(\d+)/)[1], CLIENT_CAPABILITY);
    assert.equal(source.match(/\bCurrent\s*=\s*PreservesUnknownMembers/) !== null, true, "Current is the Phase 0 capability");
});

test("a capacidade declarada acompanha a preservação de membros desconhecidos da Fase 0", () => {
    const unknown = read("src/PocketVault.BrowserCore/src/records/unknown-members.js");
    assert.equal(unknown.match(/SUPPORTED_MIN_WRITER\s*=\s*(\d+)/)[1], CLIENT_CAPABILITY);
});

test("a extensão não declara nem usa o cabeçalho e o manifesto não pede o cabeçalho como permissão", () => {
    const manifest = JSON.parse(read("src/PocketVault.BrowserExtension/manifest.json"));
    assert.equal(JSON.stringify(manifest).includes("X-PV-Client-Capability"), false);
    for (const file of fs.readdirSync(path.join(root, "src/PocketVault.BrowserExtension/src"), { recursive: true })) {
        if (!String(file).endsWith(".js")) continue;
        assert.equal(read(`src/PocketVault.BrowserExtension/src/${file}`).includes("X-PV-Client-Capability"), false, String(file));
    }
});

test("o servidor só observa: o filtro não devolve resultados nem usa o estado 426 nesta fase", () => {
    const filter = read("src/PocketVault.Web/Auth/ClientCapabilityObservation.cs");
    assert.doesNotMatch(filter, /Results\.|StatusCode|426|UpgradeRequired|return\s+Results/, "o filtro nunca responde");
    assert.match(filter, /return await next\(context\)/, "a escrita segue sempre");
    const endpoints = read("src/PocketVault.Web/Auth/EncryptedVaultRecordEndpoints.cs");
    assert.equal((endpoints.match(/\.ObserveClientCapability\(\)/g) ?? []).length, 3, "só POST, PUT e DELETE de registos");
});
