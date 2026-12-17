---
id: PVH-ARTICLE-0045
title: Store documents in the vault
slug: local-vault/store-documents-in-the-vault
description: "How to add, view, export and delete encrypted documents on the Desktop, the per-file limit and what happens when you export or open a document outside the vault."
category: cofre-local
subcategory: passwords-e-notas
tags: [tutorial, documents, files, encryption, desktop]
keywords: [documents, add document, export document, PDF, image, 250 MB, attachments, encrypted]
synonyms: [store files, attach PDF, keep a contract, encrypted files, document vault, passport]
intent: keep a file inside the vault and know the precautions when exporting it
type: how-to
locale: en
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/DocumentsView.xaml
    evidence: list, search and sort (Recentes, Nome, Maiores), Adicionar documento, Exportar, Apagar, "Até 250 MB por documento" and the unencrypted-copy warning
  - path: src/PocketVault.App/Views/OpenOutsideDialog.xaml
    evidence: dialog when opening a document outside the vault
  - path: src/PocketVault.App/Views/MissingDocumentsDialog.xaml
    evidence: missing documents when restoring a backup
  - path: docs/help-portal/content/pt-PT/comecar/limites-tecnicos.md
    evidence: local notes and documents are included for everyone; no plans
related: [PVH-ARTICLE-0043]
prerequisites: [an open vault on the Desktop; a test file with no real data]
limitations: []
changes: ["2026-11-24: English translation of the Portuguese how-to", "2026-12-12: reviewed against the interface texts in the code and published"]
translation_source: {"id":"PVH-ARTICLE-0045","locale":"pt-PT","sha256":"9b5ccff0d776dedadb179764d2ad3c85dc901fa45555f5b00ac42189da6601be","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

## Summary

**Documentos** (Documents) keeps files (PDF, images…) **encrypted** inside the vault, on this computer. They accept up to **250 MB per document**. You can link them to passwords and export them when you need to.

## Prerequisites

- A test file. Do not use real documents to practise.

## Steps

1. In the side menu, group **CONTEÚDO**, choose **Documentos**. You see the list with name, size and date, a search box and the sort order **Recentes**, **Nome** or **Maiores** (recent, name, largest).
2. Press **Adicionar documento** (Add document) and pick the file. Saving a document updates the vault format, once (PocketVault tells you).
3. Pick a document to see the detail: name, type, size, date and how many passwords it is linked to ("Associado a N passwords"). You can change the name and description and press **Guardar detalhes** (Save details).
4. To take a copy, press **Exportar…** (Export). To remove it, press **Apagar** (Delete).

![Desktop Documents page with three made-up documents (one with a missing file), the search, the Recent sort order and the detail of the file Passaporte.png with the Export and Delete buttons.](/media/desktop-documentos-pt-PT-1180.webp "Desktop: Documents, with made-up files.")

## Careful: exporting and opening outside the vault

**Exporting** and **opening outside the vault** create a **copy without encryption outside the vault**. Anyone with access to the computer can read that copy. Delete it when you finish and empty the recycle bin. The app tries to clean temporary copies ("Tentar limpar agora", Try to clean now).

## Expected result

The document appears in the list with its size and date. It is encrypted inside the vault and included in complete backups (see [Backups](backup-and-sync.md)).

## More screenshots

![Desktop Documents page in a new vault, with the button to add a document and the search.](/media/app-documentos-pt-PT-1180.webp)

## Common problems

- **"Ficheiro em falta" (file missing).** The document's content is not in the vault (for example, an old backup with only the database). The app offers to list missing documents when you restore.
- **The Add button is not available.** Check that the vault is open and unlocked; see [Technical limits and quotas](../getting-started/technical-limits-and-quotas.md).
- **The file is too big.** The limit is 250 MB per document.


## See also

- [Backups](backup-and-sync.md)
