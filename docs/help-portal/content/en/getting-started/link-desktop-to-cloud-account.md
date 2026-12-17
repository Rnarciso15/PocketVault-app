---
id: PVH-ARTICLE-0053
title: Link the Desktop to your Cloud account (optional)
slug: getting-started/link-desktop-to-cloud-account
description: How to link the Desktop to your account through the browser, what the link allows, how to renew it and how to unlink it, without ever typing your account password into the app.
category: comecar
subcategory: conta-e-web
tags: [tutorial, account, cloud, sync, desktop]
keywords: [link account, Ligar conta, Desligar conta, PKCE, browser, renew link, sync Desktop]
synonyms: [connect account, sign in on Desktop, account link, connect to the cloud]
intent: link the Desktop to the Cloud account without typing the account password into the app
type: how-to
locale: en
platforms: [Windows Desktop, Web]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md
    evidence: account link through the browser (PKCE, 30-day device token), renewal banner 7 days before expiry, 2026-12-04 addendum (the local vault opens without an account or activation)
  - path: docs/current-status.md
    evidence: '"Desktop without activation, 2026-12-04"; still to be validated on a clean Windows'
  - path: src/PocketVault.App/Presentation/ConnectionRenewalViewModel.cs
    evidence: '"Renovar agora" reuses "Ligar conta"; email, password and MFA never pass through the app'
related: [PVH-ARTICLE-0004, PVH-ARTICLE-0052, PVH-GUIDE-0005]
prerequisites: [a Web account already created and confirmed; the Desktop open; a browser]
limitations: ["linking to a real hosted service was not rehearsed: the flow was read in the code and tests", "the local vault never depends on this link"]
changes: ["2026-12-05: English translation of the Portuguese how-to"]
translation_source: {"id":"PVH-ARTICLE-0053","locale":"pt-PT","sha256":"cdc3f3a5453cad6ffdfd6dc99dd4445179e721547cd20797c41faabbf8d3818f","product_version":"build não confirmada; comportamento lido no código e nos ADR a 2026-12-05"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Summary

The Desktop **local vault** works **without an account, without activation and without Internet**. Linking an account is optional and only serves the **Cloud**: encrypted sync and access to the Web vault. The link is made **in the browser**; the Desktop never receives your email, account password or Authenticator code.

## Before you start

- A Web account that is created and confirmed ([Create your account on the Web](create-a-web-account.md)).
- Your vault **master password** at hand. The account does not replace or recover it ([Master password and account password](../security/master-password-and-account-password.md)).

## Steps

1. In the Desktop, with the vault open, go to the **Account** page and choose **Ligar conta** (Link account).
2. PocketVault opens your default browser on a service authorisation page. Check that the address belongs to the official PocketVault service before typing anything; if in doubt, stop.
3. Sign in with your email, account password and Authenticator code (or with a passkey, if you set one up), and accept the consent.
4. The browser hands the result back to the Desktop through a local address (`127.0.0.1`) with PKCE verification: only the application that started the request can complete it.
5. Return to the Desktop. The account is linked **on this device**; sync can now be used ([Use the Web vault and sync with the Desktop](../sync/sync-devices.md)).

## Expected result

The Account page shows the link as made. The local vault keeps opening exactly as before, with the master password.

## Renew and unlink

- The link lasts **30 days**. Seven days before it expires the Desktop shows a banner with **Renovar agora** (Renew now); the button repeats the browser flow and only accepts **the same account**.
- If the link expires, offline use is **not blocked**: only sync waits for you to renew.
- **Desligar conta neste dispositivo** (Unlink account on this device) removes the link from this computer. It does not delete the local vault or data already stored in the Cloud (for that, see [Delete your account](../security/delete-your-account.md)).
- You can also remove a device on the account page on the Web.

## Common problems

- **The browser did not open:** choose **Ligar conta** again. A blocker or a company policy may stop the browser opening local links.
- **No Internet:** the link waits. The local vault stays usable.
- **Authenticator code refused:** check the phone's automatic time and use the next code.

More answers in [Troubleshooting](troubleshooting.md).

## To confirm in the application

- The exact texts of the buttons and the renewal banner on a clean install.
- Behaviour with the real hosted service, including expiry and revocation.
