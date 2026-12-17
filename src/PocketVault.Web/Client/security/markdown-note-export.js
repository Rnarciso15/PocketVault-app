// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Exportar uma nota para um ficheiro .html estático, autocontido e seguro.
//
//  - Gerado localmente a partir do mesmo modelo de leitura (parseMarkdown); nada vai à rede.
//  - Escape total: todo o texto do utilizador passa por escapeHtml; só as etiquetas desta lista são escritas por nós.
//  - Ligações só http, https e mailto (já validadas por safeLink no modelo) e com rel="noopener noreferrer".
//  - Sem scripts: o próprio ficheiro declara uma CSP (default-src 'none'); o CSS em linha existe APENAS no ficheiro
//    exportado (não na aplicação). Imagens só como data: e só se o utilizador o confirmar; SVG nunca é embutido.
import { parseMarkdown } from "./markdown-note-editor.js";

const IMAGE_TYPES = new Set(["image/png", "image/jpeg", "image/webp", "image/gif"]);
const IMAGE_LINE = /^!\[([^\]\n]{0,300})\]\(pv-doc:([0-9a-f]{32})\)\s*$/;

export function escapeHtml(value) {
    return String(value ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#39;");
}

/// Identificadores das imagens cifradas referidas pela nota (`![alt](pv-doc:<id>)`), por ordem e sem repetições.
export function imageIdsOf(markdown) {
    const ids = [];
    for (const line of String(markdown ?? "").split(/\r\n|\r|\n/)) {
        const match = IMAGE_LINE.exec(line.trim());
        if (match && !ids.includes(match[2])) ids.push(match[2]);
    }
    return ids;
}

export function exportFileName(title) {
    const clean = String(title ?? "").replace(/[\\/:*?"<>|\u0000-\u001f]/g, " ").replace(/\s+/g, " ").replace(/^[.\s]+/, "").trim().slice(0, 100).trim();
    return `${clean || "nota"}.html`;
}

function inlines(list) {
    return list.map(inline => {
        switch (inline.type) {
            case "break": return "<br>";
            case "strong": return `<strong>${escapeHtml(inline.text)}</strong>`;
            case "em": return `<em>${escapeHtml(inline.text)}</em>`;
            case "code": return `<code>${escapeHtml(inline.text)}</code>`;
            case "link": return `<a href="${escapeHtml(inline.href)}" rel="noopener noreferrer">${escapeHtml(inline.text)}</a>`;
            default: return escapeHtml(inline.text);
        }
    }).join("");
}

const alignClass = align => (align && align !== "none" ? ` class="al-${align}"` : "");

function imageHtml(block, images) {
    const image = images?.get(block.id);
    if (image && IMAGE_TYPES.has(image.mediaType) && /^[A-Za-z0-9+/]+={0,2}$/.test(image.base64 ?? ""))
        return `<p class="image"><img src="data:${image.mediaType};base64,${image.base64}" alt="${escapeHtml(block.alt)}"></p>`;
    return `<p class="image">[Imagem: ${escapeHtml(block.alt || "sem descrição")}]</p>`;
}

function body(blocks, images) {
    const out = [];
    let list = null;
    const closeList = () => { if (list) { out.push(`<${list.tag}${list.className}>${list.items.join("")}</${list.tag}>`); list = null; } };
    for (const block of blocks) {
        const listTag = block.type === "bullet" ? ["ul", ""] : block.type === "ordered" ? ["ol", ""] : block.type === "task" ? ["ul", ' class="tasks"'] : null;
        if (listTag) {
            if (!list || list.tag !== listTag[0] || list.className !== listTag[1]) { closeList(); list = { tag: listTag[0], className: listTag[1], items: [] }; }
            list.items.push(block.type === "task"
                ? `<li class="task${block.checked ? " done" : ""}">${block.checked ? "☑" : "☐"} ${inlines(block.inlines)}</li>`
                : `<li>${inlines(block.inlines)}</li>`);
            continue;
        }
        closeList();
        switch (block.type) {
            case "heading": out.push(`<h${block.level}>${inlines(block.inlines)}</h${block.level}>`); break;
            case "quote": out.push(`<blockquote>${inlines(block.inlines)}</blockquote>`); break;
            case "code": out.push(`<pre><code>${escapeHtml(block.text)}</code></pre>`); break;
            case "rule": out.push("<hr>"); break;
            case "image": out.push(imageHtml(block, images)); break;
            case "table": {
                const head = block.head.map((cell, index) => `<th${alignClass(block.align[index])}>${inlines(cell)}</th>`).join("");
                const rows = block.rows.map(row => `<tr>${row.map((cell, index) => `<td${alignClass(block.align[index])}>${inlines(cell)}</td>`).join("")}</tr>`).join("");
                out.push(`<table><thead><tr>${head}</tr></thead><tbody>${rows}</tbody></table>`);
                break;
            }
            default: out.push(`<p>${inlines(block.inlines)}</p>`);
        }
    }
    closeList();
    return out.join("\n");
}

const STYLE = "body{margin:0;background:#fff;color:#1b1f24;font:16px/1.6 system-ui,-apple-system,'Segoe UI',sans-serif}"
    + "main{max-width:46rem;margin:0 auto;padding:2rem 1rem}h1,h2,h3,h4,h5,h6{line-height:1.3}"
    + "a{color:#0b57b0}code,pre{font-family:ui-monospace,Consolas,monospace}code{background:#eef1f5;padding:0 .25em;border-radius:4px}"
    + "pre{background:#eef1f5;padding:1rem;overflow-x:auto;border-radius:6px}pre code{background:none;padding:0}"
    + "blockquote{margin:1rem 0;padding:.25rem 1rem;border-left:3px solid #0b57b0;color:#3d4652}"
    + "table{border-collapse:collapse;margin:1rem 0}th,td{border:1px solid #c9d1db;padding:.35rem .6rem;vertical-align:top}th{background:#eef1f5}"
    + ".al-left{text-align:left}.al-center{text-align:center}.al-right{text-align:right}.tasks{list-style:none;padding-left:0}.task.done{color:#5d6b80;text-decoration:line-through}"
    + "img{max-width:100%;height:auto}hr{border:0;border-top:1px solid #c9d1db}@media print{main{padding:0}}";

/// Documento HTML completo. `images`: Map(id -> { mediaType, base64 }) só quando o utilizador confirmou embuti-las.
export function noteToHtml({ title, markdown, images = null }) {
    const blocks = parseMarkdown(markdown);
    const embeds = Boolean(images && blocks.some(block => block.type === "image" && images.has(block.id)));
    const csp = `default-src 'none'; style-src 'unsafe-inline'; img-src ${embeds ? "data:" : "'none'"}; base-uri 'none'; form-action 'none'`;
    return "<!doctype html>\n<html lang=\"pt-PT\">\n<head>\n<meta charset=\"utf-8\">\n"
        + `<meta http-equiv="Content-Security-Policy" content="${csp}">\n`
        + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
        + "<meta name=\"referrer\" content=\"no-referrer\">\n"
        + `<title>${escapeHtml(title || "Nota")}</title>\n<style>${STYLE}</style>\n</head>\n<body>\n<main>\n`
        + `${body(blocks, embeds ? images : null)}\n</main>\n</body>\n</html>\n`;
}
