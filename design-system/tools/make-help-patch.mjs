// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera o patch portátil para a worktree proprietária do Help Center (docs-releases-governance).
//   node design-system/tools/make-help-patch.mjs <pasta-com-as-fontes-da-governação>   (cópia de docs/help-portal sem node_modules/.generated-*)
// Prepara .handoff-tmp/{a,b}; depois: git diff --no-index -- .handoff-tmp/a .handoff-tmp/b  e normalizar os prefixos (ver docs/handoff/README.md).
import { cpSync, mkdirSync, rmSync } from "node:fs";
import { join } from "node:path";
import { ROOT } from "./lib/tokens.mjs";

const governance = process.argv[2];
if (!governance) throw new Error("indica a pasta com as fontes da governação");
const repo = join(ROOT, "..");
const tmp = join(repo, ".handoff-tmp");
rmSync(tmp, { recursive: true, force: true });
for (const file of ["site/src/styles.css", "site/scripts/build.mjs", "site/tests/build.test.mjs"]) {
    for (const [side, base] of [["a", governance], ["b", join(repo, "docs/help-portal")]]) {
        const dest = join(tmp, side, "docs/help-portal", file);
        mkdirSync(join(dest, ".."), { recursive: true });
        cpSync(join(base, file), dest);
    }
}
console.log("preparado em .handoff-tmp");
