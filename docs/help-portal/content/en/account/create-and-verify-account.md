---
id: PVH-GUIDE-0002
title: "Create an account, verify your email and sign in"
slug: account/create-and-verify-account
description: "Check whether sign-ups are open, verify your email and sign in with a second factor."
category: conta
subcategory: guias
type: how-to
locale: en
status: published
reviewed: "2026-12-16"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.Web/Auth/AccountAuthEndpoints.cs
    evidence: Feature behaviour and scope
related: [PVH-GUIDE-0011]
translation_source: {"id":"PVH-GUIDE-0002","locale":"pt-PT","sha256":"a249642f2b37d0167ae91df05c0fdccdedeb0973328c9599a01435f33634b545","product_version":"Estado público e candidato 0.5.4 em 2026-12-01"}
---

## Create an account
1. Open the [official sign-in page](https://www.pocketvault.pt/login) and choose **Create an account**. An invitation code or an owner code is no longer needed. If sign-up is not open on the service, the Desktop's local vault keeps working without an account.
2. If registration is available, fill in the requested fields and choose a unique account password.
3. Set up an authenticator app when prompted. Keep recovery codes somewhere protected and separate from the vault.

![PocketVault sign-in page on the official domain.](/media/help-login-054.webp)

## Verify your address
Open the verification email and use the HTTPS link to the official domain. If it does not arrive, check the address and spam folder, then use the resend option in the verification flow. Request a new link if the old one has expired. The password recovery page serves a different purpose.

## Sign in
Enter your email and account password. When prompted, use the current code from your authenticator app. If you already have a passkey for this domain, you can try that option. If it fails, use your password and second factor. To open a vault, use its vault master password.
