---
id: PVH-ARTICLE-0030
title: Notes editor and keyboard shortcuts
slug: getting-started/notes-editor-and-shortcuts
description: How to write encrypted notes with live formatting and the editor's main shortcuts, including headings on Ctrl+Shift+1 to 6.
category: comecar
subcategory: primeiros-passos
tags: [notes, editor, shortcuts, markdown, keyboard]
keywords: [Ctrl+Shift+1, headings, Markdown, bold, task list, shortcut map]
synonyms: [note shortcuts, format notes, write a note]
intent: write and format a note and know the editor shortcuts without guessing them
type: how-to
locale: en
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: docs/markdown-editor-shortcuts-2026-11-11.md
    evidence: Web shortcut contract and shortcuts shared with the Desktop
  - path: docs/markdown-editor-shortcuts-wpf-2026-11-11.md
    evidence: Desktop shortcut contract; no shortcut uses Ctrl+Alt because of AltGr
  - path: docs/markdown-editor-desktop-single-pane-2026-11-18.md
    evidence: single-pane editor with live formatting and a toolbar
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0047]
prerequisites: [an open vault]
limitations: []
changes: ["2026-11-24: English translation of the Portuguese how-to", "2026-12-12: reviewed against the interface texts in the code and published"]
translation_source: {"id":"PVH-ARTICLE-0030","locale":"pt-PT","sha256":"7cdacb766090c5a837c9d1cba645751cebd728bf3a730aa8e744d3cc88d71c98","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Goal

Write a note, format it with the mouse or the keyboard and know where to see all the shortcuts. The full list is also in [Keyboard shortcuts](../local-vault/keyboard-shortcuts.md).

## Steps

1. Under **Notas** (Notes), press the **+** button (or pick an existing note). The editor opens on the right.
2. Type the title at the top and the text below. Formatting shows live: text becomes bold, headings grow, tasks get a box.
3. Use the bar above the text (bold, italic, strikethrough, code, lists, link, table…) or the shortcuts in the table below.
4. Press **Guardar** (Save) (or **Ctrl + S**). The "Por guardar" (unsaved) status becomes saved.

![Desktop notes editor with a title, formatting bar, task list, code block and quote, in made-up data.](/media/desktop-notas-editor-pt-PT-1180.webp "The Desktop notes editor. The interface is shown in Portuguese.")

Recording of the Desktop app (synthetic data): new note, Markdown text, “View Markdown” and save.

```video
app-editor-markdown
```

Real Web recording (synthetic data): the same editor in the Web vault Notes, with the action bar and the shortcuts button.

```video
web-editor-markdown
```

## Main shortcuts

| Shortcut | Does |
| --- | --- |
| Ctrl + B / Ctrl + I / Ctrl + E | Bold / italic / inline code |
| Ctrl + Shift + X | Strikethrough |
| **Ctrl + Shift + 1 to 6** | **Heading 1 to 6** ("Texto" in the paragraph style goes back to a paragraph) |
| Ctrl + Shift + 7 / 8 / 9 | Numbered / bulleted / task list |
| Ctrl + Shift + . | Quote |
| Ctrl + Enter | Tick or untick a task |
| Ctrl + K | Insert or edit a link |
| Ctrl + F / Ctrl + H | Find / replace (F3 and Shift + F3 jump between matches) |
| Ctrl + Z / Ctrl + Y | Undo / redo |
| Alt + Shift + M | View the Markdown (raw text) |
| Ctrl + S | Save |
| Esc | Close the panel or go back to the formatting bar |

**Why not Ctrl + Alt?** On a Portuguese keyboard, AltGr is the same as Ctrl + Alt and types characters such as @, £ and €. So no shortcut uses Ctrl + Alt: headings use Ctrl + Shift + 1 to 6.

## See all the shortcuts

Press **Ctrl + /** to open the shortcut map. On a Portuguese keyboard "/" is Shift + 7; so the editor recognises the physical key: use the **-** key left of the right Shift (Ctrl + -).

## Result and check

Type "# Test", press Ctrl + Shift + 1 on a new line and watch the text become a heading. Press Ctrl + Z and the line goes back to what it was.

## Problems and limits

- Notes are included for everyone: PocketVault is free and has no plans.
- On the Desktop and in the Web local vault you cannot insert images in notes.
- In **Ver Markdown** (view Markdown), Ctrl + F may be handled by the browser (Web).
