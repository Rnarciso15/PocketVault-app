// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Imagens nas notas.
//
// Decisão (docs/markdown-editor-usability-2026-11-11.md, «Web 2»): uma imagem é guardada como DOCUMENTO cifrado, pelo
// mesmo caminho e formato dos documentos. A nota guarda só uma
// referência estável numa linha própria: `![texto alternativo](pv-doc:<id de 32 hexadecimais>)`.
//  - O tipo vem dos bytes (assinatura PNG/JPEG/GIF/WebP), nunca do nome nem do tipo declarado; SVG é recusado.
//  - Antes de cifrar, a imagem é descodificada e reescrita por um canvas: os metadados (EXIF, GPS…) não passam, e o
//    lado maior fica limitado a MAX_IMAGE_DIMENSION. GIF passa a PNG (só o primeiro fotograma).
//  - Mostrar = decifrar localmente e desenhar num <canvas> (sem <img>, sem URLs blob:, sem alargar a CSP img-src).
// O codificador (decode/encode) é injetado para os testes; no browser usa createImageBitmap + canvas.
import { t, tf } from "../i18n/i18n.js";

export const MAX_IMAGE_BYTES = 10 * 1024 * 1024;
export const MAX_IMAGE_DIMENSION = 2560;
const MAX_ALT = 300;
const ID = /^[0-9a-f]{32}$/;
const REFERENCE = /^!\[([^\]\n]{0,300})\]\(pv-doc:([0-9a-f]{32})\)\s*$/;

export function sniffImageType(bytes) {
    const at = (index, ...values) => values.every((value, offset) => bytes[index + offset] === value);
    if (at(0, 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a)) return "image/png";
    if (at(0, 0xff, 0xd8, 0xff)) return "image/jpeg";
    if (at(0, 0x47, 0x49, 0x46, 0x38) && (bytes[4] === 0x37 || bytes[4] === 0x39) && bytes[5] === 0x61) return "image/gif";
    if (at(0, 0x52, 0x49, 0x46, 0x46) && at(8, 0x57, 0x45, 0x42, 0x50)) return "image/webp";
    return null;
}

export function fitWithin(width, height, max = MAX_IMAGE_DIMENSION) {
    const scale = Math.min(1, max / Math.max(width, height, 1));
    return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) };
}

export function sanitizeAlt(value) {
    const clean = String(value ?? "").replace(/[[\]`\r\n\t]/g, " ").replace(/\s+/g, " ").trim().slice(0, MAX_ALT).trim();
    return clean || "Imagem";
}

export function defaultAlt(fileName) {
    return sanitizeAlt(String(fileName ?? "").replace(/\.[a-z0-9]{1,5}$/i, ""));
}

export function imageReference(id, alt) {
    if (!ID.test(String(id))) throw new Error(t("Identificador de imagem inválido."));
    return `![${sanitizeAlt(alt)}](pv-doc:${id})`;
}

/// { alt, id } se a linha for só uma referência de imagem cifrada; null para tudo o resto (incluindo URLs externos).
export function parseImageReference(line) {
    const match = REFERENCE.exec(String(line ?? ""));
    return match ? { alt: match[1], id: match[2] } : null;
}

/// Insere a referência numa linha própria e seleciona o texto alternativo (para ser escrito por cima).
export function insertImageReference({ value, selectionStart: start, selectionEnd: end }, id, alt) {
    const reference = imageReference(id, alt);
    const before = value.slice(0, start);
    const after = value.slice(end);
    const lead = before !== "" && !before.endsWith("\n") ? "\n" : "";
    const trail = after !== "" && !after.startsWith("\n") ? "\n" : "";
    const altStart = start + lead.length + 2;
    return { value: before + lead + reference + trail + after, selectionStart: altStart, selectionEnd: altStart + sanitizeAlt(alt).length };
}

/// Valida, descodifica, redimensiona e reescreve uma imagem escolhida ou colada. Lança Error com mensagem para o utilizador.
export async function prepareImage(file, codec) {
    if (!file || typeof file.arrayBuffer !== "function") throw new Error("Não foi possível ler a imagem.");
    if (file.size > MAX_IMAGE_BYTES) throw new Error(t("A imagem tem mais de 10 MB."));
    const bytes = new Uint8Array(await file.arrayBuffer());
    if (bytes.length > MAX_IMAGE_BYTES) throw new Error(t("A imagem tem mais de 10 MB."));
    const type = sniffImageType(bytes);
    if (!type) throw new Error(t("Só se aceitam imagens PNG, JPEG, WebP ou GIF."));
    const bitmap = await codec.decode(new Blob([bytes], { type }));
    let blob;
    try {
        const size = fitWithin(bitmap.width, bitmap.height);
        blob = await codec.encode(bitmap, size, type === "image/gif" ? "image/png" : type);
    } finally { bitmap.close?.(); }
    if (!blob) throw new Error(t("Não foi possível preparar a imagem."));
    return { blob, mediaType: blob.type || type, alt: defaultAlt(file.name), fileName: `${defaultAlt(file.name)}.${(blob.type || type).split("/")[1].replace("jpeg", "jpg")}` };
}

/// Codificador do browser: createImageBitmap (aplica a orientação EXIF) + canvas (reescreve sem metadados).
export function browserImageCodec(doc) {
    const win = doc.defaultView;
    return {
        decode: blob => win.createImageBitmap(blob, { imageOrientation: "from-image" }),
        async encode(bitmap, { width, height }, type) {
            const canvas = typeof win.OffscreenCanvas === "function" ? new win.OffscreenCanvas(width, height) : doc.createElement("canvas");
            canvas.width = width;
            canvas.height = height;
            canvas.getContext("2d").drawImage(bitmap, 0, 0, width, height);
            const quality = type === "image/png" ? undefined : 0.88;
            if (typeof canvas.convertToBlob === "function") return canvas.convertToBlob({ type, quality });
            return new Promise(resolve => canvas.toBlob(resolve, type, quality));
        }
    };
}
