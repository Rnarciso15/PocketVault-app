// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { existsSync } from "node:fs";
import { readdir, readFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { spawnSync } from "node:child_process";
import { validateImports } from "./browser-core-import-guard.mjs";

const root = fileURLToPath(new URL("../../src/PocketVault.BrowserCore/", import.meta.url));

// Prova de que o guard recusa cada classe de dependência proibida.
for (const specifier of ["./dom.js", "chrome", "./extension/api.js", "./popup.js", "./content-script.js",
    "./ui/view.js", "./origin-matching.js", "./http.js", "./cookies.js", "../PocketVault.Web/Client/security/vault-page.js"]) {
    assert.throws(() => validateImports(`import x from '${specifier}';`, path.join(root, "src/test.js"), root));
}
assert.throws(() => validateImports("import(moduleName)", path.join(root, "src/test.js"), root));
// Sintaxe compacta e expressões não podem contornar a validação do destino do import.
const acceptedForbiddenImports = [];
for (const source of ['import{x}from "./http.js"', 'export{x}from "./cookies.js"', 'import("./http.js" + suffix)']) {
    try {
        validateImports(source, path.join(root, "src/test.js"), root);
        acceptedForbiddenImports.push(source);
    } catch (error) {
        assert.ok(error instanceof assert.AssertionError);
    }
}
assert.deepEqual(acceptedForbiddenImports, [], "Forbidden import syntax must not bypass the boundary");
// As fixtures são JS válido: comentários separam tokens e texto não executável não é um import.
const lexicalFixtures = [
    { source: 'import{x}from/*gap*/"./http.js"', allowed: false },
    { source: 'import/*gap*/("./http.js" + suffix)', allowed: false },
    { source: '// import{x}from "./http.js"', allowed: true },
    { source: 'import("./records/test.js")\n// from "./http.js"', allowed: true },
    { source: 'const sample = \'import{x}from "./http.js"\';', allowed: true },
    { source: 'import/*gap*/(/*gap*/"./records/test.js"/*gap*/)', allowed: true },
    { source: 'import{x}from/*gap*/"./records/test.js"', allowed: true },
    { source: 'export{x}from/*gap*/"./cookies.js"', allowed: false },
    { source: 'import/*gap*/("./records/test.js" + suffix)', allowed: false },
    { source: 'import/*gap*/(moduleName)', allowed: false },
    { source: 'import/*gap*/(`./records/test.js`)', allowed: false },
    { source: '/* import{x}from "./http.js" */', allowed: true },
    { source: 'const sample = `import{x}from "./http.js"`;', allowed: true },
    { source: 'const sample = `${import/*gap*/("./http.js")}`;', allowed: false },
    { source: 'const sample = `${import/*gap*/("./records/test.js")}`;', allowed: true },
    { source: String.raw`import "./\x68ttp.js";`, allowed: false },
    { source: String.raw`import "./\u0063ookies.js";`, allowed: false },
    { source: String.raw`import "./records/\u0074est.js";`, allowed: true },
    { source: 'import "./../../PocketVault.Web/view.js";', allowed: false },
    { source: String.raw`const sample = /import\{x\}from ".\/http.js"/;`, allowed: true },
    { source: '// comment\rimport("./http.js")', allowed: false },
    { source: '// comment\u2028import("./http.js")', allowed: false },
    { source: '// comment\u2029import("./http.js")', allowed: false },
    { source: String.raw`const sample = () => /import(".\/http.js")/;`, allowed: true }
];
const incorrectLexicalFixtures = [];
for (const { source, allowed } of lexicalFixtures) {
    const syntax = spawnSync(process.execPath, ["--input-type=module", "--check"], { input: source, encoding: "utf8" });
    assert.equal(syntax.status, 0, `Fixture must be valid JavaScript: ${syntax.stderr}`);
    let accepted = true;
    try { validateImports(source, path.join(root, "src/test.js"), root); }
    catch (error) {
        assert.ok(error instanceof assert.AssertionError);
        accepted = false;
    }
    if (accepted !== allowed) { incorrectLexicalFixtures.push({ source, allowed, accepted }); }
}
assert.deepEqual(incorrectLexicalFixtures, [], "Comments and string decoys must not change import validation");
for (const source of ['import "./records/test.js";', 'export * from "./records/test.js";', 'import( "./records/test.js" )',
    'import{x}from "./records/test.js"', 'export{x}from "./records/test.js"']) {
    assert.doesNotThrow(() => validateImports(source, path.join(root, "src/test.js"), root));
}

assert.ok(existsSync(path.join(root, "package.json")), "Canonical BrowserCore package must exist");
const packageJson = JSON.parse(await readFile(path.join(root, "package.json"), "utf8"));
assert.equal(packageJson.type, "module");
assert.equal(Object.keys(packageJson.dependencies ?? {}).length, 0, "BrowserCore must not acquire platform dependencies");

async function scan(directory) {
    let count = 0;
    for (const entry of await readdir(directory, { withFileTypes: true })) {
        const file = path.join(directory, entry.name);
        if (entry.isDirectory()) { count += await scan(file); }
        else if (entry.name.endsWith(".js")) {
            const source = await readFile(file, "utf8");
            validateImports(source, file, root);
            assert.doesNotMatch(source, /\b(?:fetch|XMLHttpRequest|WebSocket|localStorage|sessionStorage|indexedDB|chrome|navigator|location|window)\s*[.(]/,
                `BrowserCore platform API: ${path.relative(root, file)}`);
            assert.doesNotMatch(source, /\b(?:globalThis\.(?:window|document)|typeof\s+window|document\?*\.(?:addEventListener|removeEventListener|visibilityState|cookie|getElementById|querySelector|createElement))\b/,
                "BrowserCore must not read ambient DOM lifecycle");
            count += 1;
        }
    }
    return count;
}
assert.ok(await scan(path.join(root, "src")) > 0, "BrowserCore must contain canonical modules");
console.log("BrowserCore package boundary tests passed.");
