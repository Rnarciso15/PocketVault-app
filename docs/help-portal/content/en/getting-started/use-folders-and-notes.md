---
id: PVH-ARTICLE-0008
title: Organise entries in folders and write notes
slug: getting-started/use-folders-and-notes
description: A tutorial with made-up data to create and rename entry folders and to write, save and export a Markdown note on the Desktop.
category: comecar
subcategory: primeiros-passos
tags: [tutorial, folders, notes, markdown]
keywords: [folders, notes, Markdown, organise entries]
synonyms: [categories, jottings]
intent: organise entries by folder and keep encrypted text inside the vault
type: tutorial
locale: en
platforms: [Windows Desktop]
feature_status: PARCIAL
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.App/Views/CategoriesView.xaml
    evidence: '"Pastas" page, "Nova pasta", "Abrir" and "Mudar o nome" menu, "Eliminar pasta" marked as future'
  - path: src/PocketVault.App/Views/RenameFolderDialog.xaml
    evidence: '"Mudar o nome da pasta" dialog, "Nome" field, "Cancelar" and "Guardar" buttons'
  - path: src/PocketVault.App/Presentation/EntriesWorkspaceViewModel.cs
    evidence: message "✓ Pasta mudada para …" (rename folder)
  - path: src/PocketVault.App/Views/NotesView.xaml
    evidence: list of notes, formatting bar, "Guardar", "Exportar em Markdown…", "Mais ações"
  - path: src/PocketVault.App/Presentation/NotesViewModel.cs
    evidence: messages for saving, exporting and deleting notes
  - path: src/PocketVault.Core/Notes/NoteContracts.cs
    evidence: a note's content is Markdown, 200-character title limit
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0009]
prerequisites: [PocketVault Desktop with a test vault]
limitations: [the Notes screen does not offer folders; texts were read in the code and not on an installation]
changes: ["2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0008","locale":"pt-PT","sha256":"ab52e7b84230b9858e52b6e9aefd2c3602ab511bd696f9669b31ca554dfc6740","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Goal

Organise test entries in folders and write a Markdown note in the vault, using only invented text.

## Availability

The description was read in the code, with no concrete installation. **Folders** and **notes** are included for everyone: PocketVault is free and has no licences or plans. Control names appear in Portuguese in the app and are shown here in quotes or bold.

## Before you start

- A test vault open (see [Create your first vault and save an entry](create-your-first-vault.md)).
- At least two made-up entries.

## Part 1: folders

A folder is the value of an entry's **Pasta** field. Empty folders do not exist: the **Pastas** screen explains that "Uma pasta nasce quando guardas uma entrada com um nome novo no campo «Pasta»" (a folder is born when you save an entry with a new name in the Folder field).

1. In the side menu, **COFRE** group, choose **Entradas** and open a made-up entry with **Editar**.
2. In the **Pasta** field, type a new name, for example "Teste". The field also lists the folders that already exist.
3. Press **Guardar**. The status shows "✓ Password guardada".
4. Choose **Pastas** in the side menu. The new folder appears with the number of entries ("1 entrada", "2 entradas"). There is also a **Sem pasta** (no folder) folder for entries that have none.
5. Choose the folder (or press **Enter** on it). The list shows only the entries in that folder, with the "Pesquisar em Teste" search box and the **Pastas** link to go back.
6. To create another folder from **Pastas**, press **Nova pasta**. It opens a new entry; the folder is born with the name you type in the **Pasta** field (this is what the button's hint says).

### Rename a folder

1. In **Pastas**, hover over the folder (or choose it with the keyboard) and press **Mudar o nome** (shortcut **F2**). The same command is in the **Mais ações** (more actions) menu.
2. In the **Mudar o nome da pasta** dialog, change the **Nome** field and press **Guardar** (or **Cancelar**).
3. The status confirms with "✓ Pasta mudada para “name”" and the number of passwords moved. If the new name equals the current one, "O nome novo é igual ao atual." appears.

> **Note.** The folder menu has an **Eliminar pasta** (delete folder) item, but the code marks it as future and disabled ("Futuro, não implementado"). Today a folder stops existing when the last entry leaves it.

## Part 2: notes

### Write and save a note

1. In the **CONTEÚDO** group, choose **Notas**. The left column lists the notes ("Ainda não tens notas." if there are none) and has the **Pesquisar notas** box.
2. Press the **+** button with the hint **Nova nota**. The editor appears on the right; the status line says "Ainda não guardada" (not saved yet).
3. Type the title in the **Título da nota** field (200 characters at most) and the text below it. Before you type, the editor shows "Esta nota está vazia. Escreve, ou usa a barra acima." (this note is empty; type, or use the bar above).
4. To format, use the toolbar: **Título**, **Negrito**, **Itálico**, **Lista**, **Lista de tarefas**, **Citação** and **Bloco de código**. The **Mais ações da nota** menu adds **Subtítulo**, **Lista numerada** and **Código em linha**.
5. Press **Guardar** (or **Ctrl + S**). The status shows "✓ Nota guardada" and the editor line changes to "Guardada a" followed by the date and time. If there are unsaved changes, the line says "Alterações por guardar".

Each note's content is stored as Markdown, encrypted inside the vault. The editor offers only headings, lists, tasks, quotes, inline code and code blocks.

### Export, duplicate and delete

- **Exportar em Markdown…** (the button with that hint): PocketVault asks "Exportar nota ou rascunho?" and warns that the export writes the Markdown text **in the clear**, outside the vault, without PocketVault's protection. It only writes after **Escolher destino** (choose destination), with the suggested name "nota.md". Do not export notes with real content to shared folders.
- **Duplicar nota** and **Eliminar nota** are in the **Mais ações da nota** menu. Deleting asks for confirmation ("Esta ação não pode ser anulada.") and then shows "Nota eliminada".

### Format and use the editor

The editor applies Markdown as you type and has keyboard shortcuts, tables, find and replace, and paste with formatting. All of this is explained in [Notes editor: Markdown and shortcuts](notes-editor-and-shortcuts.md).

## Real example: a note on the Desktop

![Desktop notes editor with the title Lista de tarefas (exemplo), the formatting bar and the saved note.](/media/app-nota-guardada-pt-PT-1180.webp "A saved note, with fictional data.")

## Result and check

1. Lock the vault and open it again.
2. Under **Pastas**, the "Teste" folder and its entries should still be there, and under **Notas** the saved note should appear in the list.

## More screenshots

![Desktop Notes page with no notes.](/media/app-notas-vazio-pt-PT-1180.webp)

![Desktop notes editor with a title and text.](/media/app-nota-editor-pt-PT-1180.webp)

## Problems and limits

- The **Notas** screen has no folder control. The notes code includes a category field used in search, but this interface does not expose it.
- If the note was changed elsewhere, the screen says "Esta nota foi alterada noutro sítio. Fecha e volta a abrir para ver a versão atual." (this note was changed elsewhere; close and reopen it to see the current version).
- Very long notes are refused: the limit in the code is 256 KiB of text per note (larger documents belong in the **Documentos** area).

## To be confirmed in the app

- How the **Ctrl + K** shortcut and folder search behave with many entries.

## Related articles

- [Create your first vault and save an entry](create-your-first-vault.md)
- [Notes editor: Markdown and shortcuts](notes-editor-and-shortcuts.md)
- [Create and restore a backup](../local-vault/create-and-restore-a-backup.md)
