---
id: PVH-ARTICLE-0011
title: Use the Web vault and sync with the Desktop
slug: getting-started/web-and-sync
description: A tutorial on signing in to the Web vault, unlocking it and syncing with the Desktop, with the availability limits.
category: comecar
subcategory: primeiros-passos
tags: [tutorial, web, sync, authenticator]
keywords: [Web vault, sign in, sync now]
synonyms: [sync, PocketVault Web]
intent: understand the Web vault screens and how to sync with the Desktop
type: tutorial
locale: en
platforms: [Web, Windows Desktop]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Components/Pages/Vault.razor
    evidence: sign-in screens, unlock and Web vault library
  - path: src/PocketVault.Web/Components/Pages/Account.razor
    evidence: '"Definições e conta" page, Authenticator and "Recuperação do MFA"'
  - path: src/PocketVault.Web/Client/security/account-page.js
    evidence: messages of the account page (Authenticator, recovery codes)
  - path: src/PocketVault.App/Views/SettingsView.xaml
    evidence: '"Sincronizar agora" button and sync conflicts'
  - path: src/PocketVault.App/ShellViewModel.cs
    evidence: sync messages ("✓ Sincronização concluída", conflicts)
  - path: docs/commercial-and-extension-decisions-2026-10-22.md
    evidence: "product direction: optional Cloud with equal technical quotas for every account"
related: [PVH-ARTICLE-0006, PVH-ARTICLE-0004, PVH-ARTICLE-0010]
prerequisites: [a test Web account; a test Desktop vault; made-up data]
limitations: [the hosted service is not confirmed as available to everyone; the code read was not rehearsed end to end in this work]
changes: ["2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0011","locale":"pt-PT","sha256":"22c3640a50cb1f6bd7dad389572ff425f5bde1d11ecb99afe04074ce129a0743","product_version":"build não confirmada; textos lidos no código da master (commit c767a896, 2026-11-10)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Goal

Understand how to sign in to and unlock the Web vault, and how to sync it with the Desktop.

## Availability

> **Status.** The Web and sync exist in the code, but **this article does not claim a hosted service is available** to everyone: end-to-end validation is still to be done. If the Desktop refuses to sync, the reason may be a technical quota or the connection (see "Problems"). Use made-up data.

## Before you start

- A Web account that has been created and confirmed (see [Create a Web account and sign up](create-a-web-account.md)).
- An authenticator app on your phone (the screen calls it "Authenticator") or a passkey.
- Two distinct secrets: the **account password** and the vault's **master password** (see below).

## Two passwords, two roles

The account password identifies you to the server and is sent to sign in. The master password encrypts the vault in your browser and is never sent. That is why they must differ, so the server cannot see the password that encrypts the vault. More context in [Master password and account password](../security/master-password-and-account-password.md).

## Part 1: sign in and unlock

1. On the **Entrar no PocketVault** (sign in) screen, type the **Email** and press **Continuar**. If your browser supports passkeys, the **Entrar com passkey** button appears first.
2. Type the **Password da conta** and press **Continuar**.
3. On the "Confirma com o Authenticator" screen, type the **Código do Authenticator** (the 6-digit code the app shows at that moment). Without access to the Authenticator, **Usar código de recuperação** asks for a **single-use recovery code**.
4. Next comes the "De volta ao teu espaço" screen ("Está tudo aqui. Só falta abrir." — it is all here, it only needs opening). Type the **Password principal** and press **Desbloquear**. Encryption and decryption happen in this browser.
5. The vault opens in a library with **Entradas** (entries), **Favoritos**, **Pastas** (folders), **Notas**, **Documentos**, **Conta e definições** and **Ajuda**. Under **Entradas**, **Nova entrada** opens the form with **Nome**, **Utilizador**, **Password**, **Website**, **Pasta** and **Notas**; **Guardar** saves. **Bloquear** locks the vault.

### Authenticator and recovery codes

Under **Conta e definições** (the "Definições e conta" page) you can **Configurar Authenticator** and, under "Recuperação do MFA", **Gerar códigos de recuperação**. The screen explains that they are eight single-use codes, that generating new ones invalidates the previous ones, and that they restore access to the account but "não substituem a password principal nem recuperam os dados do cofre" (they do not replace the master password nor recover the vault data). Keep them off the device.

## Part 2: link the Desktop and sync

The Desktop's local vault works without an account. To sync, first link the Desktop to your account **through the browser**, as [Link the Desktop to your Cloud account](link-desktop-to-cloud-account.md) explains. The Desktop never asks you for the email, the account password or the Authenticator code.

Once linked:

1. Open the vault on the Desktop and unlock it.
2. Press **Sincronizar agora** (sync now). The status shows "✓ Sincronização concluída".

### Conflicts

If the server refuses local changes, the status says "Sincronização concluída com conflitos. Resolve-os antes de alterar esses registos." and the **CONFLITOS DE SINCRONIZAÇÃO** section appears. Each conflict has three buttons: **Manter ambas** (keep both), **Manter local** (keep local) and **Usar servidor** (use server). **Usar servidor** discards the chosen local change and cannot be undone; **Manter local** and **Manter ambas** only publish at the next sync.

## Result and check

1. With the same account, open the Web vault, unlock it and check that a made-up entry created on the Desktop and synced appears under **Entradas**.
2. Then change the entry on one side, sync on the Desktop with **Sincronizar agora** and confirm the change on the other.

The Web has no sync button of its own in the code read: sync is triggered on the Desktop.

## Problems and limits

- "Desbloqueia o cofre antes de sincronizar." (unlock the vault before syncing): the Desktop vault is locked.
- "Esta instalação ainda não está ligada à tua conta, ou a ligação expirou…" (this installation is not linked to your account, or the link expired): use **Renovar agora** in the notice at the top of the window and try again (the link lasts 30 days).
- "Não foi possível sincronizar. Confirma o servidor e resolve conflitos pendentes.": a connection or transport failure, or pending conflicts.
- Sync does not replace a backup; see [Backup and sync: what changes?](../local-vault/backup-and-sync.md).
- Without the master password the vault cannot be opened, and nobody can recover it for you.

## To be confirmed in the app

- Whether the hosted Web service is available, and at which address. None of this is claimed here.
- The exact order and look of the screens on a real installation (passkey, recovery code and old-account upgrade).
- Whether the Desktop applies the technical quotas: they are described in [Technical limits and quotas](technical-limits-and-quotas.md) but were not verified in the product.
- Behaviour with several installations linked to the same account.

## Related articles

- [Use the browser extension with the Web vault](browser-extension.md)
- [Master password and account password](../security/master-password-and-account-password.md)
- [Backup and sync: what changes?](../local-vault/backup-and-sync.md)
