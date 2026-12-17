---
id: PVH-ARTICLE-0010
title: Use the browser extension with the Web vault
slug: getting-started/browser-extension
description: "A tutorial on the Chrome extension: signing in and unlocking, filling in with the icon in login fields, searching the whole vault, saving new passwords (\"Save password?\") and generating passwords, with the current limits."
category: comecar
subcategory: primeiros-passos
tags: [tutorial, extension, chrome, autofill, save password, search]
keywords: [extension, fill in password, icon in fields, Save password?, search the vault, switches, popup]
synonyms: [Chrome extension, PocketVault extension, autofill]
intent: use the extension popup and icon to fill in, search and save passwords from the Web vault
type: tutorial
locale: en
platforms: [Chrome]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "extension 0.1.0 (Manifest V3, Chrome 116 or later); state as of 2026-12-16, not yet submitted to the Chrome Web Store"
status: published
reviewed: 2026-12-16
sources:
  - path: src/PocketVault.BrowserExtension/_locales/en/messages.json
    evidence: popup, settings, field-icon, "Save password?" card and search texts
  - path: docs/decisions/ADR-0107-icone-do-pocketvault-nos-campos-de-login-2026-12-13.md
    evidence: PocketVault icon in login fields, off by default, with the sites permission requested when turned on
  - path: docs/decisions/ADR-0108-revisao-de-seguranca-da-escrita-da-extensao-2026-12-13.md
    evidence: the "Save password?" request and the addendum for searching the whole vault (name, username and host)
  - path: docs/release/chrome-web-store/CHROMEWEBSTORE.md
    evidence: permissions; store package prepared and not submitted
  - path: docs/release/extensao-zip-instalacao-manual-2026-12-12.md
    evidence: manual install by ZIP and its limits
related: [PVH-ARTICLE-0058, PVH-ARTICLE-0011, PVH-GUIDE-0006]
prerequisites: [a PocketVault Web account and Web vault already created (see the Web article); Chrome 116 or later with the extension installed]
limitations: ["it is not yet in the Chrome Web Store: installation is manual, by ZIP", "saving passwords only works once the server is prepared for extension writes and you turn the option on in Settings", "Edge is not validated", "keyboard, screen readers and the flow against the hosted server were not tried", "there is no mode linked to the Desktop's local vault"]
changes: ["2026-12-16: rewritten for the current extension: redesigned popup, search across the whole vault, icon in login fields, \"Save password?\" card, switches; removed the claims that saving was dormant", "2026-11-18: English translation added of the Portuguese tutorial, aligned with the PT and EN texts in _locales"]
translation_source: {"id":"PVH-ARTICLE-0010","locale":"pt-PT","sha256":"c8b9e2b2a2e4641c5181d6531f1964e10785f59d61499118ae37f35ce5c714ab","product_version":"extensão 0.1.0 (Manifest V3, Chrome 116 ou posterior); estado de 2026-12-16, ainda sem submissão à Chrome Web Store"}
---

> **Verification status.** Written from the extension code and from trials in Chrome 159 with synthetic data and a simulated server. Not yet tried against the hosted service: always check what you see on screen. The screenshots show the Portuguese interface; the extension follows your browser language.

## Goal

Understand what the extension does today and how to use it: sign in to PocketVault Web, unlock the vault, fill in a password with the icon in login fields or from the popup, search the whole vault, save a new password and generate passwords.

## Availability

The extension is a client of the **Web vault** (Manifest V3, Chrome 116 or later). The planned official channel is the **Chrome Web Store**, but it **has not been submitted yet**: until then, installation is manual, by ZIP (see [Install PocketVault and take your vault to another computer](install-and-carry-your-vault.md)). The extension appears in **Portuguese (Portugal)** or **English**, depending on your browser language.

The mode linked to the Desktop (a local vault without Internet) **does not exist**: in **Settings**, the "Desktop application (unavailable)" option is disabled.

## Prerequisites

- An account and a vault in PocketVault Web ([Web vault and sync with the Desktop](web-and-sync.md)).
- The extension installed and its icon pinned to the Chrome toolbar.
- Made-up data, if you are only trying it out.

## Steps

The popup is 380 px wide and has three tabs: **Passwords**, **Generator** and **Settings**. The header shows the account state ("Signed out" or "Signed in") and the vault state ("Locked", "Unlocking", "Unlocked").

### 1. Sign in

1. Open the popup. Signed out, it says "Sign in to PocketVault Web".
2. Press **Sign in**. The first time, Chrome asks permission for the extension to talk to the PocketVault server.
3. Press **Sign in** again and finish the authorisation in the browser window, with your account.
4. On success, the state becomes "Signed in". On failure: "Could not sign in."

### 2. Unlock the vault

1. Signed in, the popup shows "Unlock to continue" and "Your master password is used on this device to open the vault keys."
2. Press **Prepare unlock** and type the vault's **master password**. The eye shows or hides it.
3. Press **Unlock**. The state becomes "Unlocked".

The extension uses the master password temporarily on this device and **does not store it or send it to the server**. Lock the vault with **Lock vault** (on the Passwords tab).

![Extension popup with the vault locked, asking you to sign in and unlock.](/media/ext-popup-bloqueado-pt-PT-380.webp "Locked vault: no filling or searching until you unlock. Test data.")

### 3. Fill in a password

There are two ways, both only on **HTTPS** pages:

**From the popup.** Open the sign-in page and then the popup. Under "On this website" (shown in the screenshot as «Neste website») the passwords that match the site appear (for a site with none: "There are no passwords matching this website."). Press **Fill in** on the one you want: "Filled in. The form was not submitted."

![Extension popup with two synthetic passwords for the current site, each with a Fill in button and a three-dot menu.](/media/ext-popup-lista-pt-PT-380.webp "On this website: each entry has a full-width Fill in button and a ⋯ menu with Copy username and Copy password. Test data.")

**From the icon in login fields.** If you turn on **Show the icon in login fields** in Settings (off by default), a PocketVault icon appears inside sign-in and account-creation fields. Click it to open a list of the logins saved for that site and pick one: "Credentials filled in." In account-creation fields the menu can suggest a strong password ("Suggested strong password"), generated on this computer and **not saved** in PocketVault: copy it or save it before carrying on. If the vault is locked, the menu tells you to open PocketVault from the browser toolbar: **the master password is never requested on the page.**

In either case PocketVault **never submits the form** for you. Each entry has, in its ⋯ menu, **Copy username** and **Copy password** (the popup warns that the clipboard may stay readable by other applications).

**Subdomains.** Under **Matching**, **Include related subdomains** lets you use a password saved for another subdomain. Each fill in that situation asks for its own confirmation, because the site can read the filled-in fields.

### 4. Search the whole vault

1. On the **Passwords** tab, type in the "Search all passwords" field and press **Search**.
2. The search looks at the **name, username and address (host)**; it does not see notes, documents or the passwords' contents.
3. Each result has **Copy password** and **Copy username**. A search **never fills in** the site you are on: it is for copying from another site. **Clear** goes back to the current site's list.
4. If there are many results: "Showing the first N results. Refine your search."

![Extension popup with a search for "backup": one entry with Copy password and Copy username buttons.](/media/ext-popup-pesquisa-pt-PT-380.webp "Search across the whole vault: copies only, never fills in another site. Test data.")

### 5. Save a new password ("Save password?")

This feature comes **off** and is optional:

1. In **Settings › Save passwords**, turn on **Offer to save passwords when you sign in to sites**. Chrome asks permission for the extension to see form submissions on HTTPS sites. Without that permission the feature stays off.
2. After you sign in to a site with a new username and password, the **Save password?** card appears ("Save the password for [site] for [username] in your PocketVault vault."). If you already had that site with a different password, the card asks **Update password?**.
3. Choose **Save** (or **Edit** to change the name, username and folder first), **Not now** or **Never for this site**. Updating asks for a second confirmation, because it replaces the saved password.
4. The vault must be unlocked: if it is locked, the card says the password **was not saved or kept**.

The extension only reads the username and password when **you** submit a login form, and only encrypts and sends them if you accept. Sites you said "Never" to go on the **Sites that never ask to save** list, where you can remove them.

> This feature only works when the server is prepared for extension writes. If it is not, Settings says "Not available in this version" or the card warns that the password was not saved.

### 6. Generate a password

1. Choose **Generator**. The password is generated in this browser and needs no session or vault.
2. Adjust the **Length** (12 to 64 characters) and, if you like, **Exclude ambiguous characters**.
3. Press **Copy generated password**: "Password generated locally. No history was kept."

### 7. Settings and signing out

In **Settings** you find the vault source (PocketVault Web), the switches for the **icon in login fields** and for **saving passwords**, the list of sites that never ask, and **Account**, where **Sign out** ends the extension's session. The session is temporary. Turning a switch off releases the sites permission it asked for.

## Result and checking

After filling in a test password, the page has the fields filled in and the form unsubmitted. After **Lock vault**, the popup asks you to unlock again ("Unlock the vault to look for passwords.").

## Problems and limits

- "The session expired or was revoked. Sign in again." or "The server is unavailable.": sign in again or try later.
- The icon does not appear in a field: check that the page is HTTPS, the switch is on and Chrome granted the sites permission. Some unusual forms may not be recognised.
- "Without the sites permission the icon stays off": turn the switch on again and accept Chrome's prompt.
- A manual installation does not update itself.
- Do not send support screenshots with passwords, vaults or codes.

## To be confirmed

- Behaviour against the hosted server, with Authenticator or a passkey.
- Behaviour in Edge (the "Save password?" card test fails there), with screen readers and with the keyboard.
- The final Chrome Web Store page.

## Related articles

- [Install PocketVault and take your vault to another computer](install-and-carry-your-vault.md)
- [Web vault and sync with the Desktop](web-and-sync.md)
- [Master password and account password: what is the difference?](../security/master-password-and-account-password.md)
