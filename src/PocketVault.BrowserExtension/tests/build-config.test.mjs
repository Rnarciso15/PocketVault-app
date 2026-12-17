// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import { test } from "node:test";
import { createProductionManifest, loadBuildConfiguration, renderInlineIconOriginsModule, renderSavePromptOriginsModule } from "../build-config.js";
import { exactOriginPattern } from "../src/auth/server-origin.js";
import { readFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const baseManifest = JSON.parse(await readFile(path.join(root, "manifest.json"), "utf8"));

test("build-bound origin generates matching exact CSP and optional host permission", () => {
    const config = loadBuildConfiguration({ POCKETVAULT_SERVER_ORIGIN: "https://vault.example:8443", POCKETVAULT_PUBLIC_CLIENT_ID: "pocketvault-test" });
    const manifest = createProductionManifest(baseManifest, config.serverOrigin);
    const csp = manifest.content_security_policy.extension_pages;

    assert.match(csp, /connect-src 'self' https:\/\/vault\.example:8443(?:;|$)/);
    assert.deepEqual(manifest.optional_host_permissions, ["https://vault.example:8443/*"], "I5: dormente por omissao, so a origem exata do servidor");
    assert.equal("web_accessible_resources" in manifest, false);
    assert.deepEqual(manifest.permissions, ["storage", "identity", "offscreen", "activeTab", "scripting"]);
    assert.deepEqual(manifest.optional_permissions, ["clipboardWrite"]);
    assert.deepEqual(manifest.host_permissions ?? [], []);
    assert.doesNotMatch(csp, /unsafe-inline|(?<!wasm-)unsafe-eval|\*/);
});

test("default HTTPS port remains exact in the optional host permission pattern", () => {
    const config = loadBuildConfiguration({ POCKETVAULT_SERVER_ORIGIN: "https://vault.example", POCKETVAULT_PUBLIC_CLIENT_ID: "pocketvault-test" });
    const manifest = createProductionManifest(baseManifest, config.serverOrigin);
    assert.equal(config.serverOrigin, "https://vault.example");
    assert.equal(exactOriginPattern(config.serverOrigin), "https://vault.example:443/*");
    assert.deepEqual(manifest.optional_host_permissions, ["https://vault.example:443/*"]);
});

test("build configuration rejects missing values and origins that can widen network access", () => {
    const invalidOrigins = [
        "",
        "http://vault.example",
        "https://*.example",
        "https://vault.example/path",
        "https://vault.example/",
        "https://vault.example?query=1",
        "https://vault.example#fragment",
        "https://user:password@vault.example",
        "not-an-origin"
    ];
    assert.throws(() => loadBuildConfiguration({}), /INVALID_BUILD_CONFIGURATION/);
    assert.throws(() => loadBuildConfiguration({ POCKETVAULT_SERVER_ORIGIN: "https://vault.example" }), /INVALID_BUILD_CONFIGURATION/);
    for (const origin of invalidOrigins) {
        assert.throws(() => loadBuildConfiguration({ POCKETVAULT_SERVER_ORIGIN: origin, POCKETVAULT_PUBLIC_CLIENT_ID: "pocketvault-test" }), /INVALID_BUILD_CONFIGURATION/);
    }
    assert.throws(() => loadBuildConfiguration({ POCKETVAULT_SERVER_ORIGIN: "https://vault.example", POCKETVAULT_PUBLIC_CLIENT_ID: " " }), /INVALID_BUILD_CONFIGURATION/);
    assert.throws(() => loadBuildConfiguration({ POCKETVAULT_SERVER_ORIGIN: "https://vault.example", POCKETVAULT_PUBLIC_CLIENT_ID: "x".repeat(129) }), /INVALID_BUILD_CONFIGURATION/);
});

test("manifest gerado rejeita um molde com permissões de host ou recursos acessíveis alargados", () => {
    const config = loadBuildConfiguration({ POCKETVAULT_SERVER_ORIGIN: "https://vault.example", POCKETVAULT_PUBLIC_CLIENT_ID: "pocketvault-test" });
    for (const mutate of [
        manifest => { manifest.optional_host_permissions.push("http://*/*"); },
        manifest => { manifest.optional_host_permissions = ["<all_urls>"]; },
        manifest => { manifest.host_permissions = ["https://*/*"]; },
        manifest => { manifest.web_accessible_resources[0].resources.push("worker/index.js"); },
        manifest => { manifest.web_accessible_resources[0].matches = ["<all_urls>"]; },
        manifest => { manifest.permissions.push("tabs"); }
    ]) {
        const widened = structuredClone(baseManifest);
        mutate(widened);
        assert.throws(() => createProductionManifest(widened, config.serverOrigin), /INVALID_MANIFEST_TEMPLATE/);
    }
});

test("generated manifest preserves restrictive extension capabilities and has no broad host access", () => {
    const config = loadBuildConfiguration({ POCKETVAULT_SERVER_ORIGIN: "https://vault.example", POCKETVAULT_PUBLIC_CLIENT_ID: "pocketvault-test" });
    const manifest = createProductionManifest(baseManifest, config.serverOrigin);

    assert.equal(manifest.manifest_version, 3);
    assert.deepEqual(manifest.background, { service_worker: "worker/index.js", type: "module" });
    assert.deepEqual(manifest.permissions, ["storage", "identity", "offscreen", "activeTab", "scripting"]);
    assert.deepEqual(manifest.optional_permissions, ["clipboardWrite"]);
    assert.deepEqual(manifest.optional_host_permissions, ["https://vault.example:443/*"]);
    assert.equal("web_accessible_resources" in manifest, false);
    assert.equal("content_scripts" in manifest, false);
    assert.match(manifest.content_security_policy.extension_pages, /default-src 'self'/);
    assert.match(manifest.content_security_policy.extension_pages, /script-src 'self' 'wasm-unsafe-eval'/);
    assert.match(manifest.content_security_policy.extension_pages, /worker-src 'self'/);
    assert.match(manifest.content_security_policy.extension_pages, /object-src 'none'/);
    assert.match(manifest.content_security_policy.extension_pages, /base-uri 'none'/);
    assert.match(manifest.content_security_policy.extension_pages, /form-action 'none'/);
});

test("build rejects incomplete configuration and emits a deployment-bound manifest", async () => {
    const buildScript = path.join(root, "build.mjs");
    const distExistedBefore = existsSync(path.join(root, "dist/manifest.json"));
    for (const origin of ["", "http://vault.example", "https://*.example", "https://user:pass@vault.example", "https://vault.example/path", "https://vault.example?query=1", "https://vault.example#fragment"]) {
        const rejected = spawnSync(process.execPath, [buildScript], {
            cwd: root,
            encoding: "utf8",
            env: { ...process.env, POCKETVAULT_SERVER_ORIGIN: origin, POCKETVAULT_PUBLIC_CLIENT_ID: "synthetic-client" }
        });
        assert.notEqual(rejected.status, 0, `Build accepted invalid origin: ${origin || "<empty>"}`);
        assert.match(rejected.stderr, /INVALID_BUILD_CONFIGURATION/);
        assert.equal(existsSync(path.join(root, "dist/manifest.json")), distExistedBefore, "invalid configuration does not delete or create build output");
    }
    const missingClientId = spawnSync(process.execPath, [buildScript], {
        cwd: root,
        encoding: "utf8",
        env: { ...process.env, POCKETVAULT_SERVER_ORIGIN: "https://vault.example", POCKETVAULT_PUBLIC_CLIENT_ID: "" }
    });
    assert.notEqual(missingClientId.status, 0);
    assert.match(missingClientId.stderr, /INVALID_BUILD_CONFIGURATION/);

    const built = spawnSync(process.execPath, [buildScript], {
        cwd: root,
        encoding: "utf8",
        env: { ...process.env, POCKETVAULT_SERVER_ORIGIN: "https://vault.example:8443", POCKETVAULT_PUBLIC_CLIENT_ID: "synthetic-client" }
    });
    assert.equal(built.status, 0, built.stderr);
    const generatedManifest = JSON.parse(await readFile(path.join(root, "dist/manifest.json"), "utf8"));
    const generatedConfig = await readFile(path.join(root, "dist/auth/deployment-config.js"), "utf8");
    assert.ok(existsSync(path.join(root, "dist/assets/PocketVault-48.png")));
    assert.ok(existsSync(path.join(root, "dist/vendor/tldts.js")));
    assert.equal(await readFile(path.join(root, "dist/LICENSE"), "utf8"), await readFile(path.resolve(root, "../../LICENSE"), "utf8"));
    assert.equal(await readFile(path.join(root, "dist/vendor/tldts-LICENSE"), "utf8"), await readFile(path.join(root, "node_modules/tldts/LICENSE"), "utf8"));
    assert.ok(existsSync(path.join(root, "dist/popup/popup.css")));
    assert.ok(existsSync(path.join(root, "dist/popup/pv-tokens.css")));
    assert.ok(existsSync(path.join(root, "dist/popup/service-icons.css")));
    assert.ok(existsSync(path.join(root, "dist/service-icons/icons.svg")));
    const popup = await readFile(path.join(root, "dist/popup/index.js"), "utf8");
    const serviceIcons = await readFile(path.join(root, "dist/service-icons/service-icon.js"), "utf8");
    assert.match(popup, /from "\.\.\/service-icons\/service-icon\.js"/);
    assert.match(serviceIcons, /from "\.\/catalog\.js"/);
    assert.ok(existsSync(path.join(root, "dist/service-icons/catalog.js")));
    assert.ok(existsSync(path.join(root, "dist/protocol/validate-message.js")));
    assert.ok(existsSync(path.join(root, "dist/session/vault-state.js")));
    assert.match(generatedManifest.content_security_policy.extension_pages, /connect-src 'self' https:\/\/vault\.example:8443/);
    assert.deepEqual(generatedManifest.optional_host_permissions, ["https://vault.example:8443/*"]);
    assert.equal("web_accessible_resources" in generatedManifest, false, "I5: a barra so e recurso acessivel com a funcionalidade ligada");
    for (const name of ["bar.html", "bar.css", "bar.js", "bar-controller.js", "bar-model.js", "content.js", "form-detection.js", "site.js", "never-list.js", "save-prompt-service.js"]) {
        assert.ok(existsSync(path.join(root, "dist/save-prompt", name)), name);
    }
    const barScript = await readFile(path.join(root, "dist/save-prompt/bar.js"), "utf8");
    const siteScript = await readFile(path.join(root, "dist/save-prompt/site.js"), "utf8");
    assert.match(siteScript, /from "\.\.\/vendor\/tldts\.js"/);
    assert.match(siteScript, /from "\.\.\/service-icons\/service-icon\.js"/);
    assert.doesNotMatch(`${barScript}${siteScript}`, /branding\/|from "tldts"/);
    assert.deepEqual(generatedManifest.optional_permissions, ["clipboardWrite"]);
    assert.match(generatedConfig, /CONFIGURED_SERVER_ORIGIN = "https:\/\/vault\.example:8443"/);
    assert.match(generatedConfig, /PUBLIC_CLIENT_ID = "synthetic-client"/);
});

const baseConfig = { POCKETVAULT_SERVER_ORIGIN: "https://vault.example", POCKETVAULT_PUBLIC_CLIENT_ID: "pocketvault-test" };
const HTTPS = ["https://*/*"];
const LOOPBACK = ["http://localhost/*", "http://127.0.0.1/*"];

test("I5: o modo da funcionalidade «Guardar password?» e validado de forma estrita", () => {
    assert.equal(loadBuildConfiguration(baseConfig).savePrompt, "off");
    assert.equal(loadBuildConfiguration({ ...baseConfig, POCKETVAULT_SAVE_PROMPT: "" }).savePrompt, "off");
    for (const mode of ["off", "on", "test"]) assert.equal(loadBuildConfiguration({ ...baseConfig, POCKETVAULT_SAVE_PROMPT: mode, POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED: "false" }).savePrompt, mode);
    for (const mode of ["ON", "1", "true", "yes", " on", "all"]) assert.throws(() => loadBuildConfiguration({ ...baseConfig, POCKETVAULT_SAVE_PROMPT: mode, POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED: "false" }), /INVALID_BUILD_CONFIGURATION/, mode);
    assert.throws(() => createProductionManifest(baseManifest, "https://vault.example", "maybe"), /INVALID_BUILD_CONFIGURATION/);
});

test("I5: manifesto dormente (off) nao tem recurso acessivel nem permissoes de host largas; producao ligada (on) so HTTPS; ensaio (test) acrescenta o loopback", () => {
    const off = createProductionManifest(baseManifest, "https://vault.example", "off");
    assert.deepEqual(off.optional_host_permissions, ["https://vault.example:443/*"]);
    assert.equal("web_accessible_resources" in off, false);
    const on = createProductionManifest(baseManifest, "https://vault.example", "on");
    assert.deepEqual(on.optional_host_permissions, ["https://vault.example:443/*", ...HTTPS]);
    assert.deepEqual(on.web_accessible_resources, [{ resources: ["save-prompt/bar.html"], matches: HTTPS }]);
    const test = createProductionManifest(baseManifest, "https://vault.example", "test");
    assert.deepEqual(test.optional_host_permissions, ["https://vault.example:443/*", ...HTTPS, ...LOOPBACK]);
    assert.deepEqual(test.web_accessible_resources, [{ resources: ["save-prompt/bar.html"], matches: [...HTTPS, ...LOOPBACK] }]);
    for (const manifest of [off, on, test]) {
        assert.deepEqual(manifest.host_permissions ?? [], []);
        assert.equal("content_scripts" in manifest, false);
        assert.equal(manifest.externally_connectable, undefined);
    }
    assert.equal(createProductionManifest(baseManifest, "https://vault.example").optional_host_permissions.length, 1, "omissao = dormente");
});

test("I5: as origens do pedido geradas seguem o modo (producao sem loopback)", () => {
    const origins = mode => [...new Function(`${renderSavePromptOriginsModule(mode).replace("export const", "const")}; return SAVE_PROMPT_ORIGINS;`)()];
    assert.deepEqual(origins("off"), HTTPS);
    assert.deepEqual(origins("on"), HTTPS);
    assert.deepEqual(origins("test"), [...HTTPS, ...LOOPBACK]);
    assert.throws(() => renderSavePromptOriginsModule("x"), /INVALID_BUILD_CONFIGURATION/);
});

test("I5: o molde continua a ser validado nos tres modos", () => {
    for (const mode of ["off", "on", "test"]) {
        for (const mutate of [
            manifest => { manifest.optional_host_permissions.push("http://*/*"); },
            manifest => { manifest.web_accessible_resources[0].resources.push("worker/index.js"); },
            manifest => { delete manifest.web_accessible_resources; },
            manifest => { manifest.permissions.push("tabs"); }
        ]) {
            const widened = structuredClone(baseManifest);
            mutate(widened);
            assert.throws(() => createProductionManifest(widened, "https://vault.example", mode), /INVALID_MANIFEST_TEMPLATE/, mode);
        }
    }
});

test("I5: o build dormente nao expoe a barra e o build «on» exige aprovação explícita de segurança", async () => {
    const buildScript = path.join(root, "build.mjs");
    const worker = await readFile(path.join(root, "src/worker/index.js"), "utf8");
    assert.match(worker, /ENTRY_WRITES_CONFIGURED \? createEntryUpload/, "o build controla a porta de envio");
    const run = mode => spawnSync(process.execPath, [buildScript], { cwd: root, encoding: "utf8", env: { ...process.env, ...baseConfig, POCKETVAULT_SAVE_PROMPT: mode, POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED: "false" } });
    const on = run("on");
    assert.notEqual(on.status, 0);
    assert.match(on.stderr, /SAVE_PROMPT_ON_REQUIRES_SECURITY_REVIEW/);
    const test = run("test");
    assert.equal(test.status, 0, test.stderr);
    const manifest = JSON.parse(await readFile(path.join(root, "dist/manifest.json"), "utf8"));
    assert.deepEqual(manifest.web_accessible_resources[0].matches, [...HTTPS, ...LOOPBACK]);
    const origins = await readFile(path.join(root, "dist/save-prompt/origins.js"), "utf8");
    assert.match(origins, /http:\/\/127\.0\.0\.1\/\*/);
    const off = run("off");
    assert.equal(off.status, 0, off.stderr);
    const dormant = JSON.parse(await readFile(path.join(root, "dist/manifest.json"), "utf8"));
    assert.equal("web_accessible_resources" in dormant, false);
    assert.doesNotMatch(await readFile(path.join(root, "dist/save-prompt/origins.js"), "utf8"), /127\.0\.0\.1|localhost/, "producao sem loopback");
});

test("ADR-0107: o modo do ícone nos campos de login é validado de forma estrita e desligado por omissão", () => {
    assert.equal(loadBuildConfiguration(baseConfig).inlineIcon, "off");
    assert.equal(loadBuildConfiguration({ ...baseConfig, POCKETVAULT_INLINE_ICON: "" }).inlineIcon, "off");
    for (const mode of ["off", "on", "test"]) assert.equal(loadBuildConfiguration({ ...baseConfig, POCKETVAULT_INLINE_ICON: mode }).inlineIcon, mode);
    for (const mode of ["ON", "1", "true", "yes", " on", "all", "*"]) assert.throws(() => loadBuildConfiguration({ ...baseConfig, POCKETVAULT_INLINE_ICON: mode }), /INVALID_BUILD_CONFIGURATION/, mode);
    assert.throws(() => createProductionManifest(baseManifest, "https://vault.example", "off", "maybe"), /INVALID_BUILD_CONFIGURATION/);
});

test("ADR-0107: o manifesto do ícone expõe só o menu e só HTTPS (ensaio acrescenta o loopback); «Guardar password?» continua desligado", () => {
    const off = createProductionManifest(baseManifest, "https://vault.example", "off", "off");
    assert.equal("web_accessible_resources" in off, false);
    assert.deepEqual(off.optional_host_permissions, ["https://vault.example:443/*"]);
    const on = createProductionManifest(baseManifest, "https://vault.example", "off", "on");
    assert.deepEqual(on.web_accessible_resources, [{ resources: ["inline/menu.html"], matches: HTTPS }]);
    assert.deepEqual(on.optional_host_permissions, ["https://vault.example:443/*", ...HTTPS]);
    const test = createProductionManifest(baseManifest, "https://vault.example", "off", "test");
    assert.deepEqual(test.web_accessible_resources, [{ resources: ["inline/menu.html"], matches: [...HTTPS, ...LOOPBACK] }]);
    assert.deepEqual(test.optional_host_permissions, ["https://vault.example:443/*", ...HTTPS, ...LOOPBACK]);
    for (const manifest of [off, on, test]) {
        assert.deepEqual(manifest.host_permissions ?? [], []);
        assert.deepEqual(manifest.permissions, ["storage", "identity", "offscreen", "activeTab", "scripting"]);
        assert.deepEqual(manifest.optional_permissions, ["clipboardWrite"]);
        assert.equal("content_scripts" in manifest, false);
        assert.equal(manifest.externally_connectable, undefined);
        assert.doesNotMatch(JSON.stringify(manifest.web_accessible_resources ?? []), /<all_urls>|\*:\/\/|save-prompt|popup|worker/);
    }
});

test("ADR-0107: com as duas funcionalidades cada recurso acessível fica com os hosts da sua funcionalidade e os hosts não duplicam", () => {
    const both = createProductionManifest(baseManifest, "https://vault.example", "on", "on");
    assert.deepEqual(both.web_accessible_resources, [{ resources: ["save-prompt/bar.html"], matches: HTTPS }, { resources: ["inline/menu.html"], matches: HTTPS }]);
    assert.deepEqual(both.optional_host_permissions, ["https://vault.example:443/*", ...HTTPS]);
    const mixed = createProductionManifest(baseManifest, "https://vault.example", "on", "test");
    assert.deepEqual(mixed.web_accessible_resources[0].matches, HTTPS, "a barra não ganha o loopback do ensaio do ícone");
    assert.deepEqual(mixed.optional_host_permissions, ["https://vault.example:443/*", ...HTTPS, ...LOOPBACK]);
});

test("ADR-0107: o molde continua a ser validado nos modos do ícone", () => {
    for (const mode of ["off", "on", "test"]) {
        for (const mutate of [
            manifest => { manifest.optional_host_permissions.push("http://*/*"); },
            manifest => { manifest.web_accessible_resources[0].resources.push("worker/index.js"); },
            manifest => { manifest.web_accessible_resources[0].resources = ["save-prompt/bar.html"]; },
            manifest => { manifest.web_accessible_resources[0].resources.push("popup/index.html"); },
            manifest => { manifest.web_accessible_resources[0].matches = ["<all_urls>"]; },
            manifest => { manifest.host_permissions = ["https://*/*"]; },
            manifest => { manifest.content_scripts = [{ matches: ["https://*/*"], js: ["inline/content.js"] }]; }
        ]) {
            const widened = structuredClone(baseManifest);
            mutate(widened);
            assert.throws(() => createProductionManifest(widened, "https://vault.example", "off", mode), /INVALID_MANIFEST_TEMPLATE/, mode);
        }
    }
});

test("ADR-0107: as origens do ícone geradas seguem o modo (dormente vazio, produção só HTTPS)", () => {
    const origins = mode => [...new Function(`${renderInlineIconOriginsModule(mode).replace("export const", "const")}; return INLINE_ICON_ORIGINS;`)()];
    assert.deepEqual(origins("off"), []);
    assert.deepEqual(origins("on"), HTTPS);
    assert.deepEqual(origins("test"), [...HTTPS, ...LOOPBACK]);
    assert.throws(() => renderInlineIconOriginsModule("x"), /INVALID_BUILD_CONFIGURATION/);
});

test("ADR-0107: o build copia o menu e o content script, não liga a escrita e o modo «on» do ícone não exige a revisão da escrita", async () => {
    const buildScript = path.join(root, "build.mjs");
    const run = mode => spawnSync(process.execPath, [buildScript], { cwd: root, encoding: "utf8", env: { ...process.env, ...baseConfig, POCKETVAULT_INLINE_ICON: mode, POCKETVAULT_SAVE_PROMPT: "off", POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED: "false" } });
    const on = run("on");
    assert.equal(on.status, 0, on.stderr);
    const manifest = JSON.parse(await readFile(path.join(root, "dist/manifest.json"), "utf8"));
    assert.deepEqual(manifest.web_accessible_resources, [{ resources: ["inline/menu.html"], matches: HTTPS }]);
    for (const name of ["menu.html", "menu.css", "menu.js", "menu-controller.js", "menu-model.js", "content.js", "field-detection.js", "origins.js"]) {
        assert.ok(existsSync(path.join(root, "dist/inline", name)), name);
    }
    assert.match(await readFile(path.join(root, "dist/inline/origins.js"), "utf8"), /Object\.freeze\(\["https:\/\/\*\/\*"\]\)/);
    assert.match(await readFile(path.join(root, "dist/auth/deployment-config.js"), "utf8"), /ENTRY_WRITES_CONFIGURED = false/, "a escrita no cofre fica desligada");
    const off = run("off");
    assert.equal(off.status, 0, off.stderr);
    assert.equal("web_accessible_resources" in JSON.parse(await readFile(path.join(root, "dist/manifest.json"), "utf8")), false);
    assert.match(await readFile(path.join(root, "dist/inline/origins.js"), "utf8"), /Object\.freeze\(\[\]\)/);
    const invalid = run("maybe");
    assert.notEqual(invalid.status, 0);
    assert.match(invalid.stderr, /INVALID_BUILD_CONFIGURATION/);
});
