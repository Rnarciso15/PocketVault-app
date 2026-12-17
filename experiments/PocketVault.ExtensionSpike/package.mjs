// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { cp, mkdir, readFile, rm, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.dirname(fileURLToPath(import.meta.url));
const withoutWasmCsp = process.argv.includes("--without-wasm-unsafe-eval");
const outputName = withoutWasmCsp ? "dist-no-wasm-csp" : "dist";
const output = path.resolve(root, outputName);
const relativeOutput = path.relative(root, output);
if (!relativeOutput || relativeOutput.startsWith("..") || path.isAbsolute(relativeOutput)) {
    throw new Error("Refusing to package outside the spike directory.");
}

await rm(output, { recursive: true, force: true });
await mkdir(output, { recursive: true });
const sourceRoot = path.join(root, "src");
for (const item of ["popup.html", "popup.js", "fixture.js", "service-worker.js", "offscreen.html", "offscreen.js", "workers"]) {
    await cp(path.join(sourceRoot, item), path.join(output, item), { recursive: true });
}

const manifest = JSON.parse(await readFile(path.join(sourceRoot, "manifest.json"), "utf8"));
if (withoutWasmCsp) {
    manifest.content_security_policy.extension_pages = manifest.content_security_policy.extension_pages
        .replace(" 'wasm-unsafe-eval'", "");
}
await writeFile(path.join(output, "manifest.json"), `${JSON.stringify(manifest, null, 2)}\n`, "utf8");

const coreSource = path.resolve(root, "../../src/PocketVault.BrowserCore/src");
await cp(coreSource, path.join(output, "browser-core/src"), { recursive: true });
const wasmSource = path.resolve(root, "../../src/PocketVault.Web/wwwroot/security/argon2id/dist");
await cp(wasmSource, path.join(output, "assets/argon2id"), { recursive: true });
await cp(path.join(coreSource, "kdf/argon2id/NOTICE.md"), path.join(output, "ARGON2ID-NOTICE.md"));

console.log(`Packaged synthetic MV3 spike in ${outputName}${withoutWasmCsp ? " without wasm-unsafe-eval" : ""}.`);
