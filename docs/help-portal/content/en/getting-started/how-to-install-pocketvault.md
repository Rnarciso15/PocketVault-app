---
id: PVH-ARTICLE-0027
title: How to install PocketVault
slug: getting-started/how-to-install-pocketvault
description: Step-by-step guide to installing PocketVault on Windows from the Microsoft Store, with an image for each step.
category: comecar
subcategory: primeiros-passos
tags: [installation, windows, microsoft-store]
keywords: [install PocketVault, download PocketVault, Microsoft Store, Windows]
synonyms: [install PocketVault, where to download, setup]
intent: install PocketVault on Windows
type: how-to
locale: en
platforms: [Windows x64]
plans: []
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: marketing/index.html
    evidence: ligação oficial para o PocketVault na Microsoft Store e requisitos Windows 10 19041 ou superior
  - path: docs/decisions/ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md
    evidence: distribuição gratuita, sem comercialização
related: [PVH-ARTICLE-0002]
prerequisites: ["Windows 10 (version 19041) or later, 64-bit", "An Internet connection to download the app"]
limitations: []
changes: ["2026-12-12: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0027","locale":"pt-PT","sha256":"453ea0d15f1db740071bbb6d728d2deaea4b76221a1d0a4334c8b631dac57998","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---
## Summary

PocketVault installs from the Microsoft Store. It is free, the Store handles updates and you do not need a PocketVault account to use it.

![Official Microsoft Store badge.](/media/logo-microsoft-store-en.webp)

## What you will need

- A computer running Windows 10 (version 19041) or later, 64-bit.
- An Internet connection to download the app. Once installed, the local vault works without Internet.

## Steps

1. Open the [PocketVault page on the Microsoft Store](https://apps.microsoft.com/detail/9P9BGVMS9VXL). The page shows an **Install** button.

![PocketVault page on the Microsoft Store, with the Install button and the Security category.](/media/store-pagina-pt-PT-1600.webp "Step 1: the PocketVault page on the Microsoft Store.")

2. Press **Install**. Windows opens the Microsoft Store app on the PocketVault page; if asked, press **Install** (or **Get**) there too.
3. Wait for the Store to finish downloading. The app appears in the Start menu as **PocketVault**.
4. Open PocketVault. On a computer with no vault, the **Criar cofre** (Create vault) screen appears.

![Desktop Create vault screen, with the Master password and Confirm password fields and the Create vault button.](/media/desktop-criar-cofre-pt-PT-1180.webp "Step 4: the first PocketVault screen.")

5. Follow the guide [Create your first vault and save a password](create-your-first-vault.md) to choose your master password and save your first password.

## Result and check

PocketVault opens on the **Criar cofre** screen. If it does not, check that the installation finished in the Microsoft Store.

## Problems and limits

- The **Install** button does not appear: check that Windows is 64-bit and version 19041 or later.
- Install PocketVault only from the Microsoft Store. Do not download it from other places.
- Do not send your vault, passwords or screenshots with real data to support.

## Related articles

- [Create your first vault and save a password](create-your-first-vault.md)
- [What is PocketVault and where do I install it?](what-is-pocketvault.md)
