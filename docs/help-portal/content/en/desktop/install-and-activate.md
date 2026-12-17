---
id: PVH-GUIDE-0001
title: "Install PocketVault Desktop and create your vault"
slug: desktop/install-and-activate
description: "Install PocketVault Desktop from the Microsoft Store (Windows x64) and create your first vault, without an account, activation or licence."
category: desktop
subcategory: guias
type: how-to
locale: en
status: published
reviewed: "2026-12-16"
product_version: "State as of 2026-12-16: Desktop distributed through the Microsoft Store (MSIX x64), without an account or activation; the Store version may be older than the current code"
sources:
  - path: docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md
    evidence: Feature behaviour and scope
  - path: docs/decisions/ADR-0101-distribuicao-desktop-pela-microsoft-store-2026-12-05.md
    evidence: distribution through the Microsoft Store as MSIX x64, with updates managed by the Store
related: [PVH-GUIDE-0011, PVH-ARTICLE-0002, PVH-ARTICLE-0053, PVH-ARTICLE-0058]
limitations: ["the version published in the Store may not yet include the latest code changes (for example the three-step kit dialog): check what you see on screen", "installing from the Store was not tried on a clean Windows install for this article"]
changes: ["2026-12-16: the Microsoft Store is now the official channel; removed the 'in preparation' section"]
translation_source: {"id":"PVH-GUIDE-0001","locale":"pt-PT","sha256":"96b598930b40a2ff3c2a62729c2b6f6e0440df4c8d876a334c82e7cc381bf09f","product_version":"Estado de 2026-12-16: Desktop distribuído pela Microsoft Store (MSIX x64), sem conta nem ativação; a versão na Store pode ser anterior à do código atual"}
---

## Before installing

PocketVault Desktop is for **Windows x64** (64-bit Windows 10 or 11). The local vault works **without an account, without activation and without Internet**.

## Install from the Microsoft Store

1. Open PocketVault's Microsoft Store page from the "Microsoft Store" badge on the [official website](https://www.pocketvault.pt/en/). Do not search by name: check that the publisher is PocketVault and check the page address.
2. Choose **Get** (or **Install**). The Store signs the package and handles **updates**; PocketVault has no updater of its own and does not raise unsigned-installer warnings.
3. Open PocketVault from the Start menu.

The old installer outside the Store (beta 0.5.3, from 2026-10-22) is historical and no longer the official channel; the [release list](/en/releases/) keeps its details. For the Chrome extension and for taking your vault to another computer, see [Install PocketVault and take your vault to another computer](../getting-started/install-and-carry-your-vault.md).

## Create the vault

1. Open PocketVault on Windows. You do not need an account, activation or a licence.
2. Create a vault or open the one you already have. In a new vault, PocketVault asks for the [recovery kit](../security/recovery-kit.md) in three steps before you carry on; the [first-steps wizard](../getting-started/first-steps-wizard.md) helps you with the backup.
3. Choose a long, unique **master password** (for example several random words only you know). See [Create your first vault and save a password](../getting-started/create-your-first-vault.md).
4. Linking an account is **optional** and only serves the Cloud (sync and Web): [Link the Desktop to your Cloud account](../getting-started/link-desktop-to-cloud-account.md).

![PocketVault Desktop Open vault screen with the master password field and the Open vault button.](/media/desktop-abrir-cofre-pt-PT-1180.webp "The vault opens with the master password. Test data.")

## Updating or trying again

Before installing a new version, make sure you have a recoverable vault backup. Your data lives in `%LOCALAPPDATA%\PocketVault` and is not deleted when updating. Linking an account never replaces your master password.
