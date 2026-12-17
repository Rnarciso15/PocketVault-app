---
id: PVH-ARTICLE-0001
title: What is PocketVault, and where can you install it?
slug: getting-started/what-is-pocketvault
description: PocketVault is a free, open-source password manager for Windows, available on the Microsoft Store.
category: comecar
subcategory: primeiros-passos
tags: [desktop, vault, introduction, microsoft-store]
keywords: [password manager, local vault, install PocketVault, Microsoft Store]
synonyms: [password vault, PocketVault Desktop]
intent: understand what PocketVault is and where to install it
type: concept
locale: en
platforms: [Windows x64]
plans: []
feature_status: PARCIAL
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-16
translation_source: {"id":"PVH-ARTICLE-0001","locale":"pt-PT","sha256":"a5e05a9ff56aa8d31b4b76b517cd35ebdb91b3da036eee71738ff0fb99396c1f","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
sources:
  - path: docs/decisions/ADR-0091-lancamento-academico-publico.md
    evidence: the beta label is no longer the direction for the new academic version; historical beta releases retain their original facts
  - path: docs/releases/catalog.yml
    evidence: historical record of PocketVault Desktop 0.5.3-beta.1, its installer, and published SHA-256
  - path: docs/desktop-installation.md
    evidence: installer signing status at the original publication
related: [PVH-ARTICLE-0058, PVH-GUIDE-0001]
prerequisites: []
limitations: []
changes: ["2026-12-12: available on the Microsoft Store; removed the references to an academic version in preparation and to the historical beta"]
---
PocketVault is a free, open-source password manager for Windows. It keeps passwords, notes and documents in an encrypted vault on your computer.

## What you can do

- Use the local vault with no account and no Internet connection.
- Generate passwords, import CSV files and create encrypted backups.
- Optionally link an individual account to open the Web vault and sync between devices.
- Optionally use the browser extension to fill in passwords.

## Where to install

Install PocketVault from the [Microsoft Store](https://apps.microsoft.com/detail/9P9BGVMS9VXL). You need 64-bit Windows 10 (version 19041) or later. The Chrome extension has not been submitted to the Chrome Web Store yet: until then there is a ZIP for manual installation. See [Install PocketVault and take your vault to another computer](install-and-carry-your-vault.md).

## Price and licence

PocketVault is free and licensed under AGPL-3.0-only. If you want to help, you can make a voluntary donation on [Buy Me a Coffee](https://buymeacoffee.com/pocketvault); it unlocks nothing.

## Before you store important passwords

If you lose the master password and the recovery kit, nobody can recover the vault. Keep the recovery kit and a backup in a separate place.
