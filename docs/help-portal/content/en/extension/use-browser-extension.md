---
id: PVH-GUIDE-0006
title: "Use the browser extension safely"
slug: extension/use-browser-extension
description: "Where to get the extension, how to connect it and what to do when autofill fails."
category: extensao
subcategory: guias
type: how-to
locale: en
status: published
reviewed: "2026-12-16"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.BrowserExtension/manifest.json
    evidence: Feature behaviour and scope
related: [PVH-GUIDE-0011]
translation_source: {"id":"PVH-GUIDE-0006","locale":"pt-PT","sha256":"bb62e4d734664e20fd97740c0da2fd281ba9f129f1f7b34c5b99025489876d8b","product_version":"Estado público e candidato 0.5.4 em 2026-12-01"}
---

## Check availability
The Chrome extension connects to your account's **Web vault**. The planned official channel is the Chrome Web Store, not yet submitted; until then there is a manual-install ZIP. Do not install copies found through search: use only what the [official website](https://www.pocketvault.pt/en/) points to. Step by step in [Install PocketVault and take your vault to another computer](../getting-started/install-and-carry-your-vault.md).

## Sign in, unlock and fill in
1. Open the extension, press **Sign in** and finish the authorisation in the browser window, on the official domain.
2. Unlock the vault with the master password (used only on this device).
3. On an HTTPS page, use the **PocketVault icon** in login fields (if you turned it on in Settings) or **Fill in** in the popup. Check the domain before choosing. PocketVault never submits the form for you.
4. For another page, **search the whole vault** in the popup (name, username and site) and copy the username or password.

The full walkthrough, including the **Save password?** card, is in [Use the browser extension with the Web vault](../getting-started/browser-extension.md).

## If autofill does not work
Check that the page is HTTPS, that the vault is unlocked and that you granted the sites permission when you turned on the icon in fields. A form in an iframe or across several steps may need manual filling. Do not widen permissions to fix a single site: copy the username and password from the popup after checking the address.
