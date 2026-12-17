---
id: PVH-ARTICLE-0033
title: Troubleshooting
slug: getting-started/troubleshooting
description: "Fixes for the most common problems: sign-up, account link, forgotten master password, Windows warning, copying passwords and import."
category: comecar
subcategory: primeiros-passos
tags: [problems, account-link, recovery, windows, import]
keywords: [cannot sign in, forgot password, link failed, Windows warning, does not copy]
synonyms: [common errors, what to do if, does not work]
intent: quickly find what to do about a common problem without sharing secrets
type: troubleshooting
locale: en
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.App/Presentation/OnboardingViewModel.cs
    evidence: without the recovery kit, a forgotten master password cannot be recovered
  - path: docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md
    evidence: activation without Internet waits; only an explicit server refusal asks for activation again
  - path: docs/current-status.md
    evidence: only a 401 revokes activation; network failures, 400, 403, 429 and 5xx count as server unavailable
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: keys C, U and N only act with focus on the list or detail and never in a text field
related: [PVH-ARTICLE-0052, PVH-ARTICLE-0007]
prerequisites: []
limitations: ["it does not replace version-specific help; no fix here asks for or should receive passwords, codes or the vault"]
changes: ["2026-11-24: English translation of the Portuguese troubleshooting article"]
translation_source: {"id":"PVH-ARTICLE-0033","locale":"pt-PT","sha256":"0b0c17980b085364bdb76c2694617a154be2d28bd8cbf5d2ef82cf78886f9fec","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Before you start

Never send anyone the master password, the vault, recovery codes or screenshots with real data. To ask for help, read [Asking for help safely](../security/asking-for-help-safely.md).

## I cannot create the account on the Web

- **"O código não foi aceite." (the code was not accepted)** at the Authenticator step: check your phone clock (automatic and correct) and try the next code. If you already used this email, sign in; if you started over less than 10 minutes ago, wait for the period to end and register again.
- **Registration asks for an invitation or says "reserved for the owner".** Public registration is closed by default and only opens through explicit configuration.
- **The confirmation email does not arrive.** Check spam and use **Reenviar email de confirmação** on the **Concluir a conta académica** page.

Step by step with screenshots in [Create your account on the Web](create-a-web-account.md).

## The account link does not finish

- **No Internet:** linking an account (optional) waits until there is a connection. The local vault keeps working. Connect and try again.
- **The browser did not open or was closed:** choose to link the account in the Desktop again.
- **The Authenticator code was rejected:** check your phone clock and use the next code.
- **It was already activated and asked again:** that only happens when the server explicitly refuses the link (for example, it was revoked). A network failure does not do this.

The local vault needs no account or activation.

## I forgot the master password

Without the master password you cannot open the vault. If you generated the **recovery kit** (under **Definições › Segurança**), use it to set a new password: on the **Abrir cofre** screen, choose **Tenho um código de recuperação do cofre**. Without the kit, the vault's content cannot be recovered: that is the price of nobody, not even us, being able to open it for you. See [Vault recovery kit](../security/recovery-kit.md).

## I lost my phone or the Authenticator app

Use one of the account's **one-time recovery codes**, if you saved them. On the **Definições e conta** page there is a second-factor recovery section. Without them the account may not be recoverable; do not send codes to anyone.

## The Web vault does not show my data

In the **demo** (`/vault-demo`) data exists only in the tab and disappears when you reload: that is expected ([First steps in the Web vault](first-steps-in-the-web-vault.md)). In the real vault it should not happen: note what you saw, without real data, and send [feedback](send-feedback.md).

## Windows warned me when installing

That is expected: the installer does not yet have a publisher signature. Check the checksum and read the Portuguese article "Porque o Windows avisa ao instalar o PocketVault" (not yet translated).

## The password does not copy

- On the Desktop, choose **Copiar password** in the password detail.
- On the Web, the **C** shortcut only works with the list or detail focused, and never with the cursor in a text field. You can also use the copy button. See [Save, copy and edit passwords](../local-vault/save-copy-and-edit-passwords.md).

## Import failed

The Desktop importer recognises CSV from Google Password Manager (Chrome) and iCloud Passwords. Unknown formats are refused. Rehearse first with made-up data.

## Result and check

If the problem went away, repeat the action that failed. If it continues, describe it without real data (version, what you expected, what happened) and follow the article on asking for help.
