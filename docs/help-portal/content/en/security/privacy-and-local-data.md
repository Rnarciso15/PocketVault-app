---
id: PVH-ARTICLE-0032
title: Privacy and local data
slug: security/privacy-and-local-data
description: Where your data lives on the computer, what the account and the Web store, what is never sent, and how PocketVault treats cookies and the clipboard.
category: seguranca
subcategory: modelo-de-seguranca
tags: [privacy, local data, cookies, clipboard, encryption]
keywords: [where data lives, LOCALAPPDATA, data sent, cookies, clipboard]
synonyms: [my data, what is sent, vault privacy]
intent: know where the data is and what leaves the computer
type: concept
locale: en
platforms: [Windows Desktop, Web]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: AGENTS.md
    evidence: persistent paths under %LOCALAPPDATA%\PocketVault; the app never writes the Registry; never log the master password, decrypted fields, keys or clipboard
  - path: docs/security-invariants.md
    evidence: security boundaries and separation between vault and account
  - path: docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md
    evidence: the local vault sends neither vault data nor the master password
related: [PVH-GUIDE-0009]
prerequisites: []
limitations: ["conceptual description; it does not replace the privacy policy nor prove a distributed version; a compromised computer remains outside what PocketVault can protect"]
changes: ["2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0032","locale":"pt-PT","sha256":"182a4fd516f93ce765f02ae3cb8a8c7b17394244528357c35a6f4069a90cdfa7","product_version":"build não confirmada; regras do repositório de 2026-11-18"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## In short

- Your local vault is **encrypted** and stays **on your computer**.
- The **master password** is never stored or sent.
- A PocketVault account is optional: it is only for the Web and for sync.

## Where the data lives on the Desktop

Desktop data lives in your Windows profile folder, at `%LOCALAPPDATA%\PocketVault`: the vault, the settings and, in `backups`, the backups. PocketVault does not write to the Windows Registry (the installer has its own entries, managed by Windows).

## What leaves the computer

- **Local vault:** needs no account and no activation. It sends neither vault data nor the master password.
- **Web and sync** (optional, with an account): content is encrypted **on your device** before it travels. The keys are not kept on the server.
- **Import and export:** CSV files can contain readable text. Keep them carefully and delete them after importing.

## Clipboard

When you copy a password, it sits on the Windows clipboard, which other applications can read. PocketVault clears it after a while, according to the **Limpar o que copias** (clear what you copy) setting under **Segurança** (Security).

## Cookies on the site

The site and the Help Center only use what is strictly necessary. If optional settings ever appear, we only turn them on if you accept. You can change your choice under **Preferências de cookies** (cookie preferences) in the footer.

## What PocketVault cannot protect

If your computer is compromised (for example, malware watching the screen or the keyboard), no local vault protects you 100 %. Keep Windows up to date and read [How the vault protects your data](encryption-and-recovery.md).

## Asking for help without sharing secrets

Never send the vault, passwords, recovery codes or screenshots with real data. Read [How to ask for help without sharing secrets](asking-for-help-safely.md).

## To be confirmed

- The default value of **Limpar o que copias** in the distributed version.
