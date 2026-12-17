---
id: PVH-ARTICLE-0049
title: Delete your account
slug: security/delete-your-account
description: "What happens when you delete the Web account, what you need to keep first and how to confirm the deletion, which cannot be undone."
category: seguranca
subcategory: conta-e-recuperacao
tags: [tutorial, account, delete, privacy, gdpr]
keywords: [delete account, remove account, close account, ELIMINAR A MINHA CONTA, Eliminar definitivamente, remove my data]
synonyms: [erase my data, leave the service, right to erasure, cancel account]
intent: delete the account safely, after keeping a copy of what you want to keep
type: how-to
locale: en
platforms: [Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.Web/Components/Pages/Account.razor
    evidence: the "Eliminar a conta" panel with the warning, the "O que acontece" list, the confirmation fields and the "Eliminar definitivamente" button
  - path: src/PocketVault.Web/Client/security/account-deletion.js
    evidence: the deletion form logic and states
  - path: docs/decisions/ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md
    evidence: "what does not change: account deletion and GDPR for real testers"
related: [PVH-ARTICLE-0048]
prerequisites: [a Web account that is signed in; a backup of what you want to keep; the account password and the Authenticator or a recovery code]
limitations: []
changes: ["2026-11-24: English translation of the Portuguese how-to", "2026-12-12: reviewed against the interface texts in the code and published"]
translation_source: {"id":"PVH-ARTICLE-0049","locale":"pt-PT","sha256":"b8b9ea4317f083a011544047ad1da1f8153dddd6be9230f7dd213ea1d566dae3","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

## Summary

Deleting the account erases your **Web account**, the **encrypted vault** and the **documents stored on the server**. **There is no recovery.** The Desktop's local vault is something else: it stays on your computer.

## Before you start

1. **Keep a copy.** The page warns: export or keep a vault backup on the Desktop before continuing, because the action cannot be undone. See [Backups](../local-vault/backup-and-sync.md).
2. Have the **account password** and the **Authenticator** (or a one-time recovery code) at hand.
3. Read what happens: the account, the encrypted vault and the documents on the server are deleted. PocketVault is free: there are no subscriptions or billing.

## Steps

1. Sign in and open **Definições e conta** (`/account`).
2. In the **Eliminar a conta** (Delete the account) section, press **Eliminar a minha conta…** (Delete my account…).
3. Fill in the form: **Password da conta** (account password), **Código do Authenticator** (or the **código de recuperação de uso único**, one-time recovery code) and type the phrase **ELIMINAR A MINHA CONTA**.
4. Press **Eliminar definitivamente** (Delete permanently).

## Expected result

The account, the encrypted vault and the documents on the server are deleted and the session ends. You can no longer sign in with that account.

## Common problems

- **The button does nothing.** Every field must be filled in and the phrase must be typed exactly (capitals included).
- **The Authenticator code is rejected.** Check your phone clock and try the next one, or use a recovery code.
- **I only want to leave, not delete.** End the session instead of deleting the account; deleting is final.
- **I want my data before deleting.** Create a backup on the Desktop and export what you need.


## See also

- [Vault recovery kit](recovery-kit.md)
- [Asking for help safely](asking-for-help-safely.md)
