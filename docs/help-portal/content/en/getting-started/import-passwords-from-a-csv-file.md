---
id: PVH-ARTICLE-0021
title: Import passwords from a CSV file
slug: getting-started/import-passwords-from-a-csv-file
description: How to import passwords from Chrome/Google Password Manager or Apple Passwords with a CSV file, preview the rows before importing and delete the file afterwards.
category: comecar
subcategory: primeiros-passos
tags: [import, csv, chrome, apple, migration]
keywords: [import passwords, CSV, Google Password Manager, Chrome, Apple Passwords, iCloud, migrate, duplicates]
synonyms: [migrate passwords, bring passwords, import from the browser, import from Chrome]
intent: bring passwords from another manager into the Desktop vault safely
type: tutorial
locale: en
platforms: [Windows Desktop]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.App/Views/ImportView.xaml
    evidence: sources Google Password Manager (Chrome and Android) and Apple Passwords; preview; backup before writing; duplicates skipped; cancel; delete the CSV
related: [PVH-ARTICLE-0033, PVH-ARTICLE-0007]
prerequisites: [the Desktop with the vault open; a CSV file exported from the source]
limitations: ["only two source formats are recognised: Google Password Manager (Chrome and Android) and Apple Passwords (iPhone, iPad and Mac)", "Edge, Firefox, Bitwarden, 1Password, LastPass and KeePass have no dedicated support: a CSV in those formats may be refused", "the flow was read in the code and not rehearsed with real files"]
changes: ["2026-12-05: English translation of the Portuguese tutorial"]
translation_source: {"id":"PVH-ARTICLE-0021","locale":"pt-PT","sha256":"59abb4f1fdfc4af633e273fd7867fff18b1eba2741aa38a46fce706c005a6b96","product_version":"build não confirmada; ecrã de importação lido no código a 2026-12-05"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Summary

The Desktop imports passwords from a **CSV** file. Before writing anything it makes a **vault backup**; existing passwords are **never deleted or replaced** unless you choose. The file is read once, is not copied into PocketVault and its path is not stored.

## Important warning

An exported CSV holds **every password in plain text**. Use it only as long as needed, and **delete it at the end and empty the recycle bin**. To practise, use a file with made-up data.

## Steps

1. At the source, export the passwords to CSV:
   - **Chrome or Android:** Google Password Manager › Settings › Export passwords.
   - **iPhone, iPad or Mac:** Apple Passwords › export.
2. In PocketVault Desktop open **Importar passwords** (Import passwords) and answer **De onde vêm as tuas passwords?** (Where do your passwords come from?): choose **Google Password Manager** or **Palavras-passe da Apple** (Apple Passwords).
3. Drag the file into the window or press **Escolher ficheiro** (Choose file). If you picked the wrong file, use **Trocar** (Swap).
4. Review the row preview and press **Continuar** (Continue). You are at **Pronto para importar** (Ready to import).
5. Press **Importar** (Import). You can **Cancelar importação**: what has already come in stays and the backup made beforehand remains available.
6. If there are **repeated passwords** (same site and user), they were skipped and the one already in the vault stayed. Tick the ones you want to swap for the file's password and use **Substituir pelas passwords do ficheiro**.
7. **Delete the CSV file now** and empty the Windows recycle bin.

## Real example on the Desktop

![Step 2 of Import on the Desktop with the file passwords-exemplo.csv chosen and the note that the file is read once.](/media/app-importar-ficheiro-escolhido-pt-PT-1180.webp "The CSV file is read once and not copied.")


After importing, delete the CSV: it holds readable passwords.

## Expected result

The entries appear in the vault list. Rows that could not be used are listed under **Linhas não importadas** (Rows not imported), with the reason, without affecting the rest.

## More screenshots

![Step 1 of Import on the Desktop: choose where the passwords come from.](/media/app-importar-origem-pt-PT-1180.webp)

![Step 2 of Import: drag or choose the CSV file.](/media/app-importar-ficheiro-pt-PT-1180.webp)

![Next Import step, with the CSV file chosen.](/media/app-importar-confirmar-pt-PT-1180.webp)

## Common problems

- **"Não foi possível usar este ficheiro" (This file could not be used):** the format is not that of the chosen source. Check the source or export again. Unknown formats are refused without importing anything.
- **I imported the wrong file:** restore the backup made before the import ([Create and restore a backup](../local-vault/backup-and-sync.md)).
- **Fields are missing:** the CSV only carries what the source exports (site, user, password and notes, depending on the source).

## To confirm in the application

- The exact headers accepted with real files from each source.
- Behaviour with very large files.
