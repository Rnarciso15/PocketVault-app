// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Carrega, valida e resolve os tokens (formato inspirado em DTCG: folhas com $value/$type, referências "{caminho}").
// Sem dependências: só o Node.js. Determinístico (ordem dos ficheiros e das chaves fixa).
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

export const ROOT = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
export const TOKEN_DIR = join(ROOT, "tokens");
export const TOKEN_FILES = ["colors", "typography", "spacing", "radius", "motion", "shadows", "breakpoints"];
const REFERENCE = /^\{([a-z0-9.-]+)\}$/;
const SEGMENT = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;

const isLeaf = node => node !== null && typeof node === "object" && "$value" in node;

/** Achata os ficheiros num mapa ordenado caminho -> { value, type, description, file }. */
export function loadTokens(dir = TOKEN_DIR) {
    const flat = new Map();
    const problems = [];
    for (const name of TOKEN_FILES) {
        const document = JSON.parse(readFileSync(join(dir, `${name}.json`), "utf8"));
        const walk = (node, path) => {
            for (const [key, child] of Object.entries(node)) {
                if (key.startsWith("$")) continue;
                if (!SEGMENT.test(key)) problems.push(`${name}: nome inválido «${[...path, key].join(".")}» (kebab-case ou dígitos)`);
                const next = [...path, key];
                if (isLeaf(child)) {
                    const id = next.join(".");
                    if (flat.has(id)) problems.push(`${name}: token duplicado ${id}`);
                    if (typeof child.$type !== "string") problems.push(`${id}: falta $type`);
                    flat.set(id, { id, raw: child.$value, type: child.$type, description: child.$description ?? "", file: name });
                } else if (child !== null && typeof child === "object") walk(child, next);
            }
        };
        walk(document, []);
    }
    return { flat, problems };
}

/** Resolve referências; devolve { values: Map<id, valorFinal>, problems }. */
export function resolveTokens(flat) {
    const values = new Map();
    const problems = [];
    const resolving = new Set();
    const resolve = id => {
        if (values.has(id)) return values.get(id);
        const token = flat.get(id);
        if (!token) { problems.push(`referência para token inexistente: ${id}`); return undefined; }
        if (resolving.has(id)) { problems.push(`ciclo de referências em ${id}`); return undefined; }
        resolving.add(id);
        let value = token.raw;
        if (typeof value === "string") {
            const match = REFERENCE.exec(value);
            if (match) value = resolve(match[1]);
        }
        resolving.delete(id);
        values.set(id, value);
        return value;
    };
    for (const id of flat.keys()) resolve(id);
    return { values, problems };
}

export function loadAliases(dir = TOKEN_DIR) {
    return JSON.parse(readFileSync(join(dir, "aliases.json"), "utf8"));
}

export const cssName = id => `--pv-${id.replaceAll(".", "-")}`;

export function cssValue(token, value) {
    return typeof value === "number" ? String(value) : value;
}

// ---- contraste (WCAG 2.2) --------------------------------------------------------------------------------------------
export function parseColor(text) {
    const hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(text);
    if (hex) {
        const h = hex[1].length === 3 ? [...hex[1]].map(c => c + c).join("") : hex[1];
        return { r: parseInt(h.slice(0, 2), 16), g: parseInt(h.slice(2, 4), 16), b: parseInt(h.slice(4, 6), 16), a: 1 };
    }
    const rgb = /^rgba?\(\s*(\d+)\s+(\d+)\s+(\d+)\s*(?:\/\s*([0-9.]+))?\s*\)$/.exec(text);
    if (rgb) return { r: +rgb[1], g: +rgb[2], b: +rgb[3], a: rgb[4] === undefined ? 1 : +rgb[4] };
    return null;
}

export function flatten(foreground, background) {
    const a = foreground.a;
    return { r: Math.round(foreground.r * a + background.r * (1 - a)), g: Math.round(foreground.g * a + background.g * (1 - a)), b: Math.round(foreground.b * a + background.b * (1 - a)), a: 1 };
}

const channel = c => { const s = c / 255; return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4; };
export const luminance = ({ r, g, b }) => 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b);

export function contrast(foregroundText, backgroundText) {
    const bg = parseColor(backgroundText);
    const fg = parseColor(foregroundText);
    if (!bg || !fg) return NaN;
    const l1 = luminance(flatten(fg, bg)), l2 = luminance(bg);
    return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
}

export function toHex({ r, g, b }) {
    return "#" + [r, g, b].map(v => v.toString(16).padStart(2, "0")).join("");
}
