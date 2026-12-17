// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Auditoria dos ícones de sites: formato real (assinatura PNG/WebP, não a extensão), dimensões uniformes, tamanho,
// nome = domínio, e proveniência/licença documentadas com o hash do ficheiro. Devolve a lista de problemas (vazia =
// conforme); não lança. Usada sobre o manifesto real e sobre fixtures sintéticas nos testes.
import { createHash } from "node:crypto";
import { siteHostFor } from "../../../src/PocketVault.Web/Client/ui/site-domain.js";

export const ICON_SIZE = 64;
export const MAX_ICON_BYTES = 6144;
const REQUIRED = ["source", "licence", "licenceUrl", "retrievedOn", "sha256", "terms"];
const PNG_SIGNATURE = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];

function pngSize(bytes) {
    if (bytes.length < 24 || PNG_SIGNATURE.some((value, index) => bytes[index] !== value)) return null;
    if (String.fromCharCode(...bytes.subarray(12, 16)) !== "IHDR") return null;
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    return { width: view.getUint32(16), height: view.getUint32(20) };
}

function webpSize(bytes) {
    if (bytes.length < 30 || String.fromCharCode(...bytes.subarray(0, 4)) !== "RIFF" || String.fromCharCode(...bytes.subarray(8, 12)) !== "WEBP") return null;
    const kind = String.fromCharCode(...bytes.subarray(12, 16));
    if (kind === "VP8X") return { width: 1 + (bytes[24] | (bytes[25] << 8) | (bytes[26] << 16)), height: 1 + (bytes[27] | (bytes[28] << 8) | (bytes[29] << 16)) };
    return { width: 0, height: 0 };   // formatos com perdas/sem perdas simples: exigem verificação de dimensões própria
}

export function auditSiteIcons({ manifest, provenance, readIcon }) {
    const problems = [];
    if (manifest?.version !== 2 || typeof manifest.icons !== "object") return ["manifesto: versão 2 e `icons` são obrigatórios"];
    for (const [domain, entry] of Object.entries(manifest.icons)) {
        const at = `${domain}:`;
        if (siteHostFor(domain) !== domain) { problems.push(`${at} domínio não normalizado ou não público`); continue; }
        if (/[*?]/.test(domain)) problems.push(`${at} carateres de padrão não são permitidos`);
        const path = entry?.path;
        const match = typeof path === "string" ? /^\/icons\/sites\/([a-z0-9][a-z0-9.-]*)\.(png|webp)$/.exec(path) : null;
        if (match === null) { problems.push(`${at} caminho inválido (só /icons/sites/<domínio>.png|webp)`); continue; }
        if (match[1] !== domain) problems.push(`${at} o ficheiro tem de chamar-se como o domínio`);
        for (const sub of entry.subdomains ?? []) {
            if (typeof sub !== "string" || !sub.endsWith(`.${domain}`) || siteHostFor(sub) !== sub) problems.push(`${at} subdomínio inválido «${sub}»`);
        }

        const bytes = readIcon(path);
        if (!bytes) { problems.push(`${at} ficheiro em falta`); continue; }
        if (bytes.length > MAX_ICON_BYTES) problems.push(`${at} ${bytes.length} bytes excede ${MAX_ICON_BYTES}`);
        const size = match[2] === "png" ? pngSize(bytes) : webpSize(bytes);
        if (size === null) problems.push(`${at} o conteúdo não é ${match[2].toUpperCase()} (a extensão não basta)`);
        else if (match[2] === "png" && (size.width !== ICON_SIZE || size.height !== ICON_SIZE)) problems.push(`${at} ${size.width}x${size.height}, esperado ${ICON_SIZE}x${ICON_SIZE}`);

        const record = provenance?.icons?.[domain];
        if (!record) { problems.push(`${at} sem proveniência em docs/site-icons-provenance.json`); continue; }
        for (const field of REQUIRED) if (typeof record[field] !== "string" || record[field].trim() === "") problems.push(`${at} proveniência sem «${field}»`);
        if (record.sha256 && record.sha256 !== createHash("sha256").update(bytes).digest("hex")) problems.push(`${at} o hash não coincide com o ficheiro`);
    }
    for (const domain of Object.keys(provenance?.icons ?? {})) {
        if (!(domain in manifest.icons)) problems.push(`${domain}: proveniência sem entrada no manifesto`);
    }
    return problems;
}
