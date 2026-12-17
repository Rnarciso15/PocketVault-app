---
id: PVH-ARTICLE-0040
title: Create your account on the Web
slug: getting-started/create-a-web-account
description: "Step by step: create your PocketVault Web account with an email, an account password and the Authenticator app."
category: comecar
subcategory: conta-e-web
tags: [tutorial, web, account, sign up, authenticator, mfa]
keywords: [create account, register, sign up, Authenticator, TOTP, 6-digit code, second factor]
synonyms: [open an account, make an account, two-step verification, registration]
intent: create the Web account and link the Authenticator app
type: tutorial
locale: en
platforms: [Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Components/Pages/Vault.razor
    evidence: the three-step "Create your account" form (Account, Authenticator, Master password), and error texts
  - path: docs/decisions/ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md
    evidence: public registration closed by default; opened only by explicit configuration; no plans or payments
  - path: docs/help-portal/media/manifest.json
    evidence: origin and date of the screenshots and recording (throwaway local server, made-up data)
related: [PVH-ARTICLE-0042, PVH-ARTICLE-0004]
prerequisites: [an email address of yours; an Authenticator app on your phone (any 6-digit code app); a current browser]
limitations: ["screenshots and video were made on a throwaway local server with made-up data, not on the hosted service", "public registration is closed by default and only opens through explicit owner configuration"]
changes: ["2026-11-24: English translation of the Portuguese tutorial"]
translation_source: {"id":"PVH-ARTICLE-0040","locale":"pt-PT","sha256":"59f7a3ea702f76d304df9c08f7f9d00ee9394faeb6012bd1aacd98ef4b8e1c09","product_version":"build não confirmada; ecrãs e textos da master 19521cae (2026-11-24)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Summary

You will create your PocketVault Web account: email, account password and second factor (Authenticator). There are no plans or payments: the account is free.

## Prerequisites

- An email address you can read (you confirm it in another article).
- An Authenticator app on your phone.
- An **account password** of at least 12 characters, different from your vault master password. That is on purpose: the account password identifies you to the server; the master password encrypts the vault in your browser and never leaves it. See [Master password and account password](../security/master-password-and-account-password.md).

## Steps

1. Open the **Criar conta** (Create account) page of PocketVault Web (`/criar-conta`). If you see "Entrar no PocketVault" (Sign in), use the **Criar conta** link.
2. Type your **Email** and **Password da conta** (account password). The eye button shows the password so you can check it.
![PocketVault Web Create account form, step 1 of 3, with the email, the hidden account password and the email filled in.](/media/web-registo-conta-pt-PT-1280.webp "Step 1 of 3: Account. The email is made up.")

3. Press **Continuar** (Continue). You move to step 2 of 3, **Liga o Authenticator** (Link the Authenticator).
4. In your Authenticator app, scan the QR code (or choose "Abrir no Authenticator", or type the **Chave manual**, the manual key). The app now shows a 6-digit code that changes every 30 seconds.

![Step 2 of 3 of sign-up, Link the Authenticator, with the QR code, the manual key and the confirmation code field.](/media/web-registo-authenticator-pt-PT-1280.webp "Step 2 of 3: Authenticator. The QR code in this screenshot belongs to a test account that has since been deleted.")

5. Type the code in **Código de confirmação** (confirmation code) and press **Confirmar MFA**.
6. Next comes the **Concluir a conta académica** (Finish the academic account) page, where you confirm your email with the link you receive.

## Watch the recording

```video
web-criar-conta
```

## Expected result

Your account is created and the second factor is on, and you land on **Concluir a conta académica**. You do not enter the vault yet: first you finish the account (confirm your email). The form announces a third step, **Password principal** (master password), but it did not appear before the account was finished in the rehearsal; when it is asked is still to be confirmed.

## More screenshots

![Page to confirm the account email.](/media/web-registo-confirmar-email-pt-PT-1280.webp)

![Account state after registering.](/media/web-registo-depois-pt-PT-1280.webp)

## Common problems

- **"O código não foi aceite." (The code was not accepted.)** Check your phone clock (it must be correct and automatic) and try the next code. If you already used this email, sign in; if you started over less than 10 minutes ago, wait for the period to end and register again.

![Authenticator step showing the message "O código não foi aceite. Confirma a hora do telemóvel e tenta o código seguinte." below the Confirm MFA button.](/media/web-registo-codigo-recusado-pt-PT-1280.webp "The error message for a rejected code.")

- **The form says registration is not available.** Registration of new accounts may be temporarily closed. The form no longer asks for an invitation or setup code; try again later or contact support.
- **I lost my phone or the app.** Use one of your second-factor recovery codes, if you saved them.

## To be confirmed in the app

- The flow was recorded against a throwaway local server; the hosted service and the real confirmation email were not rehearsed.
- The steps after the Authenticator (master password and passkey) depend on the account state and were not recorded.
- It was not tested with a real phone Authenticator app (the code in the recording was computed from the manual key).

## See also

- [First steps in the Web vault](first-steps-in-the-web-vault.md)
