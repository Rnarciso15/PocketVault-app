// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Editor de notas do cofre Web (Markdown em texto simples, ADR-0028 intocado).
//
// Duas metades:
//  - Leitura: parseMarkdown/renderMarkdownPreview/safeLink desenham o painel de leitura de uma nota com DOM seguro
//    (createElement/textContent; sem HTML inserido; só http, https e mailto).
//  - Escrita: createMarkdownNoteEditor liga o editor «ao vivo» de um só painel (ui/markdown-live-view.js), a barra de
//    formatação, os atalhos e o modo «Ver Markdown» (textarea simples = rede de segurança) ao cofre.
// Desenho e riscos: docs/markdown-editor-usability-2026-11-11.md.
import { t, tf } from "../i18n/i18n.js";
import { blockStateAt, indentLines, insertCodeBlock, insertLink, insertRule, isInlineActive, setHeading, toggleBlock, toggleInline } from "../ui/markdown-editing.js";
import { MAX_LIVE_LINES, createLiveView, isLiveEditingSupported } from "../ui/markdown-live-view.js";
import { createFindPanel } from "../ui/markdown-find-panel.js";
import { duplicateLines, moveBlock } from "../ui/markdown-move.js";
import { openConfirmDialog, openImageDialog, openLinkDialog, openShortcutsDialog } from "../ui/markdown-dialogs.js";
import { applyLinkEdit, linkAt, normalizeLinkUrl } from "../ui/markdown-extras.js";
import { exportFileName, imageIdsOf, noteToHtml } from "./markdown-note-export.js";
import { browserImageCodec, insertImageReference, prepareImage } from "../ui/markdown-images.js";
import { alignColumn, deleteColumn, deleteRow, insertColumn, insertRow, insertTable, moveCell, splitRow, tableAt } from "../ui/markdown-table.js";

const LANGUAGES = new Set(["text", "csharp", "kql", "sql", "json", "xml", "javascript", "powershell"]);

export function safeLink(value) {
    try {
        const url = new URL(value);
        return !url.username && !url.password && (url.protocol === "https:" || url.protocol === "http:" || url.protocol === "mailto:") ? url.href : null;
    } catch { return null; }
}

function parseInlines(value) {
    const nodes = [];
    const length = value.length;
    const next = {
        star: new Int32Array(length + 1), underscore: new Int32Array(length + 1), tick: new Int32Array(length + 1),
        doubleStar: new Int32Array(length + 1), doubleUnderscore: new Int32Array(length + 1),
        bracket: new Int32Array(length + 1), parenthesis: new Int32Array(length + 1)
    };
    for (const positions of Object.values(next)) positions[length] = -1;
    let star = -1, underscore = -1, tick = -1, doubleStar = -1, doubleUnderscore = -1, bracket = -1, parenthesis = -1;
    for (let i = length - 1; i >= 0; i--) {
        if (value[i] === "*" && value[i + 1] !== "*" && value[i - 1] !== "*") star = i;
        if (value[i] === "_" && value[i + 1] !== "_" && value[i - 1] !== "_") underscore = i;
        if (value[i] === "`") tick = i;
        if (value[i] === "*" && value[i + 1] === "*") doubleStar = i;
        if (value[i] === "_" && value[i + 1] === "_") doubleUnderscore = i;
        if (value[i] === "]") bracket = i;
        if (value[i] === ")") parenthesis = i;
        next.star[i] = star; next.underscore[i] = underscore; next.tick[i] = tick;
        next.doubleStar[i] = doubleStar; next.doubleUnderscore[i] = doubleUnderscore;
        next.bracket[i] = bracket; next.parenthesis[i] = parenthesis;
    }
    let index = 0;
    let text = "";
    const flush = () => { if (text) { nodes.push({ type: "text", text }); text = ""; } };
    while (index < value.length) {
        const linkEnd = value[index] === "[" ? next.bracket[index + 1] : -1;
        const linkClose = linkEnd >= 0 && value[linkEnd + 1] === "(" ? next.parenthesis[linkEnd + 2] : -1;
        if (linkEnd > index + 1 && linkClose > linkEnd + 2) {
            const href = safeLink(value.slice(linkEnd + 2, linkClose));
            if (href) {
                flush();
                nodes.push({ type: "link", text: value.slice(index + 1, linkEnd), href });
                index = linkClose + 1;
                continue;
            }
        }
        const marker = value.startsWith("**", index) ? { value: "**", end: next.doubleStar[index + 2], type: "strong" }
            : value.startsWith("__", index) ? { value: "__", end: next.doubleUnderscore[index + 2], type: "strong" }
                : value[index] === "*" ? { value: "*", end: next.star[index + 1], type: "em" }
                    : value[index] === "_" ? { value: "_", end: next.underscore[index + 1], type: "em" }
                        : value[index] === "`" ? { value: "`", end: next.tick[index + 1], type: "code" } : null;
        if (marker && marker.end > index + marker.value.length) {
                flush();
                const content = value.slice(index + marker.value.length, marker.end);
                nodes.push({ type: marker.type, text: content });
                index = marker.end + marker.value.length;
                continue;
        }
        if (value[index] === "\n") { flush(); nodes.push({ type: "break" }); index++; continue; }
        text += value[index++];
    }
    flush();
    return nodes;
}

/// Tabela GFM a começar na linha `index` (cabeçalho + alinhamento + linhas com o mesmo número de colunas), ou null.
function readTable(lines, index) {
    const head = lines[index].includes("|") ? splitRow(lines[index]) : null;
    const delimiterLine = lines[index + 1] ?? "";
    const delimiter = head && delimiterLine.includes("|") ? splitRow(delimiterLine) : null;
    if (!head || !delimiter || head.length !== delimiter.length || head.length > 12
        || !delimiter.every(cell => /^:?-+:?$/.test(delimiterLine.slice(cell.cs, cell.ce)))) return null;
    const cellsOf = (line, cells) => cells.map(cell => line.slice(cell.cs, cell.ce));
    const align = delimiter.map(cell => {
        const token = delimiterLine.slice(cell.cs, cell.ce);
        const left = token.startsWith(":");
        const right = token.endsWith(":") && token.length > 1;
        return left && right ? "center" : left ? "left" : right ? "right" : "none";
    });
    const rows = [];
    let end = index + 2;
    while (end < lines.length && lines[end].includes("|") && !/^\s*```/.test(lines[end])) {
        const cells = splitRow(lines[end]);
        if (cells.length !== head.length) return null;
        rows.push(cellsOf(lines[end], cells));
        end++;
    }
    return { block: { type: "table", align, head: cellsOf(lines[index], head).map(parseInlines), rows: rows.map(row => row.map(parseInlines)) }, end };
}

function isBlockStart(line) {
    return /^\s*```/.test(line) || /^ {0,3}#{1,6}\s/.test(line)
        || /^\s*-\s+\[[ xX]\]\s/.test(line) || /^\s*[-*]\s/.test(line)
        || /^\s*\d+\.\s/.test(line) || /^\s*>/.test(line)
        || /^\s*(?:---+|___+|\*\*\*+)\s*$/.test(line);
}

export function parseMarkdown(markdown) {
    const lines = String(markdown ?? "").split(/\r\n|\r|\n/);
    const blocks = [];
    let index = 0;
    while (index < lines.length) {
        const line = lines[index];
        if (!line.trim()) { index++; continue; }
        const fence = /^\s*```\s*([\w#+.-]*)\s*$/.exec(line);
        if (fence) {
            const language = LANGUAGES.has(fence[1].toLowerCase()) ? fence[1].toLowerCase() : "text";
            const code = [];
            index++;
            while (index < lines.length && !/^\s*```/.test(lines[index])) code.push(lines[index++]);
            if (index < lines.length) index++;
            blocks.push({ type: "code", language, text: code.join("\n") });
            continue;
        }
        const image = /^\s*!\[([^\]\n]{0,300})\]\(pv-doc:([0-9a-f]{32})\)\s*$/.exec(line);
        if (image) { blocks.push({ type: "image", alt: image[1], id: image[2] }); index++; continue; }
        const table = readTable(lines, index);
        if (table) { blocks.push(table.block); index = table.end; continue; }
        const heading = /^ {0,3}(#{1,6})\s+(.*)$/.exec(line);
        if (heading) { blocks.push({ type: "heading", level: heading[1].length, inlines: parseInlines(heading[2]) }); index++; continue; }
        const task = /^\s*-\s+\[([ xX])\]\s+(.*)$/.exec(line);
        if (task) { blocks.push({ type: "task", checked: task[1].toLowerCase() === "x", inlines: parseInlines(task[2]) }); index++; continue; }
        const bullet = /^\s*[-*]\s+(.*)$/.exec(line);
        if (bullet) { blocks.push({ type: "bullet", inlines: parseInlines(bullet[1]) }); index++; continue; }
        const ordered = /^\s*\d+\.\s+(.*)$/.exec(line);
        if (ordered) { blocks.push({ type: "ordered", inlines: parseInlines(ordered[1]) }); index++; continue; }
        const quote = /^\s*>\s?(.*)$/.exec(line);
        if (quote) { blocks.push({ type: "quote", inlines: parseInlines(quote[1]) }); index++; continue; }
        if (/^\s*(?:---+|___+|\*\*\*+)\s*$/.test(line)) { blocks.push({ type: "rule" }); index++; continue; }
        const paragraph = [line];
        index++;
        while (index < lines.length && lines[index].trim() && !isBlockStart(lines[index])) paragraph.push(lines[index++]);
        blocks.push({ type: "paragraph", inlines: parseInlines(paragraph.join("\n")) });
    }
    return blocks;
}

export function renderMarkdownPreview(container, markdown, documentRef = container.ownerDocument) {
    const fragment = documentRef.createDocumentFragment();
    for (const block of parseMarkdown(markdown)) {
        let element;
        switch (block.type) {
            case "heading": element = documentRef.createElement(`h${block.level}`); appendInlines(element, block.inlines, documentRef); break;
            case "bullet": element = documentRef.createElement("ul"); appendListItem(element, block.inlines, documentRef); break;
            case "ordered": element = documentRef.createElement("ol"); appendListItem(element, block.inlines, documentRef); break;
            case "task": {
                element = documentRef.createElement("div"); element.className = "pv-markdown-task";
                const checkbox = documentRef.createElement("input"); checkbox.type = "checkbox"; checkbox.disabled = true;
                checkbox.checked = block.checked; checkbox.setAttribute("aria-label", block.checked ? "Tarefa concluída" : "Tarefa por concluir");
                element.append(checkbox); appendInlines(element, block.inlines, documentRef); break;
            }
            case "quote": element = documentRef.createElement("blockquote"); appendInlines(element, block.inlines, documentRef); break;
            case "code": {
                element = documentRef.createElement("figure"); element.className = "pv-markdown-code";
                const label = documentRef.createElement("figcaption"); label.textContent = block.language;
                const pre = documentRef.createElement("pre"); const code = documentRef.createElement("code");
                code.textContent = block.text; pre.append(code); element.append(label, pre); break;
            }
            case "rule": element = documentRef.createElement("hr"); break;
            case "image": {
                // A imagem vive cifrada como documento; aqui fica só o lugar (data-pv-doc) e o texto alternativo.
                element = documentRef.createElement("figure");
                element.className = "pv-markdown-image";
                element.setAttribute("data-pv-doc", block.id);
                const caption = documentRef.createElement("figcaption");
                caption.textContent = block.alt || t("Imagem sem descrição");
                element.append(caption);
                break;
            }
            case "table": {
                element = documentRef.createElement("table");
                element.className = "pv-markdown-table";
                const row = (cells, tag) => {
                    const tr = documentRef.createElement("tr");
                    cells.forEach((inlines, column) => {
                        const cell = documentRef.createElement(tag);
                        cell.className = `pv-markdown-al-${block.align[column]}`;
                        appendInlines(cell, inlines, documentRef);
                        tr.append(cell);
                    });
                    return tr;
                };
                const head = documentRef.createElement("thead");
                head.append(row(block.head, "th"));
                const body = documentRef.createElement("tbody");
                for (const cells of block.rows) body.append(row(cells, "td"));
                element.append(head, body);
                break;
            }
            default: element = documentRef.createElement("p"); appendInlines(element, block.inlines, documentRef); break;
        }
        fragment.append(element);
    }
    container.replaceChildren(fragment);
}

function appendListItem(list, inlines, documentRef) {
    const item = documentRef.createElement("li"); appendInlines(item, inlines, documentRef); list.append(item);
}

function appendInlines(parent, inlines, documentRef) {
    for (const inline of inlines) {
        if (inline.type === "break") { parent.append(documentRef.createElement("br")); continue; }
        const tag = inline.type === "strong" ? "strong" : inline.type === "em" ? "em" : inline.type === "code" ? "code" : inline.type === "link" ? "a" : null;
        const node = tag ? documentRef.createElement(tag) : documentRef.createTextNode(inline.text);
        if (tag) {
            node.textContent = inline.text;
            if (inline.type === "link") { node.href = inline.href; node.target = "_blank"; node.rel = "noopener noreferrer"; }
        }
        parent.append(node);
    }
}

// --- Atalhos e estatísticas (puros) ---------------------------------------------------------------------------------------

/// Atalho de teclado -> comando, ou null. Ctrl/Cmd+Alt+dígito usa event.key (em teclados com AltGr, p. ex. PT-PT, AltGr+2 escreve «@»
/// e a tecla produzida não é «2»); por isso nenhum atalho usa Ctrl+Alt. Com Shift os dígitos são lidos por event.code porque a tecla muda com o teclado.
export function shortcutFor(event) {
    if (event.isComposing || event.keyCode === 229) return null;
    const modifier = event.ctrlKey || event.metaKey;
    const code = event.code ?? "";
    const name = String(event.key ?? "").toLowerCase();
    // Contrato comum com o Desktop (docs/markdown-editor-shortcuts-2026-11-11.md).
    if (event.key === "F3" && !modifier && !event.altKey) return { command: event.shiftKey ? "find-previous" : "find-next" };
    if (event.altKey && event.shiftKey && !modifier) {
        if (code === "KeyM") return { command: "raw" };
        if (event.key === "ArrowUp") return { command: "move-up" };
        if (event.key === "ArrowDown") return { command: "move-down" };
        return null;
    }
    if (!modifier) return null;
    // Ctrl/Cmd+Alt nunca é atalho: AltGr é Ctrl+Alt no teclado português e escreve @, £, {, } (decisão do proprietário, 2026-11-17).
    if (event.altKey) return null;
    if (event.shiftKey) {
        if (name === "x") return { command: "strike" };
        if (name === "z") return { command: "redo" };
        if (code === "KeyD" || name === "d") return { command: "duplicate" };
        const digit = /^Digit([1-9])$/.exec(code)?.[1];
        if (digit && Number(digit) <= 6) return { command: "heading", level: Number(digit) };
        if (digit === "7") return { command: "ordered" };
        if (digit === "8") return { command: "bullet" };
        if (digit === "9") return { command: "task" };
        if (code === "Period") return { command: "quote" };
        return null;
    }
    // Ctrl+/: a tecla física (event.code «Slash») funciona em qualquer disposição; no teclado PT escreve «-».
    if (code === "Slash" || event.key === "/") return { command: "shortcuts" };
    switch (name) {
        case "f": return { command: "find" };
        case "h": return { command: "replace" };
        case "b": return { command: "bold" };
        case "i": return { command: "italic" };
        case "k": return { command: "link" };
        case "e": return { command: "inline-code" };
        case "z": return { command: "undo" };
        case "y": return { command: "redo" };
        default: return null;
    }
}

const WORD = /[\p{L}\p{N}]+(?:['’-][\p{L}\p{N}]+)*/gu;

/// «N palavras · M caracteres» (pontos de código, não unidades UTF-16).
export function countStats(text) {
    let words = 0;
    WORD.lastIndex = 0;
    while (WORD.exec(text) !== null) words++;
    let characters = 0;
    for (const _ of text) characters++;
    return `${words} ${words === 1 ? "palavra" : "palavras"} · ${characters} ${characters === 1 ? "caractere" : "caracteres"}`;
}

// --- O editor ------------------------------------------------------------------------------------------------------------------

const TOGGLES = Object.freeze({
    bold: state => toggleInline(state, "**"),
    italic: state => toggleInline(state, "*"),
    strike: state => toggleInline(state, "~~"),
    "inline-code": state => toggleInline(state, "`"),
    bullet: state => toggleBlock(state, "bullet"),
    ordered: state => toggleBlock(state, "ordered"),
    task: state => toggleBlock(state, "task"),
    quote: state => toggleBlock(state, "quote"),
    link: state => insertLink(state),
    rule: state => insertRule(state),
    "move-up": state => moveBlock(state, -1),
    "move-down": state => moveBlock(state, 1),
    duplicate: state => duplicateLines(state)
});

const ZOOM_LEVELS = Object.freeze([80, 90, 100, 110, 120, 130, 140, 150, 160]);
/// Comandos de vista: funcionam também em Markdown cru.
const VIEW_COMMANDS = new Set(["zoom-in", "zoom-out", "focus-mode", "shortcuts", "typography", "export-html"]);

const TABLE_ACTIONS = Object.freeze({
    insert: state => insertTable(state),
    "row-above": state => insertRow(state, false),
    "row-below": state => insertRow(state, true),
    "col-left": state => insertColumn(state, false),
    "col-right": state => insertColumn(state, true),
    "delete-row": state => deleteRow(state),
    "delete-col": state => deleteColumn(state),
    "align-left": state => alignColumn(state, "left"),
    "align-center": state => alignColumn(state, "center"),
    "align-right": state => alignColumn(state, "right"),
    "align-none": state => alignColumn(state, "none")
});

/// «Linha 2, coluna 3» para a célula do cursor (a linha de alinhamento não conta).
function cellPosition(state) {
    const table = tableAt(state.value, state.selectionStart);
    return table ? `Linha ${table.row === 0 ? 1 : table.row}, coluna ${table.col + 1}` : null;
}

/// Liga a barra de formatação, os atalhos, o modo «Ver Markdown» e a textarea de segurança ao editor ao vivo.
/// A textarea é o plano B: sem suporte do browser, com uma nota grande demais ou depois de um erro de desenho, o texto
/// segue intacto nela. `getValue()` devolve sempre o Markdown completo (com os fins de linha originais no modo ao vivo).
export function createMarkdownNoteEditor({
    textarea, live = null, toolbar, announceElement = null, statsElement = null, overflowStatus = null,
    languageSelect = null, headingSelect = null, tableSelect = null, find = null, dialogContainer = null, focusRoot = null, preferences = null,
    getTitle = () => "", saveFile = null, imageStore = null, imageCodec = null, imagesUnavailableReason = null,
    onChange = () => {}, onModeChange = () => {}
}) {
    const doc = textarea.ownerDocument;
    const supported = live !== null && isLiveEditingSupported(doc.defaultView, live);
    let rawMode = true;
    let disabled = false;
    let view = null;

    const commandButtons = () => [...(toolbar.querySelectorAll?.("[data-markdown-command]") ?? [])];
    const nameOf = button => button.getAttribute("data-markdown-command");
    const announce = message => {
        if (!announceElement) return;
        announceElement.textContent = "";
        Promise.resolve().then(() => { announceElement.textContent = message; });
    };
    // Contar palavras é O(tamanho da nota): em notas grandes só se atualiza depois de uma pausa na escrita.
    let statsTimer = null;
    const updateStats = value => {
        if (!statsElement) return;
        if (statsTimer !== null) { clearTimeout(statsTimer); statsTimer = null; }
        if (value.length < 20000) { statsElement.textContent = countStats(value); return; }
        statsTimer = setTimeout(() => { statsTimer = null; statsElement.textContent = countStats(value); }, 200);
    };

    function updateToolbarOverflow() {
        if (!overflowStatus) return;
        const overflows = toolbar.scrollWidth > toolbar.clientWidth + 1;
        const hasPrevious = toolbar.scrollLeft > 1;
        const hasNext = toolbar.scrollLeft + toolbar.clientWidth < toolbar.scrollWidth - 1;
        overflowStatus.hidden = !overflows;
        overflowStatus.textContent = hasPrevious && hasNext
            ? t("← Desliza para rever ou ver mais comandos →")
            : hasPrevious ? "← Desliza para rever comandos" : t("Desliza para ver mais comandos →");
    }

    function applyMode() {
        textarea.hidden = !rawMode;
        if (live) live.hidden = rawMode;
        for (const button of commandButtons()) {
            const name = nameOf(button);
            if (name === "raw") {
                button.disabled = view === null || disabled;
                button.setAttribute("aria-pressed", String(rawMode));
            } else if (name === "undo") button.disabled = rawMode || disabled || !view?.canUndo();
            else if (name === "redo") button.disabled = rawMode || disabled || !view?.canRedo();
            else if (VIEW_COMMANDS.has(name)) button.disabled = disabled;
            else button.disabled = rawMode || disabled;
        }
        for (const button of commandButtons()) {
            const name = nameOf(button);
            if (name === "focus-mode") button.setAttribute("aria-pressed", String(focusMode));
            else if (name === "typography") button.setAttribute("aria-pressed", String(typography));
        }
        // Sem armazenamento de imagens (cofre local sem conta) o comando fica desativado; a explicação (descrição e dica)
        // é posta pela página, porque o nome acessível dos comandos nunca é reescrito aqui.
        if (!imageStore) for (const button of commandButtons()) if (nameOf(button) === "image") button.disabled = true;
        for (const select of [headingSelect, languageSelect, tableSelect]) if (select) select.disabled = rawMode || disabled;
        const win = doc.defaultView;
        if (win?.requestAnimationFrame) win.requestAnimationFrame(updateToolbarOverflow); else updateToolbarOverflow();
    }

    function refreshToolbar() {
        if (rawMode || !view) { applyMode(); return; }
        const state = view.getState();
        const block = blockStateAt(state);
        const pressed = {
            bold: isInlineActive(state, "**"), italic: isInlineActive(state, "*"), strike: isInlineActive(state, "~~"), "inline-code": isInlineActive(state, "`"),
            bullet: block.list === "bullet", ordered: block.list === "ordered", task: block.list === "task", quote: block.quote
        };
        for (const button of commandButtons()) {
            const name = nameOf(button);
            if (name in pressed) button.setAttribute("aria-pressed", String(pressed[name]));
            else if (name === "undo") button.disabled = disabled || !view.canUndo();
            else if (name === "redo") button.disabled = disabled || !view.canRedo();
        }
        if (headingSelect) headingSelect.value = block.heading ? String(block.heading) : "";
    }

    let findPanel = null;
    function handleLiveChange(value) {
        updateStats(value);
        findPanel?.refresh();
        // O estado da barra (aria-pressed, desfazer/refazer) é atualizado no selectionchange que a escrita provoca e depois
        // de cada comando; recalculá-lo aqui custaria O(tamanho da nota) a cada tecla.
        onChange(value);
    }

    function fallbackToRaw() {
        textarea.value = view.getMarkdown();
        rawMode = true;
        applyMode();
        announce(t("O editor ao vivo foi desligado por um erro. A nota continua intacta em Markdown cru."));
        onModeChange(true);
    }

    if (supported) {
        view = createLiveView({
            root: live, onChange: handleLiveChange, onSelectionChange: refreshToolbar, onAnnounce: announce, onFailure: fallbackToRaw,
            loadImage: imageStore ? id => imageStore.read(id).then(blob => doc.defaultView.createImageBitmap(blob)) : null,
            onPasteImage: imageStore ? file => { if (dialogContainer) openImageFlow(file); else insertImageFile(file); } : imagesUnavailableReason ? () => announce(imagesUnavailableReason) : null,
            onReject: () => announce(t("Limite de 256 KiB atingido: a alteração não foi aplicada."))
        });
        view.setEditable(true);
        if (find) {
            // O painel fala com o modelo, não com a seleção do DOM: o foco fica no painel enquanto se procura.
            findPanel = createFindPanel({
                doc, ...find, announce,
                host: {
                    getState: () => view.getModelState(),
                    apply(next) { const changed = view.applyState(next, "other", { quiet: true }); refreshToolbar(); return changed; },
                    select(start, end) { view.setSelectionQuiet(start, end); view.scrollToOffset(start); },
                    focusEditor() { const state = view.getModelState(); view.focus(); view.setSelection(state.selectionStart, state.selectionEnd); refreshToolbar(); },
                    highlight: (matches, current) => view.setHighlights(matches, current),
                    clearHighlight: () => view.clearHighlights()
                }
            });
        }
    }

    function enterRaw() {
        if (!view) return;
        const state = view.getState();
        textarea.value = view.getMarkdown();
        rawMode = true;
        applyMode();
        textarea.focus();
        textarea.setSelectionRange(state.selectionStart, state.selectionEnd);
        announce(t("Markdown cru ativado: está a editar o texto simples da nota."));
        onModeChange(true);
    }

    function leaveRaw() {
        if (!view) return;
        const value = textarea.value;
        const start = textarea.selectionStart ?? 0;
        const end = textarea.selectionEnd ?? start;
        if (value.split(/\r\n|\r|\n/).length > MAX_LIVE_LINES) { announce(t("A nota é demasiado longa para o modo ao vivo; fica em Markdown cru.")); return; }
        if (view.isBroken()) view.setValue(value); else view.replaceFromRaw(value, { start, end });
        rawMode = false;
        applyMode();
        view.focus();
        view.setSelection(start, end);
        refreshToolbar();
        announce(t("Modo ao vivo ativado: o Markdown é aplicado enquanto escreve."));
        onModeChange(false);
    }

    const toggleRaw = () => (rawMode ? leaveRaw() : enterRaw());

    // --- Vista: zoom do texto, modo de foco e aspas tipográficas; preferências locais não sensíveis -------
    const readPreference = key => { try { return preferences?.get(key) ?? null; } catch { return null; } };
    const writePreference = (key, value) => { try { preferences?.set(key, value); } catch { /* sem armazenamento: fica só nesta sessão */ } };
    let zoom = ZOOM_LEVELS.includes(Number(readPreference("pv.notes.zoom"))) ? Number(readPreference("pv.notes.zoom")) : 100;
    let focusMode = false;
    let typography = readPreference("pv.notes.typography") === "on";
    function applyZoom() {
        for (const element of [live, textarea]) {
            if (!element) continue;
            const kept = (element.className ? element.className.split(" ") : []).filter(name => name && !/^pv-md-zoom-\d+$/.test(name));
            if (zoom !== 100) kept.push(`pv-md-zoom-${zoom}`);
            element.className = kept.join(" ");
        }
    }
    function stepZoom(direction) {
        const next = ZOOM_LEVELS[Math.max(0, Math.min(ZOOM_LEVELS.length - 1, ZOOM_LEVELS.indexOf(zoom) + direction))];
        if (next === zoom) return false;
        zoom = next;
        applyZoom();
        writePreference("pv.notes.zoom", String(zoom));
        announce(`Texto a ${zoom}%`);
        return true;
    }
    function onWheel(event) {
        if (!(event.ctrlKey || event.metaKey) || disabled) return;
        event.preventDefault();
        if (event.deltaY) stepZoom(event.deltaY < 0 ? 1 : -1);
    }
    function setFocusMode(on) {
        focusMode = Boolean(on);
        if (focusMode) focusRoot?.setAttribute("data-focus-mode", "on"); else focusRoot?.removeAttribute("data-focus-mode");
        applyMode();
        announce(focusMode ? "Modo de foco ligado" : t("Modo de foco desligado"));
    }
    function setTypography(on, remember = true) {
        typography = Boolean(on);
        view?.setTypography(typography);
        if (remember) {
            writePreference("pv.notes.typography", typography ? "on" : "off");
            applyMode();
            announce(typography ? "Aspas e travessões tipográficos ligados" : t("Aspas e travessões tipográficos desligados"));
        }
    }
    // --- Exportar HTML: aviso de ficheiro em claro, gerado localmente, imagens só se o utilizador confirmar ------
    function defaultSave(blob, name) {
        const url = URL.createObjectURL(blob);
        try {
            const link = doc.createElement("a");
            link.href = url;
            link.download = name;
            link.click();
        } finally { setTimeout(() => URL.revokeObjectURL(url), 0); }
    }
    async function embeddedImages(ids) {
        const images = new Map();
        for (const id of ids) {
            try {
                const blob = await imageStore.read(id);
                const bytes = new Uint8Array(await blob.arrayBuffer());
                let binary = "";
                for (let at = 0; at < bytes.length; at += 0x8000) binary += String.fromCharCode(...bytes.subarray(at, at + 0x8000));
                images.set(id, { mediaType: blob.type, base64: btoa(binary) });
            } catch { /* imagem indisponível: fica o marcador de texto */ }
        }
        return images;
    }
    function exportHtml() {
        if (!dialogContainer) return false;
        const markdown = editor.getValue();
        const ids = imageStore ? imageIdsOf(markdown) : [];
        openConfirmDialog(doc, {
            container: dialogContainer,
            title: t("Exportar a nota para HTML"),
            message: t("O ficheiro HTML não é cifrado: quem o abrir lê a nota. É gerado neste browser."),
            option: ids.length ? "Incluir as imagens (decifradas, dentro do ficheiro)" : null,
            accept: "Exportar",
            onAccept: async includeImages => {
                const images = includeImages && ids.length ? await embeddedImages(ids) : null;
                const html = noteToHtml({ title: getTitle(), markdown, images });
                await (saveFile ?? defaultSave)(new Blob([html], { type: "text/html;charset=utf-8" }), exportFileName(getTitle()));
                announce(t("Nota exportada para HTML."));
            },
            onClose: returnFocus
        });
        return true;
    }

    // --- Imagens: cifradas como documentos; a nota guarda só a referência -----------------------------
    let pending = Promise.resolve();
    const imageErrorText = error => error instanceof Error && /^(A imagem|Só se aceitam|Não foi possível)/.test(error.message) ? error.message : t("Não foi possível guardar a imagem.");
    async function saveImage(file) {
        const prepared = await prepareImage(file, imageCodec ?? browserImageCodec(doc));
        const id = await imageStore.save(prepared.blob, prepared.fileName);
        return { id, alt: prepared.alt };
    }
    function insertSaved({ id, alt }) {
        if (rawMode || disabled) { announce(t("A imagem foi guardada nos documentos, mas a nota já não está em edição.")); return; }
        applyState(insertImageReference(view.getModelState(), id, alt));
        announce(t("Imagem inserida e guardada cifrada. Escreve por cima do texto alternativo para o mudar."));
    }
    function insertImageFile(file) {
        if (!imageStore || !view) { announce(t("Não é possível guardar imagens aqui.")); return pending; }
        announce(t("A preparar e cifrar a imagem…"));
        pending = pending.then(async () => {
            try { insertSaved(await saveImage(file)); } catch (error) { announce(imageErrorText(error)); }
        });
        return pending;
    }
    /// Com contentor de diálogos (a página real): zona de carregar com pré-visualização e confirmação; sem ele, o caminho direto.
    function openImageFlow(file = null) {
        if (!imageStore || rawMode || !view) return false;
        if (!dialogContainer) { if (file) insertImageFile(file); else chooseImage(); return true; }
        let saved = null;
        openImageDialog(doc, {
            container: dialogContainer, file,
            onSubmit: async chosen => { try { saved = await saveImage(chosen); } catch (error) { throw new Error(imageErrorText(error)); } },
            onClose: () => { returnFocus(); if (saved) { insertSaved(saved); saved = null; } }
        });
        return true;
    }
    function chooseImage() {
        if (!imageStore || rawMode) return false;
        const input = doc.createElement("input");
        input.type = "file";
        input.accept = "image/png,image/jpeg,image/webp,image/gif";
        input.addEventListener("change", () => { const file = input.files?.[0]; if (file) insertImageFile(file); });
        input.click?.();
        return true;
    }

    function returnFocus() {
        if (rawMode || !view) { textarea.focus(); return; }
        const state = view.getModelState();
        view.focus();
        view.setSelection(state.selectionStart, state.selectionEnd);
        refreshToolbar();
    }

    function applyState(next) {
        const changed = view.applyState(next, "other");
        view.focus();
        view.setSelection(next.selectionStart, next.selectionEnd);
        refreshToolbar();
        return changed;
    }

    function run(name, options = {}) {
        if (name === "raw") { toggleRaw(); return true; }
        if (disabled) return false;
        if (name === "zoom-in" || name === "zoom-out") return stepZoom(name === "zoom-in" ? 1 : -1);
        if (name === "focus-mode") { setFocusMode(!focusMode); return true; }
        if (name === "typography") { setTypography(!typography); return true; }
        if (name === "shortcuts" && dialogContainer) {
            openShortcutsDialog(doc, { container: dialogContainer, onClose: returnFocus });
            return true;
        }
        if (name === "export-html") return exportHtml();
        if (name === "image") return dialogContainer ? openImageFlow() : chooseImage();
        if (name === "link" && dialogContainer && view && !rawMode) {
            const state = view.getState();
            const target = linkAt(state);
            openLinkDialog(doc, {
                container: dialogContainer, text: target.text, url: target.url, validate: normalizeLinkUrl,
                onSubmit: (text, url) => { view.setSelection(state.selectionStart, state.selectionEnd); applyState(applyLinkEdit(state, target, text, url)); },
                onClose: returnFocus
            });
            return true;
        }
        if (rawMode || !view || disabled) return false;
        if (name === "find" || name === "replace" || name === "find-next" || name === "find-previous") {
            if (!findPanel) return false;
            if (name === "find-next" && findPanel.isOpen()) return findPanel.next();
            if (name === "find-previous" && findPanel.isOpen()) return findPanel.previous();
            findPanel.open(name === "replace");
            return true;
        }
        if (name === "undo" || name === "redo") {
            const done = name === "undo" ? view.undo() : view.redo();
            if (done) { view.focus(); refreshToolbar(); }
            return done;
        }
        const state = view.getState();
        let next = null;
        if (name === "heading") {
            const level = Number(options.level);
            const current = blockStateAt(state).heading;
            next = level >= 1 && level <= 6 ? setHeading(state, level) : current > 0 ? setHeading(state, current) : null;
        } else if (name === "table") {
            next = TABLE_ACTIONS[options.action]?.(state) ?? null;
            if (!next && options.action === "delete-row") announce("O cabeçalho da tabela não se pode remover.");
        } else if (name === "code") next = insertCodeBlock(state, languageSelect?.value ?? "text");
        else if (TOGGLES[name]) next = TOGGLES[name](state);
        return next ? applyState(next) : false;
    }

    live?.addEventListener("keydown", event => {
        if (rawMode || disabled || event.isComposing || event.keyCode === 229) return;
        if (event.key === "Escape") {
            event.preventDefault();
            event.stopPropagation();
            toolbar.querySelector?.('[data-markdown-command="bold"]')?.focus();
            return;
        }
        if (event.key === "Tab" && !event.ctrlKey && !event.metaKey && !event.altKey) {
            const cell = moveCell(view.getState(), event.shiftKey);
            if (cell) {
                event.preventDefault();
                applyState(cell);
                const position = cellPosition(cell);
                if (position) announce(position);
                return;
            }
            const next = indentLines(view.getState(), event.shiftKey);
            if (next) { event.preventDefault(); applyState(next); }
            return;
        }
        if (event.key === "Enter" && (event.ctrlKey || event.metaKey)) {
            if (view.toggleTaskLine(view.lineIndexAtSelection())) event.preventDefault();
            return;
        }
        const shortcut = shortcutFor(event);
        if (!shortcut) return;
        event.preventDefault();
        event.stopPropagation();
        run(shortcut.command, shortcut);
    });

    textarea.addEventListener("keydown", event => {
        if (shortcutFor(event)?.command !== "raw" || !view) return;
        event.preventDefault();
        event.stopPropagation();
        toggleRaw();
    });
    textarea.addEventListener("input", () => {
        if (rawMode || !view) {
            updateStats(textarea.value);
            onChange(textarea.value);
        } else view.replaceFromRaw(textarea.value, { start: textarea.selectionStart ?? 0, end: textarea.selectionEnd ?? 0 });
    });

    toolbar.addEventListener("mousedown", event => { if (event.target.closest?.("button")) event.preventDefault(); });
    toolbar.addEventListener("click", event => {
        const button = event.target.closest?.("[data-markdown-command]");
        if (button && !button.disabled) run(nameOf(button));
    });
    toolbar.addEventListener("focusin", event => event.target.closest?.("[data-markdown-command], [data-vault-note-heading], [data-vault-note-language]")?.scrollIntoView?.({ block: "nearest", inline: "nearest" }));
    toolbar.addEventListener("scroll", updateToolbarOverflow);
    doc.defaultView?.addEventListener?.("resize", updateToolbarOverflow);
    headingSelect?.addEventListener("change", () => run("heading", { level: Number(headingSelect.value) }));
    tableSelect?.addEventListener("change", () => {
        const action = tableSelect.value;
        tableSelect.value = "";
        if (action) run("table", { action });
    });

    const editor = {
        command: run,
        undo: () => run("undo"),
        redo: () => run("redo"),
        getValue: () => (rawMode || !view ? textarea.value : view.getMarkdown()),
        /// Termina quando as imagens em curso estiverem guardadas e inseridas (testes, bloqueio ordenado).
        whenIdle: () => pending,
        getState: () => (rawMode || !view ? { value: textarea.value, selectionStart: textarea.selectionStart ?? 0, selectionEnd: textarea.selectionEnd ?? 0 } : view.getState()),
        isRaw: () => rawMode,
        toggleRaw,
        setSelection: (start, end) => view?.setSelection(start, end),
        focus() { if (rawMode) textarea.focus(); else view?.focus(); },
        reset(value = "") {
            findPanel?.close(false);
            textarea.value = value;
            rawMode = !view || !view.setValue(value);
            applyMode();
            updateStats(value);
            refreshToolbar();
        },
        setDisabled(on) {
            disabled = Boolean(on);
            view?.setEditable(!disabled);
            textarea.disabled = disabled;
            toolbar.inert = disabled;
            applyMode();
        },
        dispose() {
            findPanel?.close(false);
            if (focusMode) setFocusMode(false);
            view?.dispose();
            textarea.value = "";
            if (statsElement) statsElement.textContent = "";
            rawMode = true;
            applyMode();
        }
    };
    live?.addEventListener("wheel", onWheel, { passive: false });
    textarea.addEventListener("wheel", onWheel, { passive: false });
    applyZoom();
    setTypography(typography, false);
    applyMode();
    return editor;
}
