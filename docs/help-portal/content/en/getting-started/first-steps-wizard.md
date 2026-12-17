---
id: PVH-ARTICLE-0029
title: First-steps wizard (6 steps)
slug: getting-started/first-steps-wizard
description: "The six steps of the Desktop \"First steps\" tutorial: protect access (recovery kit), lock and clipboard, first backup, extension, site logos and summary."
category: comecar
subcategory: primeiros-passos
tags: [wizard, first steps, recovery kit, backup, extension]
keywords: [first-run wizard, first steps, recovery kit, Skip]
synonyms: [onboarding, initial tutorial, getting started guide]
intent: know what the wizard asks, how to skip it and where to reopen it
type: how-to
locale: en
platforms: [Windows Desktop]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-16
sources:
  - path: design-system/onboarding/guide.pt-PT.json
    evidence: the six tutorial steps, the Skip the tutorial, Previous, Not now, Next and Finish buttons and the summary
  - path: src/PocketVault.App/Presentation/OnboardingViewModel.cs
    evidence: three steps (recovery kit, backup, extension), "Passo N de 3", Previous, Next and Skip; shown once and reopened from Settings
  - path: src/PocketVault.App/Views/OnboardingWindow.xaml
    evidence: '"Primeiros passos" window with the Skip, Previous and Next buttons'
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0009]
prerequisites: [a vault open on the Desktop]
limitations: ["texts were read in the code and not on an installation; the wizard never blocks use of the vault"]
changes: ["2026-12-16: six-step tutorial (lock and clipboard, site logos and summary)", "2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0029","locale":"pt-PT","sha256":"d11820a55a5004cf6464a11dc68f70de793b82986a187e565d03c911da5d3261","product_version":"estado de 2026-12-16 (ramo integracao-ux-2026-12-05); textos de design-system/onboarding/guide.pt-PT.json"}
---

> **Verification status.** Written from the application code and renders, with synthetic data. Not yet rehearsed on a clean Windows install: always check what you see on screen. The app screens are in Portuguese.

## Goal

Go through the short tutorial PocketVault shows once after the first unlock, and know where to reopen it.

## How it works

The tutorial has **six steps**. Each shows "Step N of 6" (in the app, «Passo N de 6») and the **Previous** and **Next** buttons (**Finish** at the end). **Skip the tutorial** is always available and **never blocks** use of the vault. Your choice (finished or skipped) is stored only on this computer.

![Step 2 of 6 of the Desktop tutorial, Lock and clipboard, with two time menus and the Previous and Next buttons.](/media/desktop-tutorial-passo2-pt-PT-560.webp "Step 2 of 6: the two times that protect you on a shared computer. Test data.")

## The six steps

1. **Protect access.** The recovery kit lets you get back in if you forget the master password; keep it outside this computer. The **Open Security** button takes you to **Settings › Security**. See [Vault recovery kit](../security/recovery-kit.md).
2. **Lock and clipboard.** Choose the **Automatic lock** and the **Clipboard clearing** times (shorter times protect more on a shared computer) and press **Save**.
3. **Make your first backup.** An encrypted copy protects you from a failed disk; keep it somewhere else, for example on an external disk. **Make a copy now** opens **Backups**. See [Create and restore a backup](../local-vault/create-and-restore-a-backup.md).
4. **Fill in on the browser.** The PocketVault extension fills in passwords on sites when you ask it to; installing it is optional (**See how to install** or **Not now**). It uses your account's Web vault; there is not yet a mode linked to the local vault. See [Install PocketVault and take your vault to another computer](install-and-carry-your-vault.md).
5. **Show site logos?** Optional and off until you choose: PocketVault can fetch each site's logo from the site itself, which (and your network) learns that this device contacted it. The request carries neither your username nor your password and does not go through PocketVault's servers. For now this choice is only stored.
6. **You are done.** The summary shows your choices (automatic lock, clipboard clearing and site logos). You can change them whenever you like.

## Reopen the tutorial

Go to **Settings › General** and, under **First steps**, press **Open wizard**. The tutorial starts again at step 1.

## Result and checking

When you finish or skip, the window closes and the vault stays open.

## Problems and limits

- The tutorial only appears after you unlock the vault.
- Each step says where to do the action; only **Save**, **Open Security**, **Make a copy now** and **See how to install** take you to it, without doing it for you.
- The logos choice is only stored: PocketVault does not fetch logos yet.

## What has not been rehearsed yet

- The exact texts of the window and buttons in the Store version.
