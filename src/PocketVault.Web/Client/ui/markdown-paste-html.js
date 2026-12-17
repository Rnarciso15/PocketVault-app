// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Colar com formatação: HTML da área de transferência (Word, Google Docs, páginas web) -> Markdown.
//
// Segurança (docs/markdown-editor-usability-2026-11-11.md, secção «Web 2»):
//  - O HTML NUNCA chega ao DOM: é lido por um analisador próprio, tolerante e puro (sem o analisador do browser e sem inserir HTML em nós).
//  - Só uma lista de permissão de elementos vira Markdown (negrito, itálico, riscado, títulos, listas, tarefas,
//    ligações, tabelas simples, código, citações, linhas). Scripts, estilos, iframes, objetos, SVG, MathML, formulários
//    e modelos são descartados com o conteúdo; atributos desconhecidos (incluindo on*) são ignorados; ligações só
//    http, https e mailto, validadas por safeHref (javascript:, data:, vbscript:, file:, relativas → só o texto).
//  - A saída é texto Markdown: o editor nunca interpreta HTML, e a ligação só fica ativa se o modelo a aceitar.
// Sem DOM, sem rede, sem estado: testável em Node.
import { safeHref } from "./markdown-model.js";

export const MAX_PASTE_HTML = 2 * 1024 * 1024;
const MAX_DEPTH = 256;
const MAX_LIST_INDENT = 12;
const MAX_TABLE_COLUMNS = 64;

const VOID = new Set(["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr", "keygen"]);
const RAW_TEXT = new Set(["script", "style", "textarea", "title", "xmp", "iframe", "noembed", "noframes", "noscript", "plaintext"]);
const DROP = new Set(["script", "style", "iframe", "frame", "frameset", "object", "embed", "applet", "noscript", "template", "svg", "math", "head",
    "title", "meta", "link", "base", "textarea", "select", "option", "optgroup", "button", "canvas", "video", "audio", "xml", "noembed", "noframes",
    "param", "source", "track", "map", "area", "img", "picture", "input", "datalist", "dialog", "portal", "xmp", "plaintext", "style"]);
const BLOCK = new Set(["p", "div", "section", "article", "header", "footer", "main", "aside", "nav", "figure", "figcaption", "address", "dl", "dt", "dd",
    "details", "summary", "center", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "pre", "table", "hr", "form", "fieldset", "body", "html",
    "caption", "legend", "tr", "td", "th", "thead", "tbody", "tfoot"]);
const NAMED = {
    amp: "&", lt: "<", gt: ">", quot: "\"", apos: "'", nbsp: " ", ndash: "–", mdash: "—", hellip: "…", lsquo: "‘", rsquo: "’", ldquo: "“", rdquo: "”",
    laquo: "«", raquo: "»", copy: "©", reg: "®", trade: "™", euro: "€", pound: "£", deg: "°", middot: "·", bull: "•", times: "×", divide: "÷",
    shy: "", zwj: "‍", zwnj: "‌", iexcl: "¡", iquest: "¿", sect: "§", para: "¶", ordm: "º", ordf: "ª", aacute: "á", eacute: "é", iacute: "í",
    oacute: "ó", uacute: "ú", agrave: "à", atilde: "ã", otilde: "õ", ccedil: "ç", acirc: "â", ecirc: "ê", ocirc: "ô", Aacute: "Á", Eacute: "É", Iacute: "Í",
    Oacute: "Ó", Uacute: "Ú", Agrave: "À", Atilde: "Ã", Otilde: "Õ", Ccedil: "Ç", Acirc: "Â", Ecirc: "Ê", Ocirc: "Ô"
};

function decodeEntities(text) {
    if (!text.includes("&")) return text;
    return text.replace(/&(#\d{1,8}|#[xX][0-9a-fA-F]{1,7}|[a-zA-Z][a-zA-Z0-9]{1,9});?/g, (whole, body) => {
        if (body[0] === "#") {
            const code = body[1] === "x" || body[1] === "X" ? parseInt(body.slice(2), 16) : parseInt(body.slice(1), 10);
            if (!Number.isFinite(code) || code === 0 || code > 0x10ffff || (code >= 0xd800 && code <= 0xdfff)) return "�";
            return String.fromCodePoint(code);
        }
        return Object.prototype.hasOwnProperty.call(NAMED, body) ? NAMED[body] : whole;
    });
}

// --- Analisador tolerante ----------------------------------------------------------------------------------------

function parseAttributes(source) {
    const attributes = new Map();
    const pattern = /([^\s"'<>\/=]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+)))?/g;
    for (let match = pattern.exec(source); match !== null; match = pattern.exec(source)) {
        const name = match[1].toLowerCase();
        if (!attributes.has(name)) attributes.set(name, decodeEntities(match[2] ?? match[3] ?? match[4] ?? ""));
    }
    return attributes;
}

/// Encontra o «>» que fecha uma etiqueta, respeitando aspas nos atributos.
function tagEnd(html, from) {
    let quote = null;
    for (let at = from; at < html.length; at++) {
        const char = html[at];
        if (quote) { if (char === quote) quote = null; continue; }
        if (char === "\"" || char === "'") quote = char;
        else if (char === ">") return at;
    }
    return -1;
}

function tokenize(html) {
    const tokens = [];
    let at = 0;
    let text = "";
    const flush = () => { if (text) { tokens.push({ type: "text", value: decodeEntities(text) }); text = ""; } };
    while (at < html.length) {
        const char = html[at];
        if (char !== "<") { text += char; at++; continue; }
        if (html.startsWith("<!--", at)) {
            const end = html.indexOf("-->", at + 4);
            at = end < 0 ? html.length : end + 3;
            continue;
        }
        if (html.startsWith("<![CDATA[", at)) {
            const end = html.indexOf("]]>", at + 9);
            at = end < 0 ? html.length : end + 3;
            continue;
        }
        if (html[at + 1] === "!" || html[at + 1] === "?") {
            const end = html.indexOf(">", at + 2);
            at = end < 0 ? html.length : end + 1;
            continue;
        }
        const closing = html[at + 1] === "/";
        const nameMatch = /^[a-zA-Z][a-zA-Z0-9:_-]*/.exec(html.slice(at + (closing ? 2 : 1), at + (closing ? 2 : 1) + 64));
        if (!nameMatch) { text += char; at++; continue; }
        const end = tagEnd(html, at + 1);
        if (end < 0) { text += html.slice(at); break; }
        flush();
        const name = nameMatch[0].toLowerCase();
        if (closing) { tokens.push({ type: "end", name }); at = end + 1; continue; }
        const body = html.slice(at + 1 + nameMatch[0].length, end);
        tokens.push({ type: "start", name, attributes: parseAttributes(body), selfClosing: /\/\s*$/.test(body) });
        at = end + 1;
        if (RAW_TEXT.has(name)) {
            // Conteúdo de script/style/textarea…: texto bruto até ao fecho; nunca é analisado como etiquetas.
            const close = html.toLowerCase().indexOf(`</${name}`, at);
            const rawEnd = close < 0 ? html.length : close;
            tokens.push({ type: "text", value: html.slice(at, rawEnd), raw: true });
            if (close < 0) { at = html.length; break; }
            const closeEnd = html.indexOf(">", close);
            tokens.push({ type: "end", name });
            at = closeEnd < 0 ? html.length : closeEnd + 1;
        }
    }
    flush();
    return tokens;
}

const LIST_CONTAINERS = new Set(["ul", "ol"]);
const CELL_CONTAINERS = new Set(["tr", "table"]);
const PARAGRAPH_BARRIERS = new Set(["div", "li", "td", "th", "blockquote", "body", "html", "section", "article", "table", "ul", "ol"]);

function buildTree(tokens) {
    const root = { name: "#root", attributes: new Map(), children: [] };
    const stack = [root];
    const top = () => stack[stack.length - 1];
    const popTo = (name, barriers) => {
        for (let index = stack.length - 1; index > 0; index--) {
            if (stack[index].name === name) { stack.length = index; return true; }
            if (barriers.has(stack[index].name)) return false;
        }
        return false;
    };
    for (const token of tokens) {
        if (token.type === "text") { top().children.push({ name: "#text", value: token.value }); continue; }
        if (token.type === "end") {
            for (let index = stack.length - 1; index > 0; index--) {
                if (stack[index].name === token.name) { stack.length = index; break; }
            }
            continue;
        }
        const { name } = token;
        if (name === "p") popTo("p", PARAGRAPH_BARRIERS);
        else if (name === "li") popTo("li", LIST_CONTAINERS);
        else if (name === "td" || name === "th") { if (!popTo("td", CELL_CONTAINERS)) popTo("th", CELL_CONTAINERS); }
        else if (name === "tr") popTo("tr", new Set(["table"]));
        const node = { name, attributes: token.attributes, children: [] };
        top().children.push(node);
        if (VOID.has(name) || token.selfClosing) continue;
        if (stack.length >= MAX_DEPTH) continue; // fundo demais: o conteúdo fica no nó atual
        stack.push(node);
    }
    return root;
}

// --- Conversão -------------------------------------------------------------------------------------------------

const styleOf = node => (node.attributes?.get("style") ?? "").toLowerCase();
const compact = style => style.replace(/\s+/g, "");
const isDropped = node => DROP.has(node.name) || /^(?:v|w|m|xml):/.test(node.name) || /mso-list:\s*ignore/.test(styleOf(node));

function inlineStyles(node, active) {
    const style = compact(styleOf(node));
    const next = { ...active };
    const weight = /font-weight:([a-z0-9]+)/.exec(style)?.[1];
    if (node.name === "b" || node.name === "strong") next.strong = weight ? !/^(?:normal|lighter|[1-4]00)$/.test(weight) : true;
    else if (weight) next.strong = /^(?:bold|bolder|[6-9]00)$/.test(weight);
    const italic = /font-style:([a-z]+)/.exec(style)?.[1];
    if (node.name === "i" || node.name === "em" || node.name === "cite" || node.name === "var") next.em = italic ? italic !== "normal" : true;
    else if (italic) next.em = italic === "italic" || italic === "oblique";
    if (node.name === "s" || node.name === "strike" || node.name === "del") next.del = true;
    else if (/text-decoration(?:-line)?:[^;]*line-through/.test(style)) next.del = true;
    return next;
}

function wrap(content, marker) {
    const match = /^(\s*)([\s\S]*?)(\s*)$/.exec(content);
    if (!match[2]) return content;
    return `${match[1]}${marker}${match[2]}${marker}${match[3]}`;
}

function textOf(node, keepBreaks) {
    if (node.name === "#text") return node.value;
    if (isDropped(node)) return "";
    if (node.name === "br") return keepBreaks ? "\n" : " ";
    return node.children.map(child => textOf(child, keepBreaks)).join("");
}

const collapse = value => value.replace(/[\t\n\r\f  ]+/g, " ");

function codeSpan(content) {
    const longest = Math.max(0, ...(content.match(/`+/g) ?? []).map(run => run.length));
    const ticks = "`".repeat(longest + 1);
    const pad = content.startsWith("`") || content.endsWith("`") ? " " : "";
    return `${ticks}${pad}${content}${pad}${ticks}`;
}

function linkTarget(href) {
    const safe = safeHref(href);
    return safe ? safe.replace(/\(/g, "%28").replace(/\)/g, "%29") : null;
}

/// Desenha o conteúdo em linha de `nodes`. `breaks`: "\n" (parágrafos) ou " " (títulos, células, itens).
function renderInline(nodes, context, active = {}) {
    let out = "";
    for (const node of nodes) {
        if (node.name === "#text") { out += collapse(node.value); continue; }
        if (isDropped(node)) continue;
        if (node.name === "br") { out += context.breaks; continue; }
        if (node.name === "code" || node.name === "kbd" || node.name === "samp" || node.name === "tt") {
            const content = collapse(textOf(node, false)).trim();
            if (content) { out += codeSpan(content); context.state.rich = true; }
            continue;
        }
        if (node.name === "a" && !context.inLink) {
            const href = linkTarget(node.attributes.get("href") ?? "");
            const label = renderInline(node.children, { ...context, inLink: true, breaks: " " }, active).trim();
            if (href && label) { out += `[${label}](${href})`; context.state.rich = true; }
            else out += label;
            continue;
        }
        const styles = inlineStyles(node, active);
        let content = renderInline(node.children, context, styles);
        if (styles.del && !active.del) { content = wrap(content, "~~"); context.state.rich ||= content.includes("~~"); }
        if (styles.em && !active.em) { content = wrap(content, "*"); context.state.rich ||= content.includes("*"); }
        if (styles.strong && !active.strong) { content = wrap(content, "**"); context.state.rich ||= content.includes("**"); }
        out += BLOCK.has(node.name) ? ` ${content} ` : content;
    }
    return out;
}

const cleanLine = line => line.replace(/ {2,}/g, " ").trim();

function wordListInfo(node) {
    const match = /mso-list:\s*l\d+\s+level(\d+)/.exec(styleOf(node));
    if (!match) return null;
    let marker = "";
    const find = item => {
        if (item.name === "#text") return false;
        if (/mso-list:\s*ignore/.test(styleOf(item))) { marker = collapse(item.children.map(child => textOf(child, false)).join("")).trim(); return true; }
        return item.children.some(find);
    };
    find(node);
    const ordered = /^(?:\d{1,9}|[a-zA-Z]|[ivxlcdmIVXLCDM]+)[.)]$/.test(marker);
    return { level: Math.min(Number(match[1]), 7), ordered, number: ordered && /^\d/.test(marker) ? Number.parseInt(marker, 10) : 1 };
}

function taskState(item) {
    const role = item.attributes.get("role");
    if (role === "checkbox") return item.attributes.get("aria-checked") === "true" ? "x" : " ";
    let found = null;
    const visit = node => {
        if (found !== null || node.name === "#text") return;
        if (node.name === "input" && (node.attributes.get("type") ?? "").toLowerCase() === "checkbox") { found = node.attributes.has("checked") ? "x" : " "; return; }
        if (node.name === "ul" || node.name === "ol") return;
        node.children.forEach(visit);
    };
    item.children.forEach(visit);
    return found;
}

function renderList(list, indent, context, out) {
    const ordered = list.name === "ol";
    const startAttribute = Number.parseInt(list.attributes.get("start") ?? "1", 10);
    let number = Number.isFinite(startAttribute) && startAttribute >= 0 && startAttribute <= 999999999 ? startAttribute : 1;
    let lastIndentForChildren = indent;
    for (const child of list.children) {
        if (child.name === "ul" || child.name === "ol") { renderList(child, lastIndentForChildren, context, out); continue; }
        if (child.name !== "li") {
            if (child.name === "#text" && !child.value.trim()) continue;
            if (isDropped(child)) continue;
        }
        const inlineNodes = [];
        const nested = [];
        for (const part of child.name === "li" ? child.children : [child]) (part.name === "ul" || part.name === "ol" ? nested : inlineNodes).push(part);
        const task = child.name === "li" ? taskState(child) : null;
        const marker = task !== null ? `- [${task}] ` : ordered ? `${number}. ` : "- ";
        if (ordered) number++;
        const content = cleanLine(renderInline(inlineNodes, { ...context, breaks: " " }));
        context.state.rich = true;
        if (content || nested.length === 0) out.push(`${indent}${marker}${content}`.trimEnd());
        const unit = ordered && task === null ? 3 : 2;
        const childIndent = indent.length + unit > MAX_LIST_INDENT ? indent : indent + " ".repeat(unit);
        lastIndentForChildren = childIndent;
        for (const inner of nested) renderList(inner, childIndent, context, out);
    }
}

function tableRows(table) {
    const rows = [];
    const visit = node => {
        if (node.name === "#text" || isDropped(node)) return;
        if (node.name === "tr") { rows.push(node.children.filter(cell => cell.name === "td" || cell.name === "th")); return; }
        if (node.name === "table" && node !== table) return; // tabela dentro de tabela: fica como texto da célula
        node.children.forEach(visit);
    };
    table.children.forEach(visit);
    return rows.filter(row => row.length > 0);
}

function renderTable(table, context) {
    const rows = tableRows(table);
    if (rows.length === 0) return null;
    const columns = Math.min(MAX_TABLE_COLUMNS, Math.max(...rows.map(row => row.length)));
    const cell = node => cleanLine(renderInline(node.children, { ...context, breaks: " " })).replace(/\|/g, "\\|");
    const line = cells => `| ${cells.join(" | ")} |`;
    const lines = rows.map(row => {
        const cells = row.slice(0, columns).map(cell);
        while (cells.length < columns) cells.push("");
        return line(cells);
    });
    lines.splice(1, 0, line(new Array(columns).fill("---")));
    if (rows.length === 1) lines.length = 2; // só cabeçalho: tabela com cabeçalho e sem corpo
    context.state.rich = true;
    return lines.join("\n");
}

function renderPre(node, context) {
    let content = textOf(node, true).replace(/\r\n?/g, "\n");
    if (content.startsWith("\n")) content = content.slice(1);
    content = content.replace(/\n+$/, "");
    if (!content.trim()) return null;
    const code = node.children.find(child => child.name === "code");
    const language = /(?:^|\s)(?:language|lang)-([\w#+.-]{1,24})(?:\s|$)/.exec(code?.attributes.get("class") ?? "")?.[1] ?? "";
    const longest = Math.max(0, ...(content.match(/`+/g) ?? []).map(run => run.length));
    const fence = "`".repeat(Math.max(3, longest + 1));
    context.state.rich = true;
    return `${fence}${language}\n${content}\n${fence}`;
}

/// Um elemento em linha que embrulha blocos (p. ex. o <b> exterior do Google Docs) é tratado como contentor.
function containsBlock(node, depth) {
    if (node.name === "#text" || depth > 32) return false;
    return node.children.some(child => child.name !== "#text" && !isDropped(child) && (BLOCK.has(child.name) || containsBlock(child, depth + 1)));
}

/// Converte filhos em blocos { text, spaced } (spaced = precisa de linha em branco à volta).
function renderBlocks(nodes, context, blocks) {
    let pending = [];
    const flush = () => {
        if (pending.length === 0) return;
        const text = renderInline(pending, { ...context, breaks: "\n" });
        pending = [];
        for (const line of text.split("\n")) { const clean = cleanLine(line); if (clean) blocks.push({ text: clean }); }
    };
    for (const node of nodes) {
        if (node.name === "#text" || (!BLOCK.has(node.name) && !isDropped(node) && !containsBlock(node, 0))) { pending.push(node); continue; }
        flush();
        if (isDropped(node)) continue;
        const name = node.name;
        if (/^h[1-6]$/.test(name)) {
            const content = cleanLine(renderInline(node.children, { ...context, breaks: " " }));
            if (content) { blocks.push({ text: `${"#".repeat(Number(name[1]))} ${content}` }); context.state.rich = true; }
        } else if (name === "ul" || name === "ol") {
            const lines = [];
            renderList(node, "", context, lines);
            if (lines.length) blocks.push({ text: lines.join("\n") });
        } else if (name === "li") {
            const lines = [];
            renderList({ name: "ul", attributes: new Map(), children: [node] }, "", context, lines);
            if (lines.length) blocks.push({ text: lines.join("\n") });
        } else if (name === "blockquote") {
            const inner = [];
            renderBlocks(node.children, context, inner);
            const text = joinBlocks(inner);
            if (text) { blocks.push({ text: text.split("\n").map(line => (line ? `> ${line}` : ">")).join("\n") }); context.state.rich = true; }
        } else if (name === "pre") {
            const text = renderPre(node, context);
            if (text) blocks.push({ text, spaced: true });
        } else if (name === "table") {
            const text = renderTable(node, context);
            if (text) blocks.push({ text, spaced: true });
        } else if (name === "hr") {
            blocks.push({ text: "---", spaced: true });
            context.state.rich = true;
        } else if (name === "p" && wordListInfo(node)) {
            const info = wordListInfo(node);
            const unit = info.ordered ? 3 : 2;
            const indent = " ".repeat(Math.min(MAX_LIST_INDENT, unit * (info.level - 1)));
            const content = cleanLine(renderInline(node.children, { ...context, breaks: " " }));
            if (content) { blocks.push({ text: `${indent}${info.ordered ? `${info.number}.` : "-"} ${content}` }); context.state.rich = true; }
        } else renderBlocks(node.children, context, blocks);
    }
    flush();
}

function joinBlocks(blocks) {
    let out = "";
    for (let index = 0; index < blocks.length; index++) {
        const block = blocks[index];
        if (index > 0) out += block.spaced || blocks[index - 1].spaced ? "\n\n" : "\n";
        out += block.text;
    }
    return out;
}

function convert(html) {
    const source = String(html ?? "");
    if (source.length === 0 || source.length > MAX_PASTE_HTML) return null;
    const context = { state: { rich: false }, inLink: false, breaks: "\n" };
    const blocks = [];
    renderBlocks(buildTree(tokenize(source)).children, context, blocks);
    const markdown = joinBlocks(blocks).replace(/\n{3,}/g, "\n\n").replace(/^\n+|\n+$/g, "");
    return markdown.trim() ? { markdown, rich: context.state.rich } : null;
}

/// HTML -> Markdown, ou null se não houver nada útil (ou a entrada for grande demais).
export function htmlToMarkdown(html) { return convert(html)?.markdown ?? null; }

/// Escolhe o que colar: o HTML convertido quando traz formatação reconhecida; senão (ou em código, ou com
/// Ctrl+Shift+V) o texto simples.
export function choosePaste({ html = "", plain = "", plainOnly = false, inCode = false } = {}) {
    const fallback = { text: String(plain ?? ""), rich: false };
    if (plainOnly || inCode || !html) return fallback;
    const converted = convert(html);
    if (!converted || !converted.rich) return fallback;
    return { text: converted.markdown, rich: true };
}
