// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { cp, mkdir, readFile, readdir, rm, stat, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createProductionManifest, loadBuildConfiguration, renderDeploymentConfigModule, renderInlineIconOriginsModule, renderSavePromptOriginsModule } from "./build-config.js";

const projectRoot = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(projectRoot, "../..");
const outputRoot = path.resolve(projectRoot, "dist");
const browserCoreRoot = path.join(repositoryRoot, "src/PocketVault.BrowserCore/src");
const wasmRoot = path.join(repositoryRoot, "src/PocketVault.Web/wwwroot/security/argon2id/dist");

function requireInsideProject(candidate) {
    const relative = path.relative(projectRoot, candidate);
    if (relative === ".." || relative.startsWith(`..${path.sep}`) || path.isAbsolute(relative)) {
        throw new Error("O destino de build tem de ficar dentro do projeto da extensão.");
    }
}

async function assertRegularFile(filePath) {
    const details = await stat(filePath);
    if (!details.isFile()) {
        throw new Error("A origem de build tem de ser um ficheiro local versionado.");
    }
}

async function copyJavaScriptModules(sourceRoot, destinationRoot) {
    for (const entry of await readdir(sourceRoot, { withFileTypes: true })) {
        const source = path.join(sourceRoot, entry.name);
        const destination = path.join(destinationRoot, entry.name);
        if (entry.isDirectory()) {
            await mkdir(destination, { recursive: true });
            await copyJavaScriptModules(source, destination);
        } else if (entry.isFile() && entry.name.endsWith(".js")) {
            await assertRegularFile(source);
            await cp(source, destination);
        }
    }
}

requireInsideProject(outputRoot);
const configuration = loadBuildConfiguration(process.env);
const manifestTemplate = JSON.parse(await readFile(path.join(projectRoot, "manifest.json"), "utf8"));
const productionManifest = createProductionManifest(manifestTemplate, configuration.serverOrigin, configuration.savePrompt, configuration.inlineIcon);
// Pacote para a Chrome Web Store: a loja atribui o identificador e o `key` do desenvolvimento local não deve seguir no ZIP.
// O build normal (instalação manual) mantém o `key`, que fixa o identificador conhecido pelo servidor.
if (process.env.POCKETVAULT_STORE_BUILD === "true") delete productionManifest.key;
const savePromptOrigins = renderSavePromptOriginsModule(configuration.savePrompt);
// A produção só expõe a barra quando existe porta de envio ao servidor; `test` é só para o ensaio em browser.
if (configuration.savePrompt === "on" && process.env.POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED !== "true") {
    throw new Error("SAVE_PROMPT_ON_REQUIRES_SECURITY_REVIEW");
}
const deploymentConfig = renderDeploymentConfigModule(configuration);
await rm(outputRoot, { recursive: true, force: true });
await mkdir(outputRoot, { recursive: true });
await cp(path.join(repositoryRoot, "LICENSE"), path.join(outputRoot, "LICENSE"));

await writeFile(path.join(outputRoot, "manifest.json"), `${JSON.stringify(productionManifest, null, 2)}\n`);
await cp(path.join(projectRoot, "src/popup"), path.join(outputRoot, "popup"), { recursive: true });
// i18n nativo do browser: textos em _locales/ (pt_PT por omissão, en) e o módulo t()/localizeDocument.
await cp(path.join(projectRoot, "_locales"), path.join(outputRoot, "_locales"), { recursive: true });
await cp(path.join(projectRoot, "src/i18n"), path.join(outputRoot, "i18n"), { recursive: true });
await assertRegularFile(path.join(repositoryRoot, "design-system/generated/extension-tokens.css"));
await cp(path.join(repositoryRoot, "design-system/generated/extension-tokens.css"), path.join(outputRoot, "popup/pv-tokens.css"));
await cp(path.join(repositoryRoot, "design-system/generated/service-icons.css"), path.join(outputRoot, "popup/service-icons.css"));
await mkdir(path.join(outputRoot, "service-icons"), { recursive: true });
await cp(path.join(repositoryRoot, "design-system/generated/service-icons.svg"), path.join(outputRoot, "service-icons/icons.svg"));
await cp(path.join(repositoryRoot, "branding/services/NOTICE.txt"), path.join(outputRoot, "service-icons/NOTICE.txt"));
const serviceIconModule = await readFile(path.join(repositoryRoot, "branding/services/service-icon.js"), "utf8");
await writeFile(path.join(outputRoot, "service-icons/service-icon.js"), serviceIconModule.replace('"../../design-system/generated/service-brands.js"', '"./catalog.js"'));
await cp(path.join(repositoryRoot, "design-system/generated/service-brands.js"), path.join(outputRoot, "service-icons/catalog.js"));
const popupModulePath = path.join(outputRoot, "popup/index.js");
await writeFile(popupModulePath, (await readFile(popupModulePath, "utf8")).replace('"../../../../branding/services/service-icon.js"', '"../service-icons/service-icon.js"'));
await cp(path.join(projectRoot, "src/worker"), path.join(outputRoot, "worker"), { recursive: true });
await cp(path.join(projectRoot, "src/autofill"), path.join(outputRoot, "autofill"), { recursive: true });
await mkdir(path.join(outputRoot, "vendor"), { recursive: true });
await cp(path.join(projectRoot, "node_modules/tldts/dist/index.esm.min.js"), path.join(outputRoot, "vendor/tldts.js"));
await cp(path.join(projectRoot, "node_modules/tldts/LICENSE"), path.join(outputRoot, "vendor/tldts-LICENSE"));
const siteMatchPath = path.join(outputRoot, "autofill/site-match.js");
const siteMatch = await readFile(siteMatchPath, "utf8");
await writeFile(siteMatchPath, siteMatch.replace('from "tldts"', 'from "../vendor/tldts.js"'));
await cp(path.join(projectRoot, "src/save-prompt"), path.join(outputRoot, "save-prompt"), { recursive: true });
await writeFile(path.join(outputRoot, "save-prompt/origins.js"), savePromptOrigins);
const iconSource = '"../../../../branding/services/service-icon.js"';
for (const [moduleName, replacements] of Object.entries({
    "site.js": [['from "tldts"', 'from "../vendor/tldts.js"'], [iconSource, '"../service-icons/service-icon.js"']]
})) {
    const modulePath = path.join(outputRoot, "save-prompt", moduleName);
    let source = await readFile(modulePath, "utf8");
    for (const [from, to] of replacements) {
        if (!source.includes(from)) throw new Error("Import esperado em falta no pedido de guardar.");
        source = source.replace(from, to);
    }
    await writeFile(modulePath, source);
}
// Ícone nos campos de login (ADR-0107): o menu (iframe) e o content script vivem em inline/; origins.js segue o modo do build.
await cp(path.join(projectRoot, "src/inline"), path.join(outputRoot, "inline"), { recursive: true });
await writeFile(path.join(outputRoot, "inline/origins.js"), renderInlineIconOriginsModule(configuration.inlineIcon));
await cp(path.join(projectRoot, "src/protocol"), path.join(outputRoot, "protocol"), { recursive: true });
await cp(path.join(projectRoot, "src/session"), path.join(outputRoot, "session"), { recursive: true });
await cp(path.join(projectRoot, "src/mode"), path.join(outputRoot, "mode"), { recursive: true });
await cp(path.join(projectRoot, "src/offscreen"), path.join(outputRoot, "offscreen"), { recursive: true });
for (const moduleName of ["vault-session.js", "argon2id-worker.js"]) {
    const modulePath = path.join(outputRoot, "offscreen", moduleName);
    const source = await readFile(modulePath, "utf8");
    await writeFile(modulePath, source.replaceAll("../../../PocketVault.BrowserCore/src/", "../browser-core/src/"));
}
await cp(path.join(projectRoot, "src/auth"), path.join(outputRoot, "auth"), { recursive: true });
await writeFile(path.join(outputRoot, "auth/deployment-config.js"), deploymentConfig);
await copyJavaScriptModules(browserCoreRoot, path.join(outputRoot, "browser-core/src"));
await mkdir(path.join(outputRoot, "assets/argon2id"), { recursive: true });
await cp(path.join(repositoryRoot, "src/PocketVault.App/Assets/PocketVault-48.png"), path.join(outputRoot, "assets/PocketVault-48.png"));
await cp(path.join(projectRoot, "assets/icons"), path.join(outputRoot, "assets/icons"), { recursive: true });
await cp(path.join(wasmRoot, "simd.wasm"), path.join(outputRoot, "assets/argon2id/simd.wasm"));
await cp(path.join(wasmRoot, "no-simd.wasm"), path.join(outputRoot, "assets/argon2id/no-simd.wasm"));
await cp(path.join(browserCoreRoot, "kdf/argon2id/NOTICE.md"), path.join(outputRoot, "ARGON2ID-NOTICE.md"));
await cp(path.join(browserCoreRoot, "kdf/argon2id/LICENSE"), path.join(outputRoot, "ARGON2ID-LICENSE"));

if (productionManifest.background.type !== "module" || productionManifest.background.service_worker !== "worker/index.js") {
    throw new Error("O Manifest não aponta para o worker ESM local esperado.");
}

console.log("Pacote MV3 de produção criado em dist/.");
