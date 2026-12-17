---
id: PVH-ARTICLE-0043
title: Save, copy and edit passwords
slug: local-vault/save-copy-and-edit-passwords
description: "Tutorial to save a new password, find it, copy it safely and edit or delete it, on the Desktop and in the Web vault."
category: cofre-local
subcategory: passwords-e-notas
tags: [tutorial, passwords, copy, edit, desktop, web]
keywords: [new password, save password, copy password, edit password, delete password, search, clipboard]
synonyms: [entries, records, credentials, logins, saved accounts, add entry, delete entry]
intent: save, find, copy and change passwords day to day
type: tutorial
locale: en
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/EntryEditorView.xaml
    evidence: fields Nome, Utilizador ou e-mail, Password, Website, Pasta, Etiquetas and Notas; buttons Gerar, Guardar, Cancelar and Eliminar
  - path: src/PocketVault.App/Presentation/ShortcutCatalog.cs
    evidence: shortcuts Ctrl + N, Ctrl + K, Ctrl + Shift + C and Ctrl + L
  - path: tests/PocketVault.UnitTests/EntriesRenderTests.cs
    evidence: source of the list, detail, "copied" detail and editor renders (synthetic data)
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: copy password and user, edit and delete in the Web vault
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0044, PVH-ARTICLE-0046, PVH-ARTICLE-0047]
prerequisites: [an open vault (Desktop) or the Web vault demo; made-up data to practise with]
limitations: []
changes: ["2026-11-24: English translation of the Portuguese tutorial", "2026-12-12: reviewed against the interface texts in the code and published"]
translation_source: {"id":"PVH-ARTICLE-0043","locale":"pt-PT","sha256":"601e612bdcad09573e620bd4837565503b64cf0a7bfbb106b1735dd4f243b3aa","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

## Summary

A "password" in PocketVault is a record with a name, user, password and, if you want, a website, folder, tags and notes. Here you learn to save it, find it, copy it without typing it, and change it.

## Prerequisites

- An open vault on the Desktop ([Create your first vault](../getting-started/create-your-first-vault.md)).
- Use made-up data to practise.

## Save a new password

1. Under **Passwords**, press **Nova password** (New password) (or **Ctrl + N** on the Desktop).
2. Fill in **Nome** (name, required), **Utilizador ou e-mail** (user or email) and **Password**. **Gerar** (Generate) creates a strong password (see [Password generator](password-generator.md)). **Website**, **Pasta** (folder), **Etiquetas** (tags) and **Notas** (notes) are optional.
3. Press **Guardar** (Save) (or **Ctrl + Enter**). The status confirms "✓ Password guardada" (Password saved).

## Find and copy

1. Type part of the name, user or site in the search box ("Pesquisar por nome, utilizador ou site"; **Ctrl + K** on the Desktop).
2. Pick the result. The detail shows the user, the hidden password and the website.
3. Press **Copiar password** (Copy password). The status says for how many seconds the password stays copied ("Password copiada · limpa em 30 s" in the example) and PocketVault clears the clipboard after that. On the Desktop, **Ctrl + Shift + C** copies the selected password.

![Desktop list of made-up passwords with the GitHub password detail and the message Password copied, cleared in 30 s.](/media/desktop-password-copiada-pt-PT-1180.webp "Desktop: after copying, the status says when the clipboard is cleared.")

![Web vault demo with the Banco de exemplo password detail and the message Password copied.](/media/web-copiar-password-pt-PT-1280.webp "Web vault: the Copy password button.")

## Edit

1. Select the password and press **Editar** (Edit).
2. Change what you need. In **Password** (Desktop), the field says "Deixa em branco para manter a atual" (leave blank to keep the current one): only fill it in to change it.
3. Press **Guardar**. The change shows straight away in the detail.

![Desktop Edit password editor with the name Conta de exemplo, the user, the note to leave the password blank to keep the current one, the website, the folder and the tags.](/media/desktop-editar-password-pt-PT-1180.webp "Desktop: Edit password. The Delete button is at the bottom left.")

## Delete

In the editor, the **Eliminar** (Delete) button (Desktop) or the bin icon in the detail (Web) removes the password. It asks for confirmation. See [Backups](../local-vault/backup-and-sync.md) before deleting something you might need.

## Watch it

Desktop (screenshot sequence):

```video
desktop-primeiros-passos
```

Web vault: search and copy, then edit.

```video
web-pesquisar-e-copiar
```

```video
web-editar-password
```

## Real example: save and generate

![Desktop New password editor filled in with the example Municipal Library, the user, the hidden password and the site.](/media/app-nova-password-preenchida-pt-PT-1180.webp "New password with fictional data.")


## Expected result

The password shows in the list, is copied without typing it, and the clipboard is cleared after a while. After editing, the detail shows the new values.

## More screenshots

![Empty password list in a new vault, with the New password and Import buttons.](/media/app-passwords-vazio-pt-PT-1180.webp)

![Desktop New password editor, empty.](/media/app-nova-password-vazia-pt-PT-1180.webp)

![List with the first saved password and the Password saved message.](/media/app-passwords-lista-pt-PT-1180.webp)

## Common problems

- **"Dá um nome a esta password."** (Give this password a name.) The name is required.
- **"Introduz uma password."** (Enter a password.) A new password needs one.
- **I cannot paste.** The clipboard was cleared; copy again. On the Web, the **C** key only works with focus on the list or the detail.
- **I deleted by mistake.** Restore a backup; see [Backups](../local-vault/backup-and-sync.md).


## See also

- [Folders and favourites](folders-and-favourites.md)
- [Keyboard shortcuts](keyboard-shortcuts.md)
