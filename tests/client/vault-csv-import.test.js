import assert from "node:assert/strict";
import test from "node:test";
import { parseCsv, planImport, VaultImportError } from "../../src/PocketVault.Web/Client/security/vault-csv-import.js";
import { buildVaultCsv, EXPORT_FORMATS } from "../../src/PocketVault.Web/Client/security/vault-csv-export.js";

const sample = [{ name: "Exemplo, Lda", username: "ana@example.test", password: "sintética \"1\"\nx", url: "https://www.example.test/login", notes: " nota ", category: "Casa", isFavorite: true }];

test("ida e volta com os três formatos exportados pelo próprio cofre", () => {
    for (const format of EXPORT_FORMATS) {
        const { rows, counts } = planImport(buildVaultCsv(sample, format));
        assert.deepEqual(counts, { new: 1, duplicate: 0, invalid: 0 }, format);
        const entry = rows[0].entry;
        assert.equal(entry.name, sample[0].name);
        assert.equal(entry.password, sample[0].password);
        assert.equal(entry.username, sample[0].username);
        assert.equal(entry.url, sample[0].url);
        assert.equal(entry.notes, sample[0].notes);
    }
});

test("duplicados por site e utilizador, contra o cofre e dentro do ficheiro; inválidas sem password", () => {
    const csv = "Title,URL,Username,Password\nA,example.test,u,1\nB,https://www.example.test/x,U,2\nC,outro.test,u,\nD,cofre.test,v,3\n";
    const { rows, counts } = planImport(csv, [{ url: "https://cofre.test", username: "V" }]);
    assert.deepEqual(rows.map(row => row.status), ["new", "duplicate", "invalid", "duplicate"]);
    assert.deepEqual(counts, { new: 1, duplicate: 2, invalid: 1 });
});

test("recusa ficheiros que não são um CSV de passwords", () => {
    for (const text of ["", "a,b,c\n1,2,3\n", "name,url,username,password\n\"sem fim"])
        assert.throws(() => planImport(text), VaultImportError);
    assert.deepEqual(parseCsv("\uFEFFa,b\r\n\r\n1,\"2,3\"\r\n"), [["a", "b"], ["1", "2,3"]]);
});
