---
id: PVH-GUIDE-0003
title: "Recover an account and manage sign-in methods"
slug: account/recover-and-manage-account
description: "Account passwords, passkeys, two-factor authentication, sessions and devices."
category: conta
subcategory: guias
type: how-to
locale: en
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.Web.Application/Auth/AccountEmailService.cs
    evidence: Feature behaviour and scope
related: [PVH-GUIDE-0011]
translation_source: {"id": "PVH-GUIDE-0003", "locale": "pt-PT", "sha256": "d949248aacd09bb57ec3f10995cfe726545537e9f271d570541b89a57eef1fb3", "product_version": "Estado público e candidato 0.5.4 em 2026-12-01"}
---

## If you forgot your account password
1. Open the recovery option from the official sign-in page.
2. Request a link for your verified address. The site gives a generic response to protect account privacy.
3. Open the most recent link and set a new password. Sign in again with your second factor. This process does not change your vault keys.

## Authenticator apps and passkeys
If codes are rejected, enable automatic time on your device and try a fresh code before it expires. If you lost access to the app, try a recovery code you saved. To add a passkey, use your account’s security settings in a compatible browser and confirm the action with your existing factor. A passkey is bound to the domain where it was registered. A passkey failure on the public site may require the alternative sign-in method while the service configuration is corrected.

## Change details and remove access
Once signed in, look in your account settings to change your password or address. Keep access to both inboxes until you verify the new address. Revoke sessions and devices you do not recognise where your version offers those controls. Before deleting your account, check the consequences and export what you want to keep. Account deletion cannot recover a vault.
