---
id: PVH-ARTICLE-0054
title: Passkeys and two-step verification
slug: security/passkeys-and-two-step-verification
description: How the optional passkey and the Authenticator work on the Web account, and the local vault's two-step verification on the Desktop, and what each one protects.
category: seguranca
subcategory: conta-e-recuperacao
tags: [passkey, mfa, authenticator, security, account]
keywords: [passkey, Authenticator, TOTP, two-step verification, recovery codes, second factor]
synonyms: [2FA, MFA, two-factor authentication, sign in without a password]
intent: understand and set up the authentication factors of the account and the vault
type: concept
locale: en
platforms: [Web, Windows Desktop]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: '"Passkey (opcional)", a passkey lets you sign in on this device without typing the account password, messages when the browser or server lacks passkeys'
  - path: src/PocketVault.App/Views/TotpEnrolmentDialog.xaml
    evidence: local vault "Ativar verificação em dois passos", with the warning that it does not protect against copied vault files
  - path: src/PocketVault.App/Views/SecurityView.xaml
    evidence: '"Verificação em dois passos" row with Ativar… and Desativar…'
related: [PVH-ARTICLE-0004, PVH-ARTICLE-0040, PVH-ARTICLE-0048, PVH-GUIDE-0003]
prerequisites: []
limitations: ["passkey setup depends on the browser and the server supporting it; it was not recorded or rehearsed with a physical or system key", "the second-factor recovery codes are described in Recover an account and manage sign-in methods"]
changes: ["2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0054","locale":"pt-PT","sha256":"da63d0f03b014c604ec144b2ebc62a0763e47c84124acefcb40b5163c4dbc5de","product_version":"build não confirmada; textos lidos no código a 2026-12-05"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Summary

There are **three different things**, and they should not be mixed up:

| What | Where | What for |
| --- | --- | --- |
| **Authenticator** (6-digit code) | Web account | Second factor when signing in to the account |
| **Passkey** (optional) | Web account | Sign in on this device without typing the account password |
| **Vault two-step verification** (optional) | Desktop, **Definições › Segurança** (Settings › Security) | Ask for a code when unlocking the local vault |

None of them replaces the **master password**, which is the one that encrypts the vault ([Master password and account password](master-password-and-account-password.md)).

## Web account: password and Authenticator

When you create the account you link an Authenticator app ([Create your account on the Web](../getting-started/create-a-web-account.md)). Signing in asks for your email, account password and the code the app shows. Keep the **single-use recovery codes** for the second factor somewhere safe and off your phone: without them and without the app, the account may not be recoverable ([Recover an account and manage sign-in methods](../account/recover-and-manage-account.md)).

## Web account: passkey (optional)

A passkey lets you sign in **on this device** without typing the account password. It is offered as **Passkey (opcional)** during registration and you can skip it.

- If the browser does not support passkeys, the page says so and you can carry on without one.
- If the server does not yet have passkeys configured for its address, the page says so too, and you carry on with email, password and Authenticator.
- If passkey sign-in fails, the fallback is always email, password and Authenticator.

The passkey identifies you **to the account**. It does not open the vault: the master password is still asked for.

## Desktop: two-step verification of the local vault

In **Definições › Segurança**, the **Verificação em dois passos** row has **Ativar…** (Enable). The assistant asks you to:

1. scan the QR code with an authenticator app (or type the manual key);
2. type the code the app shows and confirm. Nothing is saved before the code is confirmed.

Precautions: a screenshot of the QR code is the whole factor; do not keep one. And this protection **does not apply if someone copies the vault files**: anyone with the files and the master password opens the vault without ever being asked for the code. A long master password is still what matters most.

## Real example: recovery codes

![Desktop Security page with two-step verification off and the Enable button.](/media/app-seguranca-pt-PT-1180.webp "Settings > Security on the Desktop.")

![Desktop Enable two-step verification window with the notice on what it protects and what it does not.](/media/app-autenticador-pt-PT-1180.webp "The notice before turning on the second factor.")

```video
web-codigos-recuperacao
```

## What to do if you lose a factor

- **Lost phone or app (Web account):** use a second-factor recovery code.
- **Forgotten master password:** only the [vault recovery kit](recovery-kit.md) replaces it.

## More screenshots

![Web account Security page, with the Authenticator and the recovery codes.](/media/web-conta-seguranca-pt-PT-1280.webp)

![Web account settings (real screenshot, with fictional data).](/media/web-conta-definicoes-pt-PT-1280.webp)

## To confirm in the application

- The exact text of the passkey flow in a specific browser and system.
- Local vault recovery when two-step verification is on and the phone is lost.
