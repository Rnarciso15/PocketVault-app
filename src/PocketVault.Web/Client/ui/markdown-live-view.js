// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Editor de notas «ao vivo» num só painel: um elemento contenteditable com uma <div> por linha de Markdown.
//
// Princípios (docs/markdown-editor-usability-2026-11-11.md):
//  - O texto é a única fonte de verdade. Cada linha do DOM contém TODO o texto da linha, marcadores incluídos; os
//    marcadores só são escondidos por CSS (.pv-md-m) e só aparecem no elemento ativo (.is-active). Ler o texto de
//    volta nunca perde nem reescreve nada.
//  - O DOM nunca é a fonte: beforeinput é cancelado (exceto composição de IME) e a operação é aplicada ao texto pelo
//    módulo puro markdown-editing.js; só se re-renderizam as linhas cuja origem ou classificação mudou.
//  - Sem inserção de HTML do utilizador: createElement/createTextNode/classes. Sem estilos em linha (CSP).
//  - Desfazer/refazer próprios (markdown-history.js): o undo nativo parte-se quando o DOM é reescrito.
import { t, tf } from "../i18n/i18n.js";
import { createHistory } from "./markdown-history.js";
import { applyInputRules, deleteMarkerBackspace, pasteText, smartEnter, toggleTaskAt } from "./markdown-editing.js";
import { classifyLine, joinLines, parseInlines, safeHref, splitLines } from "./markdown-model.js";
import { choosePaste } from "./markdown-paste-html.js";
import { detectTables, tableEnter } from "./markdown-table.js";
import { moveBlockTo } from "./markdown-move.js";
import { smartTypography } from "./markdown-extras.js";
import { parseImageReference } from "./markdown-images.js";

export const MAX_LIVE_LINES = 20000;
export const MAX_NOTE_LENGTH = 256 * 1024;
const MAX_ACTIVE_LINES = 300;
const SEGMENT_WINDOW = 64;
const CODE_KINDS = new Set(["code", "fence", "fence-close"]);

/// O browser tem de dar beforeinput com intervalos-alvo e seleção por base/extensão; sem isto cai-se no texto cru.
export function isLiveEditingSupported(win, root) {
    try {
        if (!win || typeof win.getSelection !== "function" || typeof root?.addEventListener !== "function") return false;
        if (typeof win.InputEvent?.prototype?.getTargetRanges !== "function") return false;
        return typeof win.getSelection()?.setBaseAndExtent === "function";
    } catch { return false; }
}

const isText = node => node.nodeType === 3;
const tokens = element => (element.className ? element.className.split(" ").filter(Boolean) : []);
function setClass(element, name, on) {
    const list = tokens(element);
    const at = list.indexOf(name);
    if (on && at < 0) list.push(name);
    else if (!on && at >= 0) list.splice(at, 1);
    else return;
    element.className = list.join(" ");
}

function domText(node) {
    if (isText(node)) return node.data;
    let text = "";
    for (const child of node.childNodes) text += domText(child);
    return text;
}

function eachInline(element, visit) {
    for (const child of element.childNodes) {
        if (child.nodeType !== 1) continue;
        if (child.pvStart !== undefined) visit(child);
        eachInline(child, visit);
    }
}

function sameFence(a, b) { return a === b || (a !== null && b !== null && a.char === b.char && a.length === b.length); }

const segmenter = typeof Intl !== "undefined" && Intl.Segmenter ? new Intl.Segmenter(undefined, { granularity: "grapheme" }) : null;
function previousBoundary(text, position) {
    if (position <= 0) return 0;
    if (text[position - 1] === "\n") return position - 1;
    const lineStart = text.lastIndexOf("\n", position - 1) + 1;
    const from = Math.max(lineStart, position - SEGMENT_WINDOW);
    const chunk = text.slice(from, position);
    if (segmenter) {
        let last = 0;
        for (const { index } of segmenter.segment(chunk)) last = index;
        return from + last;
    }
    const low = text.charCodeAt(position - 1);
    const high = text.charCodeAt(position - 2);
    return position - (low >= 0xdc00 && low <= 0xdfff && high >= 0xd800 && high <= 0xdbff ? 2 : 1);
}
function nextBoundary(text, position) {
    if (position >= text.length) return text.length;
    if (text[position] === "\n") return position + 1;
    const chunk = text.slice(position, position + SEGMENT_WINDOW);
    if (segmenter) {
        for (const { segment } of segmenter.segment(chunk)) return position + segment.length;
    }
    const high = text.charCodeAt(position);
    return position + (high >= 0xd800 && high <= 0xdbff ? 2 : 1);
}
function wordBoundary(text, position, backward) {
    const lineStart = text.lastIndexOf("\n", position - 1) + 1;
    const lineEnd = text.indexOf("\n", position) < 0 ? text.length : text.indexOf("\n", position);
    if (backward) {
        if (position === lineStart) return previousBoundary(text, position);
        const match = /(?:\s+|[\p{L}\p{N}_]+|[^\s\p{L}\p{N}_]+)\s*$/u.exec(text.slice(lineStart, position));
        return position - (match ? match[0].length : 1);
    }
    if (position === lineEnd) return nextBoundary(text, position);
    const match = /^\s*(?:[\p{L}\p{N}_]+|[^\s\p{L}\p{N}_]+|\s+)/u.exec(text.slice(position, lineEnd));
    return position + (match ? match[0].length : 1);
}

export function createLiveView({
    root, now = Date.now, onChange = () => {}, onSelectionChange = () => {}, onReject = () => {}, onAnnounce = () => {}, onFailure = () => {},
    loadImage = null, drawImage = null, onPasteImage = null
} = {}) {
    const doc = root.ownerDocument;
    const win = doc.defaultView;
    const history = createHistory({ now });

    let lines = [""];
    let trailing = [""];
    let blocks = [classifyLine("", null).block];
    let fences = [null];
    let tables = [null];
    let nodes = [];
    let defaultEol = "\n";
    let textCache = null;
    let starts = null;
    let lastSelection = { start: 0, end: 0 };
    let activeNodes = [];
    let composing = false;
    let editable = true;
    let broken = false;
    let disposed = false;
    let enterKey = null;
    let plainPasteNext = false;
    let typography = false;

    const text = () => (textCache ??= lines.join("\n"));
    function ensureStarts() {
        if (starts) return starts;
        starts = new Array(lines.length + 1);
        starts[0] = 0;
        for (let index = 0; index < lines.length; index++) starts[index + 1] = starts[index] + lines[index].length + 1;
        return starts;
    }
    function lineOfOffset(offset) {
        const table = ensureStarts();
        let low = 0;
        let high = lines.length - 1;
        while (low < high) {
            const middle = (low + high + 1) >> 1;
            if (table[middle] <= offset) low = middle; else high = middle - 1;
        }
        return low;
    }
    const invalidate = () => { textCache = null; starts = null; };

    // --- Desenho -------------------------------------------------------------------------------------------------

    const textNode = value => doc.createTextNode(value);
    function span(className, value) {
        const element = doc.createElement("span");
        element.className = className;
        if (value) element.append(textNode(value));
        return element;
    }
    const marker = (parent, value) => { if (value) parent.append(span("pv-md-m", value)); };

    function appendNodes(parent, raw, list) {
        for (const node of list) {
            if (node.t === "text") { parent.append(textNode(raw.slice(node.s, node.e))); continue; }
            const element = doc.createElement("span");
            element.className = `pv-md-i pv-md-${node.t === "code" ? "icode" : node.t}`;
            element.pvStart = node.s;
            element.pvEnd = node.e;
            marker(element, raw.slice(node.open[0], node.open[1]));
            if (node.t === "code") element.append(textNode(raw.slice(node.open[1], node.close[0])));
            else appendNodes(element, raw, node.children);
            marker(element, raw.slice(node.close[0], node.close[1]));
            if (node.t === "link") { element.setAttribute("data-href", node.href); element.setAttribute("title", node.href); }
            parent.append(element);
        }
    }
    const appendInline = (parent, raw, from) => { if (raw.length > from) appendNodes(parent, raw, parseInlines(raw, from)); };

    /// Linha de tabela: as barras (e os espaços à volta) são marcadores escondidos; cada célula é um <span> de grelha.
    /// O texto da linha continua inteiro no DOM, por isso ler de volta nunca perde nada.
    function buildTableRow(raw, info) {
        const element = doc.createElement("div");
        const classes = ["pv-md-line", "pv-md-trow", `pv-md-t${info.role}`, `pv-md-cols-${info.cols}`];
        if (info.last) classes.push("pv-md-tlast");
        element.className = classes.join(" ");
        element.pvCells = [];
        if (info.role === "delim") {
            marker(element, raw);
            element.append(doc.createElement("br"));
            return element;
        }
        let at = 0;
        info.cells.forEach((cell, index) => {
            marker(element, raw.slice(at, cell.cs));
            const span = doc.createElement("span");
            span.className = `pv-md-cell pv-md-al-${info.align[index]}`;
            if (cell.ce > cell.cs) appendNodes(span, raw, parseInlines(raw, cell.cs, cell.ce));
            else span.append(doc.createElement("br"));
            element.append(span);
            element.pvCells.push(span);
            at = cell.ce;
        });
        marker(element, raw.slice(at));
        return element;
    }

    // Imagens: a referência fica no texto (marcador escondido) e a imagem decifrada é desenhada num <canvas>.
    const bitmaps = new Map();
    function paint(canvas, bitmap) {
        if (drawImage) { drawImage(canvas, bitmap); return; }
        canvas.width = bitmap.width;
        canvas.height = bitmap.height;
        canvas.getContext?.("2d")?.drawImage(bitmap, 0, 0);
    }
    function buildImageLine(raw, image) {
        const element = doc.createElement("div");
        element.className = "pv-md-line pv-md-paragraph pv-md-imageline";
        marker(element, raw);
        const canvas = doc.createElement("canvas");
        canvas.className = "pv-md-image";
        canvas.setAttribute("contenteditable", "false");
        canvas.setAttribute("role", "img");
        canvas.setAttribute("aria-label", image.alt || "Imagem");
        canvas.setAttribute("data-alt", image.alt || "Imagem");
        element.append(canvas);
        if (!bitmaps.has(image.id)) bitmaps.set(image.id, Promise.resolve().then(() => loadImage(image.id)));
        bitmaps.get(image.id).then(bitmap => { if (!disposed && bitmap) paint(canvas, bitmap); }, () => { bitmaps.delete(image.id); setClass(element, "is-missing", true); });
        return element;
    }
    function releaseImages() {
        for (const pending of bitmaps.values()) pending.then(bitmap => bitmap?.close?.(), () => {});
        bitmaps.clear();
    }

    function buildLine(block, info = null) {
        if (info) return buildTableRow(block.raw, info);
        const image = loadImage && block.kind === "paragraph" ? parseImageReference(block.raw) : null;
        if (image) return buildImageLine(block.raw, image);
        const element = doc.createElement("div");
        const classes = ["pv-md-line", `pv-md-${block.kind}`];
        const raw = block.raw;
        switch (block.kind) {
            case "blank":
                if (raw === "") element.append(doc.createElement("br")); else element.append(textNode(raw));
                break;
            case "code":
                if (raw === "") element.append(doc.createElement("br")); else element.append(textNode(raw));
                break;
            case "hr": case "fence": case "fence-close":
                marker(element, raw);
                element.append(doc.createElement("br"));
                if (block.kind === "fence") element.setAttribute("data-language", block.language || "text");
                break;
            case "heading":
                classes.push(`pv-md-h${block.level}`);
                marker(element, raw.slice(0, block.prefix));
                appendInline(element, raw, block.prefix);
                break;
            case "bullet": case "ordered": case "task": {
                if (block.indent > 0) classes.push(`pv-md-in${Math.min(6, Math.ceil(block.indent / 3))}`);
                marker(element, raw.slice(0, block.indent));
                if (block.kind === "task") {
                    const box = doc.createElement("span");
                    box.className = "pv-md-box";
                    box.setAttribute("contenteditable", "false");
                    box.setAttribute("role", "checkbox");
                    box.setAttribute("aria-checked", String(block.checked));
                    box.setAttribute("aria-label", "Tarefa");
                    box.addEventListener("mousedown", event => event.preventDefault());
                    if (block.checked) classes.push("is-done");
                    element.append(box);
                }
                // O número de uma lista numerada fica sempre à vista; os pontos e as caixas são desenhados por CSS.
                if (block.kind === "ordered") element.append(span("pv-md-m pv-md-keep", raw.slice(block.indent, block.prefix)));
                else marker(element, raw.slice(block.indent, block.prefix));
                appendInline(element, raw, block.prefix);
                break;
            }
            case "quote":
                classes.push(`pv-md-q${Math.min(block.depth, 4)}`);
                marker(element, raw.slice(0, block.prefix));
                appendInline(element, raw, block.prefix);
                break;
            default:
                appendInline(element, raw, 0);
                if (element.childNodes.length === 0) element.append(doc.createElement("br"));
        }
        element.className = classes.join(" ");
        return element;
    }

    function renderAll() {
        const fragment = doc.createDocumentFragment();
        activeNodes = [];
        nodes = blocks.map((block, index) => buildLine(block, tables[index]));
        for (const node of nodes) fragment.append(node);
        root.replaceChildren(fragment);
    }

    // --- Modelo ---------------------------------------------------------------------------------------------------

    function classifyAll(sourceLines) {
        const result = { blocks: new Array(sourceLines.length), fences: new Array(sourceLines.length) };
        let fence = null;
        for (let index = 0; index < sourceLines.length; index++) {
            const classified = classifyLine(sourceLines[index], fence);
            result.blocks[index] = classified.block;
            result.fences[index] = fence = classified.fence;
        }
        return result;
    }

    /// Troca o texto (LF) pelo novo, atualiza só as linhas diferentes e devolve o necessário para o DOM.
    function replaceText(value) {
        const next = value.split("\n");
        const oldLength = lines.length;
        const limit = Math.min(oldLength, next.length);
        let prefix = 0;
        while (prefix < limit && lines[prefix] === next[prefix]) prefix++;
        let suffix = 0;
        while (suffix < limit - prefix && lines[oldLength - 1 - suffix] === next[next.length - 1 - suffix]) suffix++;
        const oldMiddleEnd = oldLength - suffix;
        const newMiddleEnd = next.length - suffix;
        const newTrailing = trailing.slice(0, prefix);
        // O terminador de uma linha reescrita é o da linha antiga que ocupava o mesmo lugar (contando a partir do fim
        // do troço alterado); as linhas realmente novas usam o terminador dominante do documento.
        const oldCount = oldMiddleEnd - prefix;
        const newCount = newMiddleEnd - prefix;
        for (let index = 0; index < newCount; index++) {
            const fromEnd = newCount - 1 - index;
            newTrailing.push(fromEnd < oldCount ? trailing[oldMiddleEnd - 1 - fromEnd] : defaultEol);
        }
        newTrailing.push(...trailing.slice(oldMiddleEnd));
        for (let index = 0; index < newTrailing.length - 1; index++) if (newTrailing[index] === "") newTrailing[index] = defaultEol;
        newTrailing[newTrailing.length - 1] = "";

        const newBlocks = blocks.slice(0, prefix);
        const newFences = fences.slice(0, prefix);
        let fence = prefix > 0 ? fences[prefix - 1] : null;
        for (let index = prefix; index < newMiddleEnd; index++) {
            const classified = classifyLine(next[index], fence);
            newBlocks.push(classified.block);
            newFences.push(fence = classified.fence);
        }
        const reclassified = new Set();
        for (let old = oldMiddleEnd; old < oldLength; old++) {
            const before = old > 0 ? fences[old - 1] : null;
            if (sameFence(fence, before)) {
                newBlocks.push(...blocks.slice(old));
                newFences.push(...fences.slice(old));
                break;
            }
            const classified = classifyLine(lines[old], fence);
            if (classified.block.kind !== blocks[old].kind) reclassified.add(newBlocks.length);
            newBlocks.push(classified.block);
            newFences.push(fence = classified.fence);
        }

        const oldNodes = nodes;
        const oldBlock = blocks[prefix];
        const oldInfo = tables[prefix] ?? null;
        const newTables = [...tables.slice(0, prefix), ...new Array(newMiddleEnd - prefix).fill(null), ...tables.slice(oldMiddleEnd)];
        lines = next; trailing = newTrailing; blocks = newBlocks; fences = newFences;
        textCache = value; starts = null;
        tables = newTables;
        updateTables(prefix, newMiddleEnd, reclassified);
        return { prefix, oldMiddleEnd, newMiddleEnd, reclassified, oldNodes, oldBlock, oldInfo };
    }

    const tableKey = info => (info ? `${info.role}:${info.cols}:${info.align.join(",")}:${info.last}` : "");
    const computeAllTables = () => { tables = detectTables(lines, blocks.map(block => block.kind)); };

    /// Uma tabela depende das linhas vizinhas (o cabeçalho só o é se a linha seguinte for de alinhamento). Recalcula-se
    /// só a janela de linhas contíguas com «|» à volta do que mudou; as linhas fora do troço alterado cujo papel mudou
    /// entram em `reclassified` para serem redesenhadas.
    function updateTables(from, to, reclassified) {
        let low = from;
        let high = to;
        for (const index of reclassified) { low = Math.min(low, index); high = Math.max(high, index + 1); }
        while (low > 0 && lines[low - 1].includes("|")) low--;
        while (high < lines.length && lines[high].includes("|")) high++;
        if (high <= low) return;
        const infos = detectTables(lines.slice(low, high), blocks.slice(low, high).map(block => block.kind));
        for (let index = low; index < high; index++) {
            const info = infos[index - low];
            if ((index < from || index >= to) && tableKey(tables[index]) !== tableKey(info)) reclassified.add(index);
            tables[index] = info;
        }
    }

    /// Escrever texto simples numa linha não muda a estrutura do DOM: só o texto de um nó. Isto evita substituir
    /// nós (medido no Chromium: ~35 ms de layout numa nota de 10 000 linhas, contra ~0,6 ms a alterar só o texto).
    function patchTextInPlace(node, before, after) {
        if (!before || !after || before.kind !== after.kind || before.prefix !== after.prefix || before.indent !== after.indent || before.level !== after.level
            || before.checked !== after.checked || before.depth !== after.depth || before.raw.slice(0, before.prefix) !== after.raw.slice(0, after.prefix)) return false;
        if (!["paragraph", "heading", "bullet", "ordered", "task", "quote", "code"].includes(after.kind)) return false;
        if (loadImage && (parseImageReference(before.raw) || parseImageReference(after.raw))) return false;
        const oldContent = before.raw.slice(before.prefix);
        const newContent = after.raw.slice(after.prefix);
        if (oldContent === "" || newContent === "") return false;
        if (after.kind !== "code") {
            const plain = nodesOf => nodesOf.length === 1 && nodesOf[0].t === "text";
            if (!plain(parseInlines(before.raw, before.prefix)) || !plain(parseInlines(after.raw, after.prefix))) return false;
        }
        const text = node.lastChild;
        if (!text || !isText(text) || text.data !== oldContent) return false;
        text.data = newContent;
        return true;
    }

    function updateDom({ prefix, oldMiddleEnd, newMiddleEnd, reclassified, oldNodes, oldBlock, oldInfo }) {
        if (oldMiddleEnd - prefix === 1 && newMiddleEnd - prefix === 1 && reclassified.size === 0 && !oldInfo && !tables[prefix]
            && patchTextInPlace(oldNodes[prefix], oldBlock, blocks[prefix])) return;
        // Muitas linhas alteradas de uma vez (substituir tudo, desfazê-lo): redesenhar tudo num só fragmento é mais
        // barato do que milhares de inserções individuais.
        if (newMiddleEnd - prefix > 2000) { handle?.remove(); renderAll(); return; }
        const reference = oldNodes[oldMiddleEnd] ?? null;
        for (let index = prefix; index < oldMiddleEnd; index++) root.removeChild(oldNodes[index]);
        const created = [];
        for (let index = prefix; index < newMiddleEnd; index++) {
            const node = buildLine(blocks[index], tables[index]);
            root.insertBefore(node, reference);
            created.push(node);
        }
        const head = oldNodes.slice(0, prefix);
        const suffixNodes = oldNodes.slice(oldMiddleEnd);
        const offset = newMiddleEnd;
        for (const index of reclassified) {
            if (index >= prefix && index < newMiddleEnd) continue;
            const list = index < prefix ? head : suffixNodes;
            const at = index < prefix ? index : index - offset;
            const old = list[at];
            const fresh = buildLine(blocks[index], tables[index]);
            root.insertBefore(fresh, old);
            root.removeChild(old);
            list[at] = fresh;
        }
        nodes = [...head, ...created, ...suffixNodes];
    }

    // --- Seleção -------------------------------------------------------------------------------------------------

    function lineElementOf(node) {
        let at = node;
        while (at && at.parentNode !== root) at = at.parentNode;
        return at ?? null;
    }
    function withinOffset(block, target, offset) {
        let count = 0;
        let found = -1;
        const walk = node => {
            if (node === target) {
                if (isText(node)) found = count + Math.min(offset, node.data.length);
                else {
                    for (let index = 0; index < offset && index < node.childNodes.length; index++) count += domText(node.childNodes[index]).length;
                    found = count;
                }
                return true;
            }
            if (isText(node)) { count += node.data.length; return false; }
            for (const child of node.childNodes) if (walk(child)) return true;
            return false;
        };
        walk(block);
        return found < 0 ? 0 : found;
    }
    function domToOffset(node, offset) {
        const table = ensureStarts();
        if (node === root) return offset >= nodes.length ? table[lines.length] - 1 : table[offset];
        const element = lineElementOf(node);
        const index = element ? nodes.indexOf(element) : -1;
        if (index < 0) return null;
        return table[index] + Math.min(withinOffset(element, node, offset), lines[index].length);
    }
    function offsetToDom(offset) {
        const table = ensureStarts();
        const index = lineOfOffset(offset);
        let within = Math.min(offset - table[index], lines[index].length);
        let element = nodes[index];
        let count = 0;
        // Numa linha de tabela o cursor fica sempre dentro de uma célula (as barras estão escondidas): uma posição num
        // marcador vai para a célula mais próxima e uma célula vazia recebe o cursor no próprio <span>.
        const info = tables[index];
        if (info && info.role !== "delim" && element.pvCells?.length === info.cells.length) {
            let cell = info.cells.findIndex(item => within <= item.ce);
            if (cell < 0) cell = info.cells.length - 1;
            const target = info.cells[cell];
            if (target.ce === target.cs) return { node: element.pvCells[cell], offset: 0 };
            within = Math.min(Math.max(within, target.cs), target.ce) - target.cs;
            element = element.pvCells[cell];
        }
        let found = null;
        const walk = node => {
            if (isText(node)) {
                const length = node.data.length;
                if (length > 0 && within <= count + length) { found = { node, offset: within - count }; return true; }
                count += length;
                return false;
            }
            for (const child of node.childNodes) if (walk(child)) return true;
            return false;
        };
        walk(element);
        return found ?? { node: element, offset: 0 };
    }

    function readSelection() {
        const selection = win?.getSelection?.();
        if (!selection || selection.rangeCount === 0 || !selection.anchorNode) return null;
        if (!root.contains(selection.anchorNode) || !root.contains(selection.focusNode)) return null;
        const anchor = domToOffset(selection.anchorNode, selection.anchorOffset);
        const focus = domToOffset(selection.focusNode, selection.focusOffset);
        if (anchor === null || focus === null) return null;
        return { start: Math.min(anchor, focus), end: Math.max(anchor, focus) };
    }
    const currentSelection = () => readSelection() ?? lastSelection;

    /// `quiet`: só muda a seleção do modelo (p. ex. com o foco no painel de procura, para não o roubar).
    function writeSelection(start, end, quiet = false) {
        const length = text().length;
        const from = Math.max(0, Math.min(start, length));
        const to = Math.max(from, Math.min(end, length));
        lastSelection = { start: from, end: to };
        const selection = quiet ? null : win?.getSelection?.();
        if (selection?.setBaseAndExtent) {
            const a = offsetToDom(from);
            const b = from === to ? a : offsetToDom(to);
            try { selection.setBaseAndExtent(a.node, a.offset, b.node, b.offset); } catch { /* o nó pode já não existir; a posição fica em lastSelection */ }
        }
        refreshActive(lastSelection);
    }

    // --- Realce de procura (CSS Custom Highlight API: não toca no DOM nem em estilos em linha) --------------------

    const MAX_HIGHLIGHTS = 1000;
    function highlightRegistry() {
        const registry = win?.CSS?.highlights;
        return registry && typeof win.Highlight === "function" && typeof doc.createRange === "function" ? registry : null;
    }
    function rangeOf(start, end) {
        const a = offsetToDom(start);
        const b = offsetToDom(end);
        const range = doc.createRange();
        range.setStart(a.node, a.offset);
        range.setEnd(b.node, b.offset);
        return range;
    }
    /// Realça as ocorrências (no máximo MAX_HIGHLIGHTS à volta da atual) e a atual à parte. Sem suporte, não faz nada.
    function setHighlights(matches, current) {
        const registry = highlightRegistry();
        if (!registry) return false;
        try {
            const from = Math.max(0, Math.min(current - MAX_HIGHLIGHTS / 2, matches.length - MAX_HIGHLIGHTS));
            const all = new win.Highlight();
            for (let index = from; index < Math.min(matches.length, from + MAX_HIGHLIGHTS); index++) if (index !== current) all.add(rangeOf(matches[index].start, matches[index].end));
            registry.set("pv-find", all);
            const match = matches[current];
            if (match) registry.set("pv-find-current", new win.Highlight(rangeOf(match.start, match.end)));
            else registry.delete("pv-find-current");
            return true;
        } catch { clearHighlights(); return false; }
    }
    function clearHighlights() {
        const registry = highlightRegistry();
        registry?.delete("pv-find");
        registry?.delete("pv-find-current");
    }

    // --- Elemento ativo ------------------------------------------------------------------------------------------

    function deactivate(node) {
        setClass(node, "is-active", false);
        eachInline(node, inline => setClass(inline, "is-active", false));
    }
    function refreshActive(selection) {
        if (composing || broken || !selection) return;
        const wanted = new Map();
        const first = lineOfOffset(selection.start);
        const last = lineOfOffset(selection.end);
        if (last - first <= MAX_ACTIVE_LINES) {
            let from = first;
            let to = last;
            if (CODE_KINDS.has(blocks[from].kind)) { while (from > 0 && blocks[from].kind !== "fence") from--; }
            if (CODE_KINDS.has(blocks[to].kind)) { while (to < lines.length - 1 && blocks[to].kind !== "fence-close") to++; }
            if (to - from > MAX_ACTIVE_LINES) { from = first; to = last; }
            for (let index = from; index <= to; index++) wanted.set(index, nodes[index]);
        }
        const keep = new Set(wanted.values());
        for (const node of activeNodes) if (!keep.has(node)) deactivate(node);
        const table = ensureStarts();
        for (const [index, node] of wanted) {
            setClass(node, "is-active", true);
            const low = selection.start - table[index];
            const high = selection.end - table[index];
            eachInline(node, inline => setClass(inline, "is-active", low <= inline.pvEnd && high >= inline.pvStart));
        }
        activeNodes = [...keep];
    }

    // --- Pega de arrastar: uma só, na linha sob o ponteiro; sem texto; a alternativa de teclado é Alt+Shift+↑/↓.
    // Não acompanha o cursor e sai ao escrever: medido no Chromium (10 000 linhas), uma pega na linha onde se escreve
    // dobrava o custo de cada tecla (≈ 24 → 50 ms com layout forçado).

    let handle = null;
    let dragFrom = null;
    let dropTarget = null;
    function placeHandle(line) {
        if (!editable || !line) { handle?.remove(); return; }
        if (!handle) {
            handle = doc.createElement("span");
            handle.className = "pv-md-handle";
            handle.setAttribute("contenteditable", "false");
            handle.setAttribute("draggable", "true");
            handle.setAttribute("aria-hidden", "true");
            handle.setAttribute("title", t("Arrastar para mover (ou Alt+Shift+↑/↓)"));
            handle.addEventListener("dragstart", onHandleDragStart);
            handle.addEventListener("dragend", clearDrag);
        }
        if (handle.parentNode !== line) line.insertBefore(handle, line.firstChild);
    }
    function onHandleDragStart(event) {
        const index = nodes.indexOf(handle.parentNode);
        if (index < 0 || !editable) { event.preventDefault(); return; }
        dragFrom = index;
        try {
            event.dataTransfer?.setData("application/x-pocketvault-line", String(index));
            if (event.dataTransfer) event.dataTransfer.effectAllowed = "move";
        } catch { /* sem dataTransfer utilizável: o largar ainda funciona por dragFrom */ }
    }
    function clearDrag() {
        if (dropTarget) setClass(dropTarget, "pv-md-drop", false);
        dropTarget = null;
        dragFrom = null;
    }
    /// Linha de destino: antes da linha sob o ponteiro, ou depois dela se o ponteiro estiver na metade de baixo.
    function dropIndex(event) {
        const line = lineElementOf(event.target);
        const index = line ? nodes.indexOf(line) : -1;
        if (index < 0) return null;
        const rect = line.getBoundingClientRect?.();
        return rect && typeof event.clientY === "number" && event.clientY > rect.top + rect.height / 2 ? index + 1 : index;
    }
    function onMouseMove(event) {
        if (dragFrom !== null || composing) return;
        const line = lineElementOf(event.target);
        if (line && line !== root && line !== handle?.parentNode) placeHandle(line);
    }

    function onDragOver(event) {
        event.preventDefault();
        if (dragFrom === null) return;
        if (event.dataTransfer) event.dataTransfer.dropEffect = "move";
        const line = lineElementOf(event.target);
        if (line !== dropTarget) {
            if (dropTarget) setClass(dropTarget, "pv-md-drop", false);
            dropTarget = line && line !== root ? line : null;
            if (dropTarget) setClass(dropTarget, "pv-md-drop", true);
        }
    }
    function onDrop(event) {
        event.preventDefault();
        // Uma imagem largada de fora vai para quem a sabe guardar cifrada (diálogo com pré-visualização); texto e outros ficheiros continuam ignorados.
        if (dragFrom === null && editable && onPasteImage) {
            const dropped = [...(event.dataTransfer?.files ?? [])].find(item => /^image\//.test(item.type));
            if (dropped) { clearDrag(); onPasteImage(dropped); return; }
        }
        // Só se aceita o que começou na nossa pega.
        if (dragFrom === null || !editable) { clearDrag(); return; }
        const from = dragFrom;
        const to = dropIndex(event);
        clearDrag();
        if (to === null) return;
        const next = moveBlockTo(text(), from, to);
        if (next) commit(next, "other");
    }

    // --- Operações -----------------------------------------------------------------------------------------------

    const snapshot = () => { const selection = currentSelection(); return { value: text(), selectionStart: selection.start, selectionEnd: selection.end }; };

    /// Aplica um novo estado {value, selectionStart, selectionEnd}. `record` regista o passo no histórico.
    const modelSnapshot = () => ({ value: text(), selectionStart: lastSelection.start, selectionEnd: lastSelection.end });

    function commit(next, kind, record = true, quiet = false) {
        if (disposed) return false;
        const before = quiet ? modelSnapshot() : snapshot();
        if (next.value.length > MAX_NOTE_LENGTH) { onReject(); return false; }
        if (next.value === before.value) {
            writeSelection(next.selectionStart, next.selectionEnd, quiet);
            return false;
        }
        if (record) history.record(before, next, kind);
        const change = replaceText(next.value);
        let failure = null;
        try {
            updateDom(change);
            writeSelection(next.selectionStart, next.selectionEnd, quiet);
        } catch (error) { broken = true; failure = error; lastSelection = { start: next.selectionStart, end: next.selectionEnd }; }
        onChange(getMarkdown(), { kind });
        if (failure) onFailure(failure);
        return true;
    }

    function getMarkdown() { return joinLines(lines, trailing); }

    function setValue(markdown) {
        const parsed = splitLines(markdown);
        if (parsed.lines.length > MAX_LIVE_LINES) return false;
        releaseImages();
        lines = parsed.lines;
        trailing = [...parsed.eols, ""];
        defaultEol = parsed.eols[0] ?? "\n";
        const classified = classifyAll(lines);
        blocks = classified.blocks; fences = classified.fences;
        computeAllTables();
        invalidate();
        history.clear();
        activeNodes = [];
        lastSelection = { start: 0, end: 0 };
        broken = false;
        try { renderAll(); } catch (error) { broken = true; onFailure(error); }
        return true;
    }

    function rebuildFromDom(value, selection) {
        const next = value.split("\n");
        const parsed = classifyAll(next);
        // Linhas novas: conserva o terminador das que coincidem em posição e usa o dominante nas restantes.
        const newTrailing = next.map((_, index) => (index < next.length - 1 ? (trailing[index] || defaultEol) : ""));
        lines = next; trailing = newTrailing; blocks = parsed.blocks; fences = parsed.fences;
        computeAllTables();
        textCache = value; starts = null;
        renderAll();
        writeSelection(selection.start, selection.end);
    }

    function readDomLines() {
        const aligned = root.childNodes.length === nodes.length && nodes.every((node, index) => root.childNodes[index] === node);
        if (aligned) return { lines: nodes.map(domText), aligned };
        const out = [];
        const walk = parent => {
            for (const child of parent.childNodes) {
                if (isText(child)) out.push(child.data);
                else if (child.nodeType === 1) {
                    if (Array.prototype.some.call(child.childNodes, inner => inner.nodeType === 1 && inner.tagName === "DIV")) walk(child);
                    else out.push(domText(child));
                }
            }
        };
        walk(root);
        return { lines: out.length ? out : [""], aligned };
    }

    /// Lê o DOM de volta para o modelo quando o browser alterou algo que não interceptámos (fim de composição,
    /// corretor ortográfico, extensões). Nada se perde: o texto do DOM passa a ser o do modelo.
    function resyncFromDom() {
        if (disposed || composing) return false;
        const selection = readSelection() ?? lastSelection;
        const read = readDomLines();
        const value = read.lines.join("\n");
        if (value === text() && read.aligned) return false;
        if (value.length > MAX_NOTE_LENGTH) { onReject(); rebuildFromDom(text(), lastSelection); return false; }
        const before = { value: text(), selectionStart: lastSelection.start, selectionEnd: lastSelection.end };
        history.record(before, { value, selectionStart: selection.start, selectionEnd: selection.end }, "typing");
        let failure = null;
        try { rebuildFromDom(value, selection); } catch (error) { broken = true; failure = error; }
        onChange(getMarkdown(), { kind: "typing" });
        if (failure) onFailure(failure);
        return true;
    }

    function undo() {
        const result = history.undo(text());
        return result ? (commit(result, "other", false), true) : false;
    }
    function redo() {
        const result = history.redo(text());
        return result ? (commit(result, "other", false), true) : false;
    }

    function toggleTaskLine(index) {
        const value = toggleTaskAt(getMarkdown(), index);
        if (value === null) return false;
        const done = !blocks[index].checked;
        const selection = currentSelection();
        // toggleTaskAt trabalha no texto com os terminadores originais; o modelo interno é LF.
        const normalized = value.replace(/\r\n?/g, "\n");
        commit({ value: normalized, selectionStart: selection.start, selectionEnd: selection.end }, "other");
        onAnnounce(done ? "Tarefa concluída" : "Tarefa por concluir");
        return true;
    }

    // --- Eventos ---------------------------------------------------------------------------------------------------

    const replace = (selection, insert) => ({ value: text().slice(0, selection.start) + insert + text().slice(selection.end), selectionStart: selection.start + insert.length, selectionEnd: selection.start + insert.length });
    const deleting = (start, end) => ({ value: text().slice(0, start) + text().slice(end), selectionStart: start, selectionEnd: start });

    function targetRange(event) {
        try {
            const range = event.getTargetRanges?.()[0];
            if (!range) return null;
            const start = domToOffset(range.startContainer, range.startOffset);
            const end = domToOffset(range.endContainer, range.endOffset);
            return start === null || end === null ? null : { start: Math.min(start, end), end: Math.max(start, end) };
        } catch { return null; }
    }

    function plainData(event) {
        if (typeof event.data === "string") return event.data;
        try { return event.dataTransfer?.getData("text/plain") ?? ""; } catch { return ""; }
    }

    function onBeforeInput(event) {
        if (!editable || composing || event.isComposing) return;
        if (handle?.parentNode) handle.remove();
        const type = event.inputType;
        if (type === "insertCompositionText" || type === "deleteCompositionText" || type === "insertFromComposition") return;
        event.preventDefault();
        const selection = currentSelection();
        const value = text();
        switch (type) {
            case "insertText": case "insertReplacementText": {
                let data = plainData(event);
                if (data === "") return;
                if (inTableRow(selection)) data = cellText(data);
                const range = type === "insertReplacementText" ? targetRange(event) ?? selection : selection;
                const inserted = replace(range, data.replace(/\r\n?/g, "\n"));
                // Aspas/travessões tipográficos: só com a definição ligada (desligada por omissão) e nunca durante composição.
                const typed = typography && range.start === range.end && !inTableRow(selection) ? smartTypography(inserted, data) : null;
                if (typed) { commit(typed, "other"); return; }
                const ruled = data === " " ? applyInputRules(inserted) : null;
                commit(ruled ?? inserted, ruled || selection.start !== selection.end ? "other" : "typing");
                return;
            }
            case "insertParagraph": case "insertLineBreak": {
                // Em contenteditable="plaintext-only" o Enter chega como insertLineBreak (não há parágrafos): só Shift+Enter,
                // visto no keydown, é uma quebra simples; Enter (com ou sem keydown conhecido pelos testes) continua listas.
                const smart = type === "insertParagraph" || (enterKey !== null && !enterKey.shift);
                enterKey = null;
                if (inTableRow(selection) || tables[lineOfOffset(selection.start)]?.role === "delim") {
                    // Numa tabela uma célula é uma linha só: Enter vai para a linha seguinte (ou sai da tabela); Shift+Enter não faz nada.
                    const moved = smart ? tableEnter({ value, selectionStart: selection.end, selectionEnd: selection.end }) : null;
                    if (moved) commit(moved, "other");
                    return;
                }
                const next = smart ? smartEnter({ value, selectionStart: selection.start, selectionEnd: selection.end }) : replace(selection, "\n");
                commit(next, "other");
                return;
            }
            case "historyUndo": undo(); return;
            case "historyRedo": redo(); return;
            case "deleteContentBackward": case "deleteContentForward": case "deleteWordBackward": case "deleteWordForward":
            case "deleteSoftLineBackward": case "deleteSoftLineForward": case "deleteHardLineBackward": case "deleteHardLineForward": case "deleteByCut": {
                const backward = type.endsWith("Backward");
                const caretOnly = selection.start === selection.end;
                if (caretOnly && type === "deleteContentBackward") {
                    const marker = deleteMarkerBackspace({ value, selectionStart: selection.start, selectionEnd: selection.end });
                    if (marker) { commit(marker, "other"); return; }
                }
                let range = selection;
                if (caretOnly) {
                    range = targetRange(event);
                    if (!range || range.start === range.end) {
                        const at = selection.start;
                        const edge = type.includes("Word") ? wordBoundary(value, at, backward)
                            : type.includes("Line") ? (backward ? value.lastIndexOf("\n", at - 1) + 1 : (value.indexOf("\n", at) < 0 ? value.length : value.indexOf("\n", at)))
                                : backward ? previousBoundary(value, at) : nextBoundary(value, at);
                        range = { start: Math.min(at, edge), end: Math.max(at, edge) };
                    }
                }
                if (range.start === range.end) return;
                commit(deleting(range.start, range.end), caretOnly ? "delete" : "other");
                return;
            }
            default:
                // Formatação nativa, arrastar e largar, inserções de ligação…: o texto só muda pelos nossos comandos.
                return;
        }
    }

    function onInput(event) { if (!composing && !event.isComposing) resyncFromDom(); }
    function onKeyDown(event) {
        enterKey = event.key === "Enter" ? { shift: Boolean(event.shiftKey) } : null;
        // Ctrl+Shift+V (contrato comum com o Desktop): a colagem seguinte é sempre texto simples.
        plainPasteNext = (event.ctrlKey || event.metaKey) && event.shiftKey && !event.altKey && (event.code === "KeyV" || String(event.key).toLowerCase() === "v");
    }
    function onCompositionStart() { composing = true; }
    function onCompositionEnd() { composing = false; resyncFromDom(); refreshActive(readSelection() ?? lastSelection); }

    const read = (event, type) => { try { return event.clipboardData?.getData(type) ?? ""; } catch { return ""; } };
    /// O cursor (início e fim) está numa linha de tabela que não é a de alinhamento.
    function inTableRow(selection) {
        const line = lineOfOffset(selection.start);
        return line === lineOfOffset(selection.end) && tables[line] !== null && tables[line] !== undefined && tables[line].role !== "delim";
    }
    /// Texto para dentro de uma célula: uma linha só e barras escapadas (a estrutura muda-se pelo menu da tabela).
    const cellText = data => data.replace(/\r\n?|\n/g, " ").replace(/(^|[^\\])\|/g, "$1\\|").replace(/(^|[^\\])\|/g, "$1\\|");

    /// Colar: um URL sobre seleção cria a ligação; HTML com formatação reconhecida passa a Markdown (lista de
    /// permissão em markdown-paste-html.js, nunca inserido no DOM); de resto, ou com Ctrl+Shift+V, texto simples.
    function pastedImage(event) {
        try {
            for (const item of event.clipboardData?.items ?? []) if (item.kind === "file" && /^image\//.test(item.type)) return item.getAsFile();
        } catch { /* sem itens: só texto */ }
        return null;
    }

    function onPaste(event) {
        if (!editable) return;
        event.preventDefault();
        // Uma imagem colada (sem texto a acompanhar, p. ex. uma captura de ecrã) vai para quem a sabe guardar cifrada.
        const image = onPasteImage ? pastedImage(event) : null;
        if (image && read(event, "text/plain") === "") { onPasteImage(image); return; }
        const plainOnly = plainPasteNext;
        plainPasteNext = false;
        const plain = read(event, "text/plain");
        const selection = currentSelection();
        const state = { value: text(), selectionStart: selection.start, selectionEnd: selection.end };
        const linked = plain !== "" && selection.start !== selection.end ? pasteText(state, plain) : null;
        if (linked && linked.value !== replace(selection, plain.replace(/\r\n?/g, "\n")).value) { commit(linked, "other"); return; }
        if (inTableRow(selection)) {
            if (plain !== "") commit(replace(selection, cellText(plain)), "other");
            return;
        }
        const line = lineOfOffset(selection.start);
        const inCode = CODE_KINDS.has(blocks[line].kind);
        const choice = choosePaste({ html: plainOnly || inCode ? "" : read(event, "text/html"), plain, plainOnly, inCode });
        if (choice.text === "") return;
        commit(choice.rich ? replace(selection, choice.text) : pasteText(state, choice.text), "other");
    }
    function onCopy(event, cut) {
        const selection = readSelection();
        if (!selection || selection.start === selection.end) return;
        event.clipboardData?.setData("text/plain", text().slice(selection.start, selection.end));
        event.preventDefault();
        if (cut && editable) commit(deleting(selection.start, selection.end), "other");
    }
    const onCopyEvent = event => onCopy(event, false);
    const onCutEvent = event => onCopy(event, true);

    function onClick(event) {
        const target = event.target;
        const box = target?.closest?.(".pv-md-box");
        if (box) {
            const index = nodes.indexOf(lineElementOf(box));
            if (index >= 0 && editable) toggleTaskLine(index);
            return;
        }
        const link = target?.closest?.("[data-href]");
        if (link && (event.ctrlKey || event.metaKey)) {
            const href = safeHref(link.getAttribute("data-href"));
            if (href) win?.open?.(href, "_blank", "noopener,noreferrer");
        }
    }

    function handleSelectionChange() {
        if (composing || disposed) return;
        const selection = readSelection();
        if (!selection) return;
        lastSelection = selection;
        refreshActive(selection);
        onSelectionChange(selection);
    }
    function onBlur() { if (composing) { composing = false; resyncFromDom(); } }

    root.addEventListener("beforeinput", onBeforeInput);
    root.addEventListener("input", onInput);
    root.addEventListener("keydown", onKeyDown);
    root.addEventListener("compositionstart", onCompositionStart);
    root.addEventListener("compositionend", onCompositionEnd);
    root.addEventListener("paste", onPaste);
    root.addEventListener("copy", onCopyEvent);
    root.addEventListener("cut", onCutEvent);
    root.addEventListener("dragover", onDragOver);
    root.addEventListener("mousemove", onMouseMove);
    root.addEventListener("drop", onDrop);
    root.addEventListener("click", onClick);
    root.addEventListener("blur", onBlur);
    doc.addEventListener("selectionchange", handleSelectionChange);

    return {
        setValue,
        getMarkdown,
        getState: snapshot,
        applyState: (state, kind = "other", { quiet = false } = {}) => commit(state, kind, true, quiet),
        getModelState: modelSnapshot,
        setTypography(on) { typography = Boolean(on); },
        setSelectionQuiet: (start, end = start) => writeSelection(start, end, true),
        scrollToOffset(offset) { nodes[lineOfOffset(Math.max(0, Math.min(offset, text().length)))]?.scrollIntoView?.({ block: "nearest" }); },
        setHighlights,
        clearHighlights,
        replaceFromRaw: (value, selection = { start: 0, end: 0 }) => commit({ value: value.replace(/\r\n?/g, "\n"), selectionStart: selection.start, selectionEnd: selection.end }, "other"),
        setSelection: (start, end = start) => writeSelection(start, end),
        undo, redo,
        canUndo: () => history.canUndo(),
        canRedo: () => history.canRedo(),
        clearHistory: () => history.clear(),
        toggleTaskLine,
        lineIndexAtSelection: () => lineOfOffset(currentSelection().start),
        setEditable(value) {
            editable = Boolean(value);
            root.setAttribute("contenteditable", editable ? "plaintext-only" : "false");
            // Browsers sem plaintext-only tratam o valor como inválido (não editável): recua para «true».
            if (editable && root.contentEditable !== undefined && root.contentEditable !== "plaintext-only") root.setAttribute("contenteditable", "true");
            if (editable) root.removeAttribute("aria-disabled"); else root.setAttribute("aria-disabled", "true");
        },
        isBroken: () => broken,
        focus() { root.focus?.(); },
        dispose() {
            disposed = true;
            clearHighlights();
            releaseImages();
            doc.removeEventListener("selectionchange", handleSelectionChange);
            for (const [type, handler] of [["beforeinput", onBeforeInput], ["input", onInput], ["keydown", onKeyDown], ["compositionstart", onCompositionStart], ["compositionend", onCompositionEnd], ["paste", onPaste], ["copy", onCopyEvent], ["cut", onCutEvent], ["dragover", onDragOver], ["drop", onDrop], ["mousemove", onMouseMove], ["click", onClick], ["blur", onBlur]])
                root.removeEventListener(type, handler);
            root.replaceChildren();
            lines = [""]; trailing = [""]; blocks = [classifyLine("", null).block]; fences = [null]; tables = [null]; nodes = []; invalidate(); history.clear();
        }
    };
}
