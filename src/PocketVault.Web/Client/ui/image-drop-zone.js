// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Zona de carregar imagens (2026-11-25): substitui o input de ficheiro nativo na fotografia de perfil, no avatar de família
// e nas imagens das notas. Clicar, Enter/Espaço (é um <button>) ou arrastar e largar; valida tipo (pela assinatura dos
// bytes, não pelo nome), tamanho e dimensões no cliente; mostra a pré-visualização DESENHADA num <canvas> a partir do
// ficheiro (createImageBitmap): sem <img>, sem URLs blob:/data:, sem alargar a CSP (img-src). O servidor continua a ser a
// autoridade e a re-codificar. Tudo com createElement/textContent/setAttribute: sem HTML inserido nem estilos em linha.
import { t, tf } from "../i18n/i18n.js";
import { sniffImageType } from "./markdown-images.js";
import { setButtonBusy } from "./busy-button.js";

const SVG_NS = "http://www.w3.org/2000/svg";
let sequence = 0;

export const DEFAULT_DIMENSIONS = Object.freeze({ minSide: 64, maxSide: 8000 });

/// «2,3 MB» (MiB, uma casa decimal só se não for inteiro; abaixo de 1 MB, em KB).
export function formatMegabytes(bytes) {
    if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
    const value = bytes / (1024 * 1024);
    const text = Number.isInteger(value) || value >= 10 ? String(Math.round(value)) : value.toFixed(1).replace(".", ",");
    return `${text} MB`;
}

function typesText(types) {
    const names = [...new Set(types.map(type => type.split("/")[1].replace("jpeg", "JPEG").toUpperCase()))];
    return names.length <= 1 ? names.join("") : `${names.slice(0, -1).join(", ")} ${t("ou")} ${names.at(-1)}`;
}

/// Mensagens pt-PT informal. Códigos estáveis para os testes.
export function messagesFor(code, { types = ["image/jpeg", "image/png"], maxBytes = 2 * 1024 * 1024, minSide = DEFAULT_DIMENSIONS.minSide, maxSide = DEFAULT_DIMENSIONS.maxSide, size = 0 } = {}) {
    switch (code) {
        case "multiple": return "Larga só uma imagem de cada vez.";
        case "empty": return t("O ficheiro está vazio. Escolhe outra imagem.");
        case "type": return tf("Só aceitamos {types}. Escolhe outra imagem.", { types: typesText(types) });
        case "size": return tf("A imagem tem {size} e o máximo é {max}. Escolhe uma mais pequena.", { size: formatMegabytes(size), max: formatMegabytes(maxBytes) });
        case "small": return tf("A imagem é pequena de mais. Mínimo {n} × {n} píxeis.", { n: minSide });
        case "large": return tf("A imagem é grande de mais. Máximo {n} × {n} píxeis.", { n: maxSide });
        default: return t("Não conseguimos abrir esta imagem. Experimenta outra.");
    }
}

/// Validação sem descodificar: ficheiro presente, não vazio, tipo declarado permitido e tamanho. { ok } ou { ok:false, code, message }.
export function checkImageBasics(file, options = {}) {
    const { types = ["image/jpeg", "image/png"], maxBytes = 2 * 1024 * 1024 } = options;
    const fail = code => ({ ok: false, code, message: messagesFor(code, { ...options, size: file?.size ?? 0 }) });
    if (!file || typeof file.size !== "number") return fail("unreadable");
    if (file.size < 1) return fail("empty");
    if (!types.includes(file.type)) return fail("type");
    if (file.size > maxBytes) return fail("size");
    return { ok: true };
}

/// Validação completa: básica + assinatura dos bytes + dimensões. Devolve o bitmap descodificado (quem o recebe fecha-o).
/// Sem createImageBitmap (browsers antigos) valida só o que consegue e deixa o servidor decidir.
export async function inspectImage(file, win, options = {}) {
    const { types = ["image/jpeg", "image/png"], minSide = DEFAULT_DIMENSIONS.minSide, maxSide = DEFAULT_DIMENSIONS.maxSide } = options;
    const basics = checkImageBasics(file, options);
    if (!basics.ok) return basics;
    const fail = code => ({ ok: false, code, message: messagesFor(code, { ...options, size: file.size }) });
    try {
        const head = new Uint8Array(await file.slice(0, 16).arrayBuffer());
        const signature = sniffImageType(head);
        if (!signature || !types.includes(signature)) return fail("type");
    } catch { return fail("unreadable"); }
    if (typeof win?.createImageBitmap !== "function") return { ok: true, bitmap: null, width: 0, height: 0 };
    let bitmap;
    try { bitmap = await win.createImageBitmap(file, { imageOrientation: "from-image" }); } catch { return fail("unreadable"); }
    if (bitmap.width < minSide || bitmap.height < minSide) { bitmap.close?.(); return fail("small"); }
    if (bitmap.width > maxSide || bitmap.height > maxSide) { bitmap.close?.(); return fail("large"); }
    return { ok: true, bitmap, width: bitmap.width, height: bitmap.height };
}

/// Desenha o bitmap no canvas: «cover» quadrado (avatar/fotografia, o recorte circular é do CSS) ou «fit» com a proporção.
export function drawPreview(canvas, bitmap, { shape = "circle", size = 256 } = {}) {
    const context = canvas.getContext?.("2d");
    if (!context || !bitmap) return false;
    if (shape === "circle") {
        canvas.width = size;
        canvas.height = size;
        const side = Math.min(bitmap.width, bitmap.height);
        context.clearRect?.(0, 0, size, size);
        context.drawImage(bitmap, (bitmap.width - side) / 2, (bitmap.height - side) / 2, side, side, 0, 0, size, size);
    } else {
        const scale = Math.min(1, size / Math.max(bitmap.width, bitmap.height, 1));
        canvas.width = Math.max(1, Math.round(bitmap.width * scale));
        canvas.height = Math.max(1, Math.round(bitmap.height * scale));
        context.clearRect?.(0, 0, canvas.width, canvas.height);
        context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    }
    return true;
}

function uploadIcon(doc) {
    if (typeof doc.createElementNS !== "function") return doc.createElement("span");
    const svg = doc.createElementNS(SVG_NS, "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("focusable", "false");
    svg.setAttribute("class", "pv-dropzone__icon");
    const path = doc.createElementNS(SVG_NS, "path");
    path.setAttribute("d", "M12 16V4m0 0L7 9m5-5 5 5M4 15v3a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-3");
    svg.append(path);
    return svg;
}

/// Monta a zona dentro de `host`. Opções: types, maxBytes, minSide, maxSide, shape ("circle"|"rect"), previewSize,
/// title, hint, confirmLabel, cancelLabel, previewLabel, onConfirm(file) (async; se rejeitar, o erro mostra-se), onChange(file|null), announce(text).
export function mountImageDropZone(doc, host, options = {}) {
    const {
        types = ["image/jpeg", "image/png"], maxBytes = 2 * 1024 * 1024, shape = "circle", previewSize = shape === "circle" ? 256 : 480,
        title = t("Larga uma imagem aqui ou escolhe do dispositivo"), hint = tf("{types}, até {max}.", { types: typesText(types), max: formatMegabytes(maxBytes) }),
        confirmLabel = t("Usar esta imagem"), cancelLabel = t("Cancelar"), previewLabel = t("Pré-visualização da imagem escolhida"),
        onConfirm = async () => {}, onChange = () => {}, announce = null, initialFile = null,
        // A pré-visualização pode ser desenhada noutro <canvas> (p. ex. dentro do próprio avatar); a zona fica só com o nome e as ações.
        previewCanvas = null, showPreviewCanvas = true
    } = options;
    const win = doc.defaultView;
    const id = `pv-dropzone-${++sequence}`;
    const make = (tag, className, text) => { const node = doc.createElement(tag); if (className) node.className = className; if (text !== undefined) node.textContent = text; return node; };

    const root = make("div", `pv-dropzone pv-dropzone--${shape}`);
    root.setAttribute("data-image-dropzone", "");
    root.dataset.state = "idle";

    const input = doc.createElement("input");
    input.type = "file";
    input.hidden = true;
    input.tabIndex = -1;
    input.setAttribute("accept", types.join(","));
    input.setAttribute("data-image-dropzone-input", "");

    const area = make("button", "pv-dropzone__area");
    area.setAttribute("type", "button");
    area.setAttribute("data-image-dropzone-area", "");
    area.setAttribute("aria-describedby", `${id}-hint`);
    const titleNode = make("span", "pv-dropzone__title", title);
    const hintNode = make("span", "pv-dropzone__hint", hint);
    hintNode.id = `${id}-hint`;
    area.append(uploadIcon(doc), titleNode, hintNode);

    const preview = make("div", "pv-dropzone__preview");
    preview.hidden = true;
    preview.setAttribute("data-image-dropzone-preview", "");
    const canvas = make("canvas", "pv-dropzone__canvas");
    canvas.setAttribute("role", "img");
    canvas.setAttribute("aria-label", previewLabel);
    const name = make("p", "pv-dropzone__name");
    const actions = make("div", "pv-dropzone__actions");
    const confirm = make("button", "pv-dropzone__button pv-dropzone__button--primary", confirmLabel);
    confirm.setAttribute("type", "button");
    confirm.setAttribute("data-image-dropzone-confirm", "");
    const cancel = make("button", "pv-dropzone__button", cancelLabel);
    cancel.setAttribute("type", "button");
    cancel.setAttribute("data-image-dropzone-cancel", "");
    actions.append(confirm, cancel);
    canvas.hidden = !showPreviewCanvas;
    if (showPreviewCanvas) preview.append(canvas);
    preview.append(name, actions);

    const status = make("p", "pv-dropzone__status");
    status.setAttribute("role", "status");
    status.setAttribute("aria-live", "polite");
    const error = make("p", "pv-dropzone__error");
    error.id = `${id}-error`;
    error.hidden = true;
    error.setAttribute("role", "alert");
    error.setAttribute("tabindex", "-1");
    error.setAttribute("data-image-dropzone-error", "");
    root.append(input, area, preview, status, error);
    host.append(root);

    let file = null;
    let token = 0;
    let destroyed = false;
    const say = text => { status.textContent = text; announce?.(text); };

    function setState(state) { root.dataset.state = state; root.setAttribute("aria-busy", String(state === "checking" || state === "uploading")); }
    function showError(message, { focus = true } = {}) {
        error.textContent = message;
        error.hidden = false;
        area.setAttribute("aria-describedby", `${id}-hint ${id}-error`);
        root.dataset.invalid = "true";
        if (focus) error.focus?.();
    }
    function clearError() {
        error.textContent = "";
        error.hidden = true;
        area.setAttribute("aria-describedby", `${id}-hint`);
        delete root.dataset.invalid;
    }
    function clearPreview() {
        canvas.width = 1;
        canvas.height = 1;
        if (previewCanvas) { previewCanvas.width = 1; previewCanvas.height = 1; }
        preview.hidden = true;
        area.hidden = false;
    }

    async function select(candidate) {
        if (destroyed) return false;
        const mine = ++token;
        clearError();
        file = null;
        clearPreview();
        setState("checking");
        say(t("A verificar a imagem…"));
        const result = await inspectImage(candidate, win, { types, maxBytes, ...options });
        if (destroyed || mine !== token) { result.bitmap?.close?.(); return false; }
        if (!result.ok) { setState("error"); say(""); showError(result.message); onChange(null); return false; }
        file = candidate;
        if (result.bitmap) {
            try { drawPreview(previewCanvas ?? canvas, result.bitmap, { shape, size: previewSize }); } finally { result.bitmap.close?.(); }
        }
        const dimensions = result.width ? ` · ${result.width} × ${result.height} px` : "";
        name.textContent = `${candidate.name || "imagem"} · ${formatMegabytes(candidate.size)}${dimensions}`;
        area.hidden = true;
        preview.hidden = false;
        setState("ready");
        say(t("Imagem pronta. Ainda não foi guardada: confirma para a usar."));
        onChange(file);
        confirm.focus?.();
        return true;
    }

    function reset({ focus = false } = {}) {
        token++;
        file = null;
        input.value = "";
        clearError();
        clearPreview();
        name.textContent = "";
        setState("idle");
        say("");
        onChange(null);
        if (focus) area.focus?.();
    }

    function pick(list) {
        const files = [...(list ?? [])];
        if (files.length === 0) return;
        if (files.length > 1) { setState("error"); showError(messagesFor("multiple")); return; }
        void select(files[0]);
    }

    area.addEventListener("click", () => { if (root.dataset.state !== "uploading") input.click?.(); });
    input.addEventListener("change", () => { const chosen = [...(input.files ?? [])]; input.value = ""; pick(chosen); });
    cancel.addEventListener("click", () => reset({ focus: true }));
    confirm.addEventListener("click", async () => {
        if (!file || root.dataset.state === "uploading") return;
        const chosen = file;
        setState("uploading");
        setButtonBusy(confirm, true, t("A guardar…"));
        cancel.disabled = true;
        say(t("A enviar a imagem…"));
        try {
            await onConfirm(chosen);
            reset();
        } catch (failure) {
            setState("ready");
            say("");
            showError(failure instanceof Error && failure.message ? failure.message : t("Não foi possível guardar a imagem. Tenta novamente."));
        } finally { setButtonBusy(confirm, false); cancel.disabled = false; }
    });

    // Arrastar e largar: dragenter/dragover têm de ser cancelados para o drop ser aceite; dragleave só conta ao sair da zona toda.
    const hasFiles = event => [...(event.dataTransfer?.types ?? [])].includes("Files");
    const busy = () => root.dataset.state === "uploading" || root.dataset.state === "checking";
    for (const type of ["dragenter", "dragover"]) root.addEventListener(type, event => {
        if (!hasFiles(event) || busy()) return;
        event.preventDefault();
        if (event.dataTransfer) event.dataTransfer.dropEffect = "copy";
        if (root.dataset.state !== "dragover") { root.dataset.previous = root.dataset.state; setState("dragover"); }
    });
    root.addEventListener("dragleave", event => {
        if (root.dataset.state !== "dragover" || (event.relatedTarget && root.contains(event.relatedTarget))) return;
        setState(root.dataset.previous || "idle");
    });
    root.addEventListener("drop", event => {
        if (!hasFiles(event) || busy()) return;
        event.preventDefault();
        setState(root.dataset.previous || "idle");
        pick(event.dataTransfer?.files);
    });

    if (initialFile) void select(initialFile);

    return {
        element: root, input, area,
        get file() { return file; },
        get state() { return root.dataset.state; },
        select, reset, showError, clearError,
        setBusy(value) { area.disabled = value; input.disabled = value; confirm.disabled = value; cancel.disabled = value; root.dataset.disabled = String(value); },
        focus() { (area.hidden ? confirm : area).focus?.(); },
        destroy() { destroyed = true; token++; root.remove(); }
    };
}
