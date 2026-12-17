---
id: PVH-ARTICLE-0047
title: Keyboard shortcuts
slug: local-vault/keyboard-shortcuts
description: "List of the Desktop, notes editor and Web vault shortcuts, including Ctrl + Shift + 1 to 6 for headings and why none uses Ctrl + Alt."
category: cofre-local
subcategory: ferramentas
tags: [reference, shortcuts, keyboard, desktop, web, notes]
keywords: [shortcuts, Ctrl + K, Ctrl + N, Ctrl + L, Ctrl + Shift + C, Ctrl + Shift + 1, headings, copy password, lock]
synonyms: [hotkeys, keyboard commands, editor shortcuts, shortcut map]
intent: quickly find the key for a frequent action
type: reference
locale: en
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Presentation/ShortcutCatalog.cs
    evidence: Desktop shortcuts (Ctrl + N, Ctrl + K, Ctrl + Shift + C, Ctrl + L, Ctrl + Enter)
  - path: docs/markdown-editor-shortcuts-wpf-2026-11-11.md
    evidence: Desktop notes editor shortcut contract; none uses Ctrl + Alt because of AltGr
  - path: docs/markdown-editor-shortcuts-2026-11-11.md
    evidence: Web shortcut contract and shortcuts shared with the Desktop
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: keys C, U and N in the Web vault, only with focus on the list or the detail
related: [PVH-ARTICLE-0043, PVH-ARTICLE-0046]
prerequisites: []
limitations: []
changes: ["2026-11-24: English translation of the Portuguese reference", "2026-12-12: reviewed against the interface texts in the code and published"]
translation_source: {"id":"PVH-ARTICLE-0047","locale":"pt-PT","sha256":"b06610bc881e11bf5ae0cdb78fea2821ee40691d734c228f3fc47346839224a8","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

## Summary

Almost everything you do in PocketVault has a key. This page gathers the main ones. **No shortcut uses Ctrl + Alt**: on a Portuguese keyboard, AltGr is the same as Ctrl + Alt and types characters such as @, £ and €.

Real Desktop recording (synthetic data): “Settings” → “General” → keyboard shortcut list.

```video
app-atalhos
```

## Desktop: vault

| Shortcut | Does |
| --- | --- |
| Ctrl + N | New password |
| Ctrl + K | Search |
| Ctrl + Enter | Save the password in the editor |
| Ctrl + Shift + C | Copy the selected password |
| Ctrl + L | Lock the vault |

## Desktop: notes editor

| Shortcut | Does |
| --- | --- |
| Ctrl + B / Ctrl + I / Ctrl + E | Bold / italic / inline code |
| Ctrl + Shift + X | Strikethrough |
| **Ctrl + Shift + 1 to 6** | **Heading 1 to 6** |
| Ctrl + Shift + 7 / 8 / 9 | Numbered / bulleted / task list |
| Ctrl + Shift + . | Quote |
| Ctrl + Enter | Tick or untick a task |
| Ctrl + K | Insert or edit a link |
| Ctrl + F / Ctrl + H | Find / replace (F3 and Shift + F3 jump between matches) |
| Ctrl + Z / Ctrl + Y | Undo / redo |
| Alt + Shift + M | View the Markdown |
| Ctrl + S | Save |
| Ctrl + / | Open the shortcut map (on a Portuguese keyboard, the **-** key left of the right Shift) |
| Esc | Close the panel or go back to the formatting bar |

## Web vault

With focus on the **list** or the **detail** (never in a text field):

| Key | Does |
| --- | --- |
| C | Copy the password |
| U | Copy the user |
| N | New password |
| Ctrl + K | Search |

## Expected result

You can do the main actions without taking your hands off the keyboard.

## Common problems

- **The key does nothing on the Web.** Focus must be on the list or the detail; inside a text field the keys type.
- **Ctrl + / does not open the map.** On a Portuguese keyboard, use the **-** key (left of the right Shift).
- **The shortcut clashes with the browser or Windows.** In "Ver Markdown" (view Markdown), Ctrl + F may be handled by the browser (Web).


## See also

- [Save, copy and edit passwords](save-copy-and-edit-passwords.md)
- [Password generator](password-generator.md)
