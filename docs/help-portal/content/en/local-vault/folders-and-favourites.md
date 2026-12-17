---
id: PVH-ARTICLE-0044
title: Folders and favourites
slug: local-vault/folders-and-favourites
description: "How to organise passwords into folders and mark the most used ones as favourites, on the Desktop and in the Web vault, with screenshots and a video."
category: cofre-local
subcategory: passwords-e-notas
tags: [tutorial, folders, favourites, organise, desktop, web]
keywords: [folder, new folder, rename folder, favourite, star, organise passwords, group]
synonyms: [categories, tags, mark as favourite, most used passwords, favourite entries, put in a folder]
intent: group passwords into folders and quickly find the favourites
type: tutorial
locale: en
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/FavoritesView.xaml
    evidence: the Favoritos page ("Marca a estrela numa password para a encontrares aqui.")
  - path: src/PocketVault.App/Views/CategoriesView.xaml
    evidence: the Pastas page ("Uma pasta nasce quando guardas uma password com um nome novo no campo Pasta.")
  - path: src/PocketVault.App/Views/RenameFolderDialog.xaml
    evidence: dialog to rename a folder
  - path: src/PocketVault.Web/Components/Pages/Vault.razor
    evidence: the Pasta field with "Nova pasta…", the Favorito checkbox and the Favoritos and Pastas navigation
related: [PVH-ARTICLE-0043]
prerequisites: [an open vault with a few made-up passwords]
limitations: []
changes: ["2026-11-24: English translation of the Portuguese tutorial", "2026-12-12: reviewed against the interface texts in the code and published"]
translation_source: {"id":"PVH-ARTICLE-0044","locale":"pt-PT","sha256":"75f7d712f081a26d5d89187384779ce5de9e72418b697fd8cf652ce75f4bc231","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

## Summary

A **folder** groups passwords; a **favourite** is a password with a star, which also shows in a list of its own. You can use both at once.

## Steps: folders

1. When you save or edit a password, open the **Pasta** (folder) field. Pick an existing folder or, on the Desktop, type a new name; in the Web vault, pick "Nova pasta…" (new folder) and type the name. **A folder is created when you save a password with a new name.**
2. Under **Pastas** (Folders) you see every folder with its number of passwords, and "Sem pasta" (no folder) for the rest. Pick a folder to see the passwords in it.

![Desktop Folders page with five made-up folders (one with a long name, Casa, Compras, Pessoal and Trabalho), the number of passwords in each and the No folder line.](/media/desktop-pastas-pt-PT-1180.webp "Desktop: Folders, with made-up names and data.")

3. To rename a folder, use the pencil next to the name of the open folder (Desktop). All its passwords move to the new name.

![Web vault demo Folders page with the folders Casa, Pessoal and Trabalho.](/media/web-pastas-pt-PT-1280.webp "Web vault: Folders.")

## Steps: favourites

1. On the password, tick **Favorito** (the star). On the Desktop the editor and detail have the star; on the Web the **Favorito** checkbox is in the form.
2. Open **Favoritos** in the side menu. The list only shows starred passwords. When there are none it says "Marca a estrela numa password para a encontrares aqui." (Star a password to find it here.)
3. To stop being a favourite, remove the star.

![Desktop Favourites page with three favourite passwords (GitHub, Gmail and Spotify) and the hint to star a password.](/media/desktop-favoritos-pt-PT-1180.webp "Desktop: Favourites.")

![Web vault Favourites page with two favourite passwords.](/media/web-favoritos-pt-PT-1280.webp "Web vault: Favourites.")

## Watch it

Web vault: create a folder, tick a favourite and see both lists.

```video
web-pastas-e-favoritos
```

## Expected result

The password shows in the folder you chose and, if starred, in Favourites. Search still finds it by name, user or site.

## Common problems

- **The folder disappeared.** A folder with no passwords stops showing: it lives through the passwords it holds. Type the folder name again when you save a password.
- **I spelt the folder differently and now there are two.** Edit the passwords into the right folder (or rename one of them on the Desktop).
- **I do not see Favourites.** Star at least one password.


## See also

- [Save, copy and edit passwords](save-copy-and-edit-passwords.md)
- [Password generator](password-generator.md)
