// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Mapa de atalhos do editor de notas Web (fonte única para o diálogo Ctrl+/ e para a documentação).
// Contrato comum com o Desktop: docs/markdown-editor-shortcuts-2026-11-11.md. `event` (quando existe) é o evento de
// teclado que shortcutFor reconhece; os atalhos tratados noutro sítio (Tab, Enter, colar) não o têm.
import { t, tf } from "../i18n/i18n.js";

const ctrl = (key, extra = {}) => ({ key, ctrlKey: true, ...extra });

export const SHORTCUTS = Object.freeze([
    { keys: "Ctrl+B", label: "Negrito", command: "bold", event: ctrl("b") },
    { keys: "Ctrl+I", label: "Itálico", command: "italic", event: ctrl("i") },
    { keys: "Ctrl+Shift+X", label: "Riscado", command: "strike", event: ctrl("X", { shiftKey: true }) },
    { keys: "Ctrl+E", label: t("Código em linha"), command: "inline-code", event: ctrl("e") },
    { keys: "Ctrl+K", label: t("Inserir ou editar ligação"), command: "link", event: ctrl("k") },
    { keys: t("Ctrl+Shift+1 a 6"), label: t("Título 1 a 6 («Texto» no menu «Estilo de parágrafo» volta ao parágrafo)"), command: "heading", event: ctrl("!", { shiftKey: true, code: "Digit1" }) },
    { keys: "Ctrl+Shift+7", label: "Lista numerada", command: "ordered", event: ctrl("&", { shiftKey: true, code: "Digit7" }) },
    { keys: "Ctrl+Shift+8", label: t("Lista com pontos"), command: "bullet", event: ctrl("(", { shiftKey: true, code: "Digit8" }) },
    { keys: "Ctrl+Shift+9", label: t("Lista de tarefas"), command: "task", event: ctrl(")", { shiftKey: true, code: "Digit9" }) },
    { keys: "Ctrl+Shift+.", label: "Citação", command: "quote", event: ctrl(">", { shiftKey: true, code: "Period" }) },
    { keys: "Ctrl+Enter", label: t("Marcar ou desmarcar a tarefa"), command: "toggle-task" },
    { keys: "Tab / Shift+Tab", label: t("Indentar lista; célula seguinte/anterior numa tabela"), command: "indent" },
    { keys: "Enter (numa tabela)", label: t("Mesma coluna na linha seguinte (na última, sai da tabela)"), command: "table-enter" },
    { keys: "Ctrl+F", label: "Procurar", command: "find", event: ctrl("f") },
    { keys: "Ctrl+H", label: "Substituir", command: "replace", event: ctrl("h") },
    { keys: "F3", label: t("Ocorrência seguinte"), command: "find-next", event: { key: "F3" } },
    { keys: "Shift+F3", label: t("Ocorrência anterior"), command: "find-previous", event: { key: "F3", shiftKey: true } },
    { keys: "Alt+Shift+↑", label: t("Mover linha, item ou bloco para cima"), command: "move-up", event: { key: "ArrowUp", altKey: true, shiftKey: true } },
    { keys: "Alt+Shift+↓", label: t("Mover linha, item ou bloco para baixo"), command: "move-down", event: { key: "ArrowDown", altKey: true, shiftKey: true } },
    { keys: "Ctrl+Shift+D", label: "Duplicar linha", command: "duplicate", event: ctrl("D", { shiftKey: true, code: "KeyD" }) },
    { keys: "Ctrl+Shift+V", label: "Colar como texto simples", command: "plain-paste" },
    { keys: "Ctrl+Z / Ctrl+Y", label: "Anular / refazer", command: "undo", event: ctrl("z") },
    { keys: "Ctrl+Shift+Z", label: "Refazer", command: "redo", event: ctrl("Z", { shiftKey: true }) },
    { keys: t("Ctrl+roda do rato"), label: t("Ampliar ou reduzir o texto"), command: "zoom" },
    { keys: "Alt+Shift+M", label: "Ver Markdown (texto cru)", command: "raw", event: { key: "M", code: "KeyM", altKey: true, shiftKey: true } },
    { keys: "Esc", label: t("Voltar à barra de formatação; fechar painéis e diálogos"), command: "escape" },
    { keys: "Ctrl+S", label: "Guardar", command: "save" },
    { keys: "Ctrl+/", label: t("Este mapa de atalhos (no teclado PT: Ctrl+-, a tecla à esquerda do Shift direito)"), command: "shortcuts", event: ctrl("/", { code: "Slash" }) }
]);
