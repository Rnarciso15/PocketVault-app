// SPDX-License-Identifier: AGPL-3.0-only
// Regressão: o X do diálogo legal fechava e o ouvinte global reabria-o logo a seguir, porque o próprio <dialog>
// levava o atributo de gatilho data-legal-document.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const source = readFileSync(new URL("../../design-system/components/legal/legal-dialog.js", import.meta.url), "utf8");

test("o diálogo não usa o atributo de gatilho para guardar o documento mostrado", () => {
    assert.doesNotMatch(source, /dataset\.legalDocument\s*=/);
    assert.match(source, /dataset\.legalShown\s*=/);
});

test("o ouvinte global só reconhece gatilhos fora do próprio diálogo", () => {
    // Nenhum elemento do diálogo pode ter data-legal-document: o closest() do clique subiria até ele.
    assert.doesNotMatch(source, /setAttribute\(\s*["']data-legal-document["']/);
});
