// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Diálogos do editor de notas: mapa de atalhos (Ctrl+/) e ligação (Ctrl+K).
// <dialog> nativo com showModal (foco preso no diálogo, Esc fecha) quando existe; tudo com createElement/textContent,
// sem HTML inserido nem estilos em linha. Ao fechar, o diálogo sai do DOM e o foco volta a quem o abriu (onClose).
import { SHORTCUTS } from "./markdown-shortcuts.js";
import { mountImageDropZone } from "./image-drop-zone.js";
import { MAX_IMAGE_BYTES } from "./markdown-images.js";

let sequence = 0;

function createDialog(doc, container, titleText, className) {
    const id = `pv-md-dialog-${++sequence}`;
    const dialog = doc.createElement("dialog");
    dialog.className = `pv-vault-dialog ${className}`;
    dialog.setAttribute("aria-labelledby", `${id}-title`);
    const title = doc.createElement("h2");
    title.id = `${id}-title`;
    title.textContent = titleText;
    dialog.append(title);
    let closed = false;
    const api = {
        dialog, id,
        open() {
            container.append(dialog);
            if (typeof dialog.showModal === "function") { try { dialog.showModal(); } catch { dialog.setAttribute("open", ""); } }
            else dialog.setAttribute("open", "");
        },
        close(onClose) {
            if (closed) return;
            closed = true;
            if (typeof dialog.close === "function" && dialog.open) { try { dialog.close(); } catch { /* já fechado */ } }
            dialog.remove();
            onClose?.();
        }
    };
    return api;
}

function button(doc, text, type = "button", primary = false) {
    const element = doc.createElement("button");
    element.type = type;
    element.className = primary ? "pv-button pv-button--primary" : "pv-button";
    element.textContent = text;
    return element;
}

/// Mapa de atalhos: uma tabela com «Atalho | Ação». O botão Fechar é o primeiro elemento focável.
export function openShortcutsDialog(doc, { container, onClose = () => {} }) {
    const shell = createDialog(doc, container, "Atalhos de teclado do editor", "pv-md-shortcuts");
    const close = button(doc, "Fechar");
    const table = doc.createElement("table");
    table.className = "pv-md-shortcuts__table";
    const head = doc.createElement("tr");
    for (const text of ["Atalho", "Ação"]) { const th = doc.createElement("th"); th.setAttribute("scope", "col"); th.textContent = text; head.append(th); }
    table.append(head);
    for (const item of SHORTCUTS) {
        const row = doc.createElement("tr");
        const keys = doc.createElement("td");
        const kbd = doc.createElement("kbd");
        kbd.textContent = item.keys;
        keys.append(kbd);
        const label = doc.createElement("td");
        label.textContent = item.label;
        row.append(keys, label);
        table.append(row);
    }
    const note = doc.createElement("p");
    note.textContent = "No Mac, Cmd faz de Ctrl. Nenhum atalho usa Ctrl+Alt com letras ou números (AltGr escreve carateres em PT).";
    shell.dialog.append(close, table, note);
    const finish = () => shell.close(onClose);
    close.addEventListener("click", finish);
    shell.dialog.addEventListener("cancel", event => { event.preventDefault?.(); finish(); });
    shell.dialog.addEventListener("keydown", event => { if (event.key === "Escape") { event.preventDefault?.(); finish(); } });
    shell.open();
    close.focus?.();
    return { close: finish };
}

/// Confirmação com aviso (p. ex. «ficheiro em claro») e uma opção facultativa (caixa desmarcada por omissão).
export function openConfirmDialog(doc, { container, title, message, option = null, accept = "Confirmar", onAccept, onClose = () => {} }) {
    const shell = createDialog(doc, container, title, "pv-md-confirm");
    const form = doc.createElement("form");
    form.setAttribute("method", "dialog");
    const text = doc.createElement("p");
    text.textContent = message;
    form.append(text);
    let box = null;
    if (option) {
        const label = doc.createElement("label");
        label.className = "pv-switch pv-md-confirm__option";
        box = doc.createElement("input");
        box.type = "checkbox";
        box.setAttribute("role", "switch");
        box.checked = false;
        const track = doc.createElement("span");
        track.className = "pv-switch__track";
        track.setAttribute("aria-hidden", "true");
        const text = doc.createElement("span");
        text.textContent = option;
        label.append(box, track, text);
        form.append(label);
    }
    const actions = doc.createElement("div");
    actions.className = "pv-vault-dialog__actions";
    const cancel = button(doc, "Cancelar");
    const submit = button(doc, accept, "submit", true);
    actions.append(cancel, submit);
    form.append(actions);
    shell.dialog.append(form);
    const finish = () => shell.close(onClose);
    form.addEventListener("submit", event => {
        event.preventDefault?.();
        const checked = Boolean(box?.checked);
        shell.close(() => { Promise.resolve(onAccept(checked)).catch(() => {}).finally(onClose); });
    });
    cancel.addEventListener("click", finish);
    shell.dialog.addEventListener("cancel", event => { event.preventDefault?.(); finish(); });
    shell.dialog.addEventListener("keydown", event => { if (event.key === "Escape") { event.preventDefault?.(); finish(); } });
    shell.open();
    cancel.focus?.();
    return { close: finish };
}

/// Diálogo de ligação: texto + URL validado por `validate(url) -> url | null`; URL vazio remove a ligação.
export function openLinkDialog(doc, { container, text = "", url = "", validate, onSubmit, onClose = () => {} }) {
    const shell = createDialog(doc, container, url ? "Editar ligação" : "Inserir ligação", "pv-md-link-dialog");
    const form = doc.createElement("form");
    form.setAttribute("method", "dialog");
    const field = (labelText, value, type, suffix) => {
        const label = doc.createElement("label");
        const input = doc.createElement("input");
        input.type = type;
        input.id = `${shell.id}-${suffix}`;
        input.value = value;
        input.setAttribute("autocomplete", "off");
        input.setAttribute("spellcheck", "false");
        label.htmlFor = input.id;
        label.setAttribute("for", input.id);
        label.textContent = labelText;
        form.append(label, input);
        return input;
    };
    const textInput = field("Texto a mostrar", text, "text", "text");
    const urlInput = field("Endereço (http, https ou mailto; vazio remove a ligação)", url, "url", "url");
    const error = doc.createElement("p");
    error.className = "pv-feedback";
    error.setAttribute("role", "status");
    error.setAttribute("aria-live", "polite");
    error.setAttribute("data-link-error", "");
    error.id = `${shell.id}-error`;
    urlInput.setAttribute("aria-describedby", error.id);
    const actions = doc.createElement("div");
    actions.className = "pv-vault-dialog__actions";
    const cancel = button(doc, "Cancelar");
    const submit = button(doc, "Aplicar", "submit", true);
    actions.append(cancel, submit);
    form.append(error, actions);
    shell.dialog.append(form);
    const finish = () => shell.close(onClose);
    form.addEventListener("submit", event => {
        event.preventDefault?.();
        const raw = String(urlInput.value ?? "").trim();
        const safe = raw === "" ? "" : validate(raw);
        if (safe === null) {
            error.textContent = "Endereço inválido: use http, https ou mailto.";
            urlInput.setAttribute("aria-invalid", "true");
            urlInput.focus?.();
            return;
        }
        shell.close(() => { onSubmit(String(textInput.value ?? ""), safe); onClose(); });
    });
    cancel.addEventListener("click", finish);
    shell.dialog.addEventListener("cancel", event => { event.preventDefault?.(); finish(); });
    shell.dialog.addEventListener("keydown", event => { if (event.key === "Escape") { event.preventDefault?.(); finish(); } });
    shell.open();
    (text ? urlInput : textInput).focus?.();
    return { close: finish };
}

/// Inserir imagem (botão da barra, imagem colada ou largada no editor): o mesmo padrão da fotografia de perfil e do avatar de
/// família. Zona de carregar com validação, pré-visualização desenhada em canvas (sem blob:/data:) e «Inserir imagem» só depois de
/// confirmar. `onSubmit(file)` guarda a imagem cifrada e lança Error com mensagem para o utilizador se falhar; o erro fica na zona.
/// Com `file` o diálogo abre já com a imagem a pré-visualizar.
export function openImageDialog(doc, { container, file = null, onSubmit, onClose = () => {} }) {
    const shell = createDialog(doc, container, "Inserir imagem", "pv-md-image");
    const intro = doc.createElement("p");
    intro.textContent = "A imagem é cifrada e guardada nos teus documentos. A nota só guarda a referência.";
    const host = doc.createElement("div");
    const close = button(doc, "Fechar");
    const finish = () => shell.close(onClose);
    const zone = mountImageDropZone(doc, host, {
        types: ["image/png", "image/jpeg", "image/webp", "image/gif"], maxBytes: MAX_IMAGE_BYTES, shape: "rect", previewSize: 480, minSide: 16, maxSide: 16000,
        title: "Larga uma imagem aqui ou escolhe do dispositivo", previewLabel: "Pré-visualização da imagem a inserir", confirmLabel: "Inserir imagem", initialFile: file,
        onConfirm: async chosen => { await onSubmit(chosen); finish(); }
    });
    shell.dialog.append(intro, host, close);
    close.addEventListener("click", finish);
    shell.dialog.addEventListener("cancel", event => { event.preventDefault?.(); finish(); });
    shell.dialog.addEventListener("keydown", event => { if (event.key === "Escape") { event.preventDefault?.(); finish(); } });
    shell.open();
    zone.focus();
    return { close: finish, zone };
}
