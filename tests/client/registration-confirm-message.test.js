// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

// Revisão M-9: a confirmação de um registo que não existe (email já usado ou recomeço dentro do prazo) falha como um código
// errado por desenho (ADR-0091); a mensagem tem de orientar sem revelar qual das duas causas aconteceu.
test("a confirmação do registo recusada explica as causas possíveis sem enumerar emails", async () => {
    const client = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    const start = client.indexOf("await account.confirmRegistration(");
    assert.ok(start > 0);
    const call = client.indexOf("signinError(", client.indexOf("} catch {", start));
    const failure = client.slice(call, client.indexOf(");", call) + 2);

    assert.match(failure, /O código não foi aceite/);
    assert.match(failure, /inicia sessão/);
    assert.match(failure, /10 minutos/);
    assert.doesNotMatch(failure, /já está registado|já existe|não existe/);
});
