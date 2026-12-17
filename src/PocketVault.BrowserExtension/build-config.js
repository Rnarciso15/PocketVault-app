// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { exactOriginPattern, normalizeServerOrigin } from "./src/auth/server-origin.js";

// Hosts do molde (HTTPS e loopback de ensaio). Cada modo do build expõe só o subconjunto necessário.
const SAVE_PROMPT_HOST_PATTERNS = ["https://*/*", "http://localhost/*", "http://127.0.0.1/*"];
const HTTPS_HOST_PATTERNS = ["https://*/*"];
// off = dormente (sem recurso acessível nem permissões de host largas); on = produção com escrita
// (só HTTPS); test = ensaio em browser real (acrescenta o loopback). Qualquer outro valor é recusado.
const SAVE_PROMPT_MODES = Object.freeze(["off", "on", "test"]);

function requireSavePromptMode(mode) {
    if (!SAVE_PROMPT_MODES.includes(mode)) throw new Error("INVALID_BUILD_CONFIGURATION");
    return mode;
}
function savePromptHostPatterns(mode) {
    return requireSavePromptMode(mode) === "test" ? SAVE_PROMPT_HOST_PATTERNS : HTTPS_HOST_PATTERNS;
}

// Ícone nos campos de login (ADR-0107): off = sem recurso acessível nem permissão de host (build dormente);
// on = produção (só HTTPS); test = ensaio em browser real (acrescenta o loopback). Qualquer outro valor é recusado.
const INLINE_ICON_MODES = Object.freeze(["off", "on", "test"]);
const SAVE_PROMPT_RESOURCE = "save-prompt/bar.html";
const INLINE_MENU_RESOURCE = "inline/menu.html";

function requireInlineIconMode(mode) {
    if (!INLINE_ICON_MODES.includes(mode)) throw new Error("INVALID_BUILD_CONFIGURATION");
    return mode;
}
function inlineIconHostPatterns(mode) {
    requireInlineIconMode(mode);
    if (mode === "off") return [];
    return mode === "test" ? SAVE_PROMPT_HOST_PATTERNS : HTTPS_HOST_PATTERNS;
}

export function loadBuildConfiguration(environment) {
    try {
        const serverOrigin = normalizeServerOrigin(environment?.POCKETVAULT_SERVER_ORIGIN);
        const publicClientId = environment?.POCKETVAULT_PUBLIC_CLIENT_ID;
        if (typeof publicClientId !== "string" || publicClientId.length < 1 || publicClientId.length > 128 || publicClientId !== publicClientId.trim() || /[\u0000-\u0020\u007f]/.test(publicClientId)) {
            throw new TypeError();
        }
        const requested = environment?.POCKETVAULT_SAVE_PROMPT;
        const savePrompt = requireSavePromptMode(requested === undefined || requested === "" ? "off" : requested);
        const requestedIcon = environment?.POCKETVAULT_INLINE_ICON;
        const inlineIcon = requireInlineIconMode(requestedIcon === undefined || requestedIcon === "" ? "off" : requestedIcon);
        return Object.freeze({ serverOrigin, publicClientId, savePrompt, inlineIcon });
    } catch {
        throw new Error("INVALID_BUILD_CONFIGURATION");
    }
}

export function createProductionManifest(sourceManifest, serverOrigin, savePrompt = "off", inlineIcon = "off") {
    requireSavePromptMode(savePrompt);
    requireInlineIconMode(inlineIcon);
    const normalizedOrigin = normalizeServerOrigin(serverOrigin);
    const manifest = structuredClone(sourceManifest);
    const extensionCsp = manifest.content_security_policy?.extension_pages;
    if (typeof extensionCsp !== "string" || !extensionCsp) throw new Error("INVALID_MANIFEST_TEMPLATE");

    const directives = extensionCsp.split(";").map((value) => value.trim()).filter(Boolean);
    const expectedDirectives = [
        "default-src 'self'",
        "script-src 'self' 'wasm-unsafe-eval'",
        "worker-src 'self'",
        "connect-src 'self'",
        "object-src 'none'",
        "base-uri 'none'",
        "form-action 'none'"
    ];
    if (JSON.stringify(directives) !== JSON.stringify(expectedDirectives)) throw new Error("INVALID_MANIFEST_TEMPLATE");
    if (manifest.manifest_version !== 3 || JSON.stringify(manifest.permissions) !== JSON.stringify(["storage", "identity", "offscreen", "activeTab", "scripting"]) || JSON.stringify(manifest.optional_permissions) !== JSON.stringify(["clipboardWrite"]) || manifest.host_permissions?.length || JSON.stringify(manifest.optional_host_permissions) !== JSON.stringify(SAVE_PROMPT_HOST_PATTERNS) || JSON.stringify(manifest.web_accessible_resources) !== JSON.stringify([{ resources: [SAVE_PROMPT_RESOURCE, INLINE_MENU_RESOURCE], matches: SAVE_PROMPT_HOST_PATTERNS }]) || "content_scripts" in manifest) {
        throw new Error("INVALID_MANIFEST_TEMPLATE");
    }
    const connectIndex = directives.findIndex((directive) => directive.startsWith("connect-src "));
    directives[connectIndex] = `connect-src 'self' ${normalizedOrigin}`;
    manifest.content_security_policy.extension_pages = directives.join("; ");
    // Cada recurso acessível só é exposto com a sua funcionalidade ligada, e só aos hosts dessa funcionalidade.
    const resources = [];
    if (savePrompt !== "off") resources.push({ resources: [SAVE_PROMPT_RESOURCE], matches: [...savePromptHostPatterns(savePrompt)] });
    if (inlineIcon !== "off") resources.push({ resources: [INLINE_MENU_RESOURCE], matches: [...inlineIconHostPatterns(inlineIcon)] });
    const patterns = [...new Set([...(savePrompt !== "off" ? savePromptHostPatterns(savePrompt) : []), ...inlineIconHostPatterns(inlineIcon)])];
    if (resources.length) manifest.web_accessible_resources = resources; else delete manifest.web_accessible_resources;
    manifest.optional_host_permissions = [exactOriginPattern(normalizedOrigin), ...patterns];
    return manifest;
}

export function renderSavePromptOriginsModule(savePrompt) {
    return `export const SAVE_PROMPT_ORIGINS = Object.freeze(${JSON.stringify(savePromptHostPatterns(savePrompt))});
`;
}

// Em build dormente (off) a lista fica vazia: o popup mostra a opção como indisponível e nunca pede permissões.
export function renderInlineIconOriginsModule(inlineIcon) {
    return `export const INLINE_ICON_ORIGINS = Object.freeze(${JSON.stringify(inlineIconHostPatterns(inlineIcon))});
`;
}

export function renderDeploymentConfigModule(configuration) {
    const normalizedOrigin = normalizeServerOrigin(configuration?.serverOrigin);
    const publicClientId = configuration?.publicClientId;
    if (typeof publicClientId !== "string" || publicClientId.length < 1 || publicClientId.length > 128 || publicClientId !== publicClientId.trim() || /[\u0000-\u0020\u007f]/.test(publicClientId)) {
        throw new Error("INVALID_BUILD_CONFIGURATION");
    }
    return `export const CONFIGURED_SERVER_ORIGIN = ${JSON.stringify(normalizedOrigin)};\nexport const PUBLIC_CLIENT_ID = ${JSON.stringify(publicClientId)};\nexport const ENTRY_WRITES_CONFIGURED = ${configuration.savePrompt === "on"};\n`;
}
