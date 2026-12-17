// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { buildVaultCsv, exportCsvFileName, quoteCsv } from "../../src/PocketVault.Web/Client/security/vault-csv-export.js";

const entries = [
    { name: "Zeta", url: "https://z.example.invalid", username: "u", password: "=p\"w,1\n2", notes: "nota", category: "Banca", isFavorite: true },
    { name: "alfa, A", url: "", username: " u2", password: "x", notes: "", category: null, isFavorite: false }
];

test("RFC 4180: aspas, vírgulas, quebras de linha e espaços nas pontas", () => {
    assert.equal(quoteCsv("simples"), "simples");
    assert.equal(quoteCsv("a,b"), "\"a,b\"");
    assert.equal(quoteCsv("a\"b"), "\"a\"\"b\"");
    assert.equal(quoteCsv(" a"), "\" a\"");
    assert.equal(quoteCsv(null), "");
});

test("formato Google: cabeçalho, ordem por nome e password intacta mesmo a começar por «=»", () => {
    const lines = buildVaultCsv(entries, "google").split("\r\n");
    assert.equal(lines[0], "name,url,username,password,note");
    assert.equal(lines[1], "\"alfa, A\",,\" u2\",x,");
    assert.ok(lines[2].startsWith("Zeta,https://z.example.invalid,u,\"=p\"\"w,1"), lines[2]);
    assert.ok(buildVaultCsv(entries).endsWith("\r\n"));
});

test("formato Bitwarden: pasta, favorito, tipo login e colunas do cabeçalho", () => {
    const text = buildVaultCsv(entries, "bitwarden");
    const [header, first, second] = text.split("\r\n");
    assert.equal(header, "folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp");
    assert.equal(first, ",0,login,\"alfa, A\",,,0,,\" u2\",x,");
    assert.ok(second.startsWith("Banca,1,login,Zeta,nota,,0,https://z.example.invalid,u,"), second);
});

test("formato KeePassXC: grupo primeiro", () => {
    const [header, first, second] = buildVaultCsv(entries, "keepass").split("\r\n");
    assert.equal(header, "Group,Title,Username,Password,URL,Notes,TOTP");
    assert.equal(first, ",\"alfa, A\",\" u2\",x,,,");
    assert.ok(second.startsWith("Banca,Zeta,u,"), second);
});

test("formato desconhecido é recusado e o nome do ficheiro não vem do utilizador", () => {
    assert.throws(() => buildVaultCsv(entries, "x"), RangeError);
    assert.equal(exportCsvFileName("bitwarden"), "pocketvault-palavras-passe-bitwarden.csv");
    assert.equal(exportCsvFileName("../x"), "pocketvault-palavras-passe-google.csv");
});
