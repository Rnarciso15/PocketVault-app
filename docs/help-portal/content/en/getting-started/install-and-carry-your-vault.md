---
id: PVH-ARTICLE-0058
title: Install PocketVault and take your vault to another computer
slug: getting-started/install-and-carry-your-vault
description: How to install the Desktop from the Microsoft Store, the Chrome extension (store or manual ZIP) and how to carry a copy of your vault on a USB stick to another computer, without running PocketVault from the stick.
category: comecar
subcategory: primeiros-passos
tags: [installation, microsoft store, extension, chrome, USB stick, backup, another computer]
keywords: [install PocketVault, Microsoft Store, Chrome extension, take the vault with me, USB stick, external copy, restore on another computer, portable version]
synonyms: [pen drive, external disk, move to a new computer, portable vault, portable install]
intent: install the Desktop and the extension and understand how to carry the vault to another computer with a backup
type: tutorial
locale: en
platforms: [Windows x64, Chrome]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "state as of 2026-12-16: Desktop with a Microsoft Store link published on the website; extension 0.1.0 not yet submitted to the Chrome Web Store"
status: published
reviewed: 2026-12-16
translation_source: {"id":"PVH-ARTICLE-0058","locale":"pt-PT","sha256":"3490ccd9d9d2653b9e510be5b5a72b2ea3b9aae34556f3dca9539ea687b3af5b","product_version":"estado de 2026-12-16: Desktop com ligação à Microsoft Store publicada no site; extensão 0.1.0 ainda sem submissão à Chrome Web Store"}
sources:
  - path: docs/decisions/ADR-0101-distribuicao-desktop-pela-microsoft-store-2026-12-05.md
    evidence: the Desktop is distributed only through the Microsoft Store (MSIX x64); no built-in updater in package mode
  - path: docs/decisions/ADR-0037-desktop-instalado-sem-creator.md
    evidence: the Desktop is an installed product; the portable install and the Creator were removed
  - path: src/PocketVault.App/Views/BackupsView.xaml
    evidence: '"Copy outside this computer" card (Choose folder…, Create external copy) and the list of backups on this computer with Restore… and Delete…'
  - path: src/PocketVault.Infrastructure/Backups/SqliteBackupService.cs
    evidence: the backup list reads only the PocketVault backup folder; restoring validates the file before replacing the vault
  - path: docs/release/extensao-zip-instalacao-manual-2026-12-12.md
    evidence: manual ZIP install in developer mode; no automatic updates; download still hidden on the website
  - path: docs/release/chrome-web-store/CHROMEWEBSTORE.md
    evidence: store package prepared and not submitted
related: [PVH-GUIDE-0001, PVH-ARTICLE-0009, PVH-ARTICLE-0010, PVH-ARTICLE-0048]
prerequisites: [Windows 10 or 11, 64-bit; a USB stick or external disk with free space; the vault's master password]
limitations: ["PocketVault does not run from a USB stick: the vault always lives in %LOCALAPPDATA%\\PocketVault on the computer where the Desktop is installed (ADR-0037)", "the Desktop version in the Store may be older than the current code, so some screens may differ", "the extension is not yet in the Chrome Web Store: manual installation is for people who received the official ZIP", "carrying the copy to another computer follows what the code allows, but the whole route has not yet been tried between two real computers"]
changes: ["2026-12-16: new article (installing the Desktop and the extension, and taking the vault to another computer through a backup)"]
---

## Summary

- The **Desktop** is installed from the **Microsoft Store** and keeps the encrypted vault **on your own computer**.
- The **Chrome extension** connects to your account's Web vault. It is not in the Chrome Web Store yet: until it is, there is a manual-install ZIP.
- To **take your vault to another computer** you use a **backup** on a USB stick. PocketVault **does not work from the stick**: there is no portable version.

## 1. Install the Desktop from the Microsoft Store

1. Open the official PocketVault page in the Microsoft Store from the "Microsoft Store" badge on the [official website](https://www.pocketvault.pt/en/). Check that the publisher is PocketVault.
2. Choose **Get** (or **Install**). Windows installs it and later updates it through the Store.
3. Open PocketVault from the Start menu. You do not need an account, activation or a licence: the local vault works without Internet.
4. Follow the [first-steps wizard](first-steps-wizard.md): create the vault with a long **master password**, keep the **recovery kit** (see [Vault recovery kit](../security/recovery-kit.md)) and make your first backup.

Requirements: 64-bit Windows 10 or 11 (x64). The old installer outside the Store is no longer the official channel.

![PocketVault Desktop Open vault screen with the master password field and the Open vault button.](/media/desktop-abrir-cofre-pt-PT-1180.webp "The vault is always opened with the master password. Test data.")

## 2. Install the Chrome extension

The extension fills in and saves passwords from your account's Web vault; it needs an account and a Web vault (see [Web vault and sync with the Desktop](web-and-sync.md)). All usage steps are in [Use the browser extension with the Web vault](browser-extension.md).

### From the Chrome Web Store

The planned official channel is the **Chrome Web Store**. At the time of this review, **the extension has not been submitted yet**: there is no store page or link. Once it is published, open the official page from the [PocketVault website](https://www.pocketvault.pt/en/), choose **Add to Chrome** and accept. This article is updated then.

### Manual installation (ZIP)

For people who received the official extension ZIP (for example `pocketvault-extension-0.1.0.zip`):

1. Check the file's **SHA-256** against the value shown next to the download. In PowerShell: `Get-FileHash .\pocketvault-extension-0.1.0.zip -Algorithm SHA256`.
2. Extract the ZIP to a folder you will keep (for example `Documents\PocketVault-extension`). `manifest.json` must be at the root of the folder.
3. In Chrome, open `chrome://extensions` and switch on **Developer mode**.
4. Choose **Load unpacked** and select the extracted folder.
5. Pin the PocketVault icon to the Chrome toolbar and open it to check the version.

A manual install **does not receive automatic updates** and Chrome shows a warning because developer mode is on. To update, repeat with the new ZIP in the same folder and use **Reload**. To remove it, use **Remove** in `chrome://extensions`; this does not delete your vault.

## 3. Take your vault to another computer

### What is not possible

PocketVault **cannot be run from a USB stick**. The vault always lives in `%LOCALAPPDATA%\PocketVault` on the computer where the Desktop is installed, never in the program folder or on an external drive (ADR-0037). Do not copy the vault folder by hand and do not install the program on the stick.

### What is possible: a backup on a USB stick

The backup is **encrypted** and only opens with your master password. So the stick can be lost without exposing your passwords, provided the master password is strong.

**On the source computer**

1. Plug in the stick and open PocketVault. Open **Backups**.
2. In the **Copy outside this computer** card (shown in the app as «Cópia fora deste computador»), press **Choose folder…** and select a folder on the stick.
3. Press **Create external copy**. PocketVault saves a full encrypted backup there, documents included (a `.pvbak-full` file).
4. When it finishes, eject the stick with **Safely remove hardware**.

**On the destination computer**

1. Install PocketVault from the Microsoft Store and create an empty starter vault (the Desktop needs an open vault to reach the **Backups** page).
2. Plug in the stick and copy the `.pvbak-full` file into PocketVault's backup folder: `%LOCALAPPDATA%\PocketVault\backups`.
3. Open the **Backups** page again (switch page and come back): the copy appears in the **Backups on this computer** list.
4. Select it and press **Restore…**. Confirm with the master password. Restoring **replaces the current vault** on this computer, which is why you use an empty one.
5. Open the vault with the **source vault's master password**: it is the one that opens the copy.

This route follows what the app does (the list reads the backup folder and restoring validates the file before replacing the vault), but it **has not yet been tried end to end between two computers**. Before relying on it, try it with a test vault and keep the original vault intact.

After restoring, **delete the copy on the stick** if you no longer need it, or keep it somewhere safe: it is still a copy of your vault.

### Alternative: the Web vault

If you have an account and sync set up, you can open the vault in a browser on any computer, with no stick. See [Web vault and sync with the Desktop](web-and-sync.md) and [Link the Desktop to your Cloud account](link-desktop-to-cloud-account.md).

### Exporting to another manager is not carrying the vault

**Backups › Export…** creates an **unencrypted** CSV with your passwords, to import into another manager. Do not use it to move your vault: delete it as soon as you have imported it.

## Expected result

On the destination computer, PocketVault opens with the master password and shows the same passwords, notes and documents as the copy. The stick keeps an encrypted copy that you can store or delete.

## Common problems

- **The copy does not appear in Backups.** Check that the file ends in `.pvbak` or `.pvbak-full`, that it sits directly in `%LOCALAPPDATA%\PocketVault\backups` (not in a subfolder), and open the **Backups** page again.
- **"The chosen drive is not available."** Plug in the stick or choose another folder.
- **"The external folder does not have enough space."** Free space on the stick: the full backup includes documents.
- **I forgot the master password.** The copy cannot be opened without it. Use the [recovery kit](../security/recovery-kit.md) on the source vault, if you have it.
- **I want a portable version.** It does not exist and is not planned: the vault has to stay on the computer where the Desktop is installed.

## To be confirmed in the app

- Restoring a copy that came from another computer, on the same Desktop version, end to end.
- Whether the Store gives out the `%LOCALAPPDATA%\PocketVault` folder without virtualisation on every supported Windows (ADR-0102).
- The final address of the PocketVault page in the Chrome Web Store.

## Related articles

- [Install PocketVault Desktop and create your vault](../desktop/install-and-activate.md)
- [Create and restore a backup](../local-vault/create-and-restore-a-backup.md)
- [Use the browser extension with the Web vault](browser-extension.md)
- [Vault recovery kit](../security/recovery-kit.md)
