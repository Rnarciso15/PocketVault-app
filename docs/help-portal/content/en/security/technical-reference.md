---
id: PVH-ARTICLE-0057
title: "Technical reference: where data lives, what is encrypted and which limits apply"
slug: security/technical-reference
description: A technical summary for anyone wanting to know how PocketVault stores and protects data on the Desktop, the Web and the extension, and which limits and statuses apply.
category: seguranca
subcategory: modelo-de-seguranca
tags: [technical, encryption, paths, limits, architecture]
keywords: [AES-256-GCM, Argon2id, LOCALAPPDATA, pvbak-full, quotas, PKCE, Manifest V3, technical documentation]
synonyms: [technical documentation, how it works inside, technical details]
intent: get the main technical facts in a verifiable way
type: reference
locale: en
platforms: [Windows Desktop, Web]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: docs/security-invariants.md
    evidence: never store the master password or keys; AES-256-GCM and Argon2id; no Registry writes
  - path: docs/architecture.md
    evidence: Core, Application, Infrastructure and App layers; separate Web
  - path: src/PocketVault.Web.Application/Quotas/CloudTechnicalQuotas.cs
    evidence: default values of the technical quotas
  - path: docs/decisions/ADR-0100-partilha-segura-entre-contas-2026-12-03.md
    evidence: sharing between accounts, disabled by default
related: [PVH-GUIDE-0009, PVH-ARTICLE-0052, PVH-ARTICLE-0055]
prerequisites: []
limitations: ["summarises architecture decisions; it does not replace an audit or an external cryptographic review, which do not exist", "the quota values are working hypotheses"]
changes: ["2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0057","locale":"pt-PT","sha256":"cff74fbd1202805a8e3cbd79257ba74ebd64b5693edaee20c1929f3f4e70c730","product_version":"referência de 2026-12-05; não é uma garantia de segurança"}
---

## Summary

This page gathers technical facts already described in other articles, in one place. Nothing here is a promise of absolute security: the project is academic, made by one person, and **has not yet had an external review**.

## Desktop (Windows)

- **Where data lives:** in `%LOCALAPPDATA%\PocketVault`, always from the Windows profile folder. Backups live in `backups`.
- **Registry:** the application does not write to the Windows Registry.
- **Encryption:** vault content uses **AES-256-GCM** (authenticated encryption: detects tampering). The key is derived from the master password with **Argon2id**.
- **Master password:** it is never stored, logged or sent. There is no machine-bound protection: a backup opens on another computer with the master password (or the recovery kit).
- **Works without an account, without activation and without Internet.**
- **Backups:** the backup button creates a complete file (`.pvbak-full`) with the database and the document files, all encrypted.

## Web and sync (optional)

- Content is encrypted **on your device** before it is sent; the server stores encrypted data and the keys do not stay there.
- The server sees **metadata** (which account owns the vault, sizes and times), not the content.
- Linking the Desktop to the account uses the browser and **PKCE**; the account password never passes through the application ([Link the Desktop to your Cloud account](../getting-started/link-desktop-to-cloud-account.md)).
- The Web account uses a password and Authenticator, with an optional passkey ([Passkeys and two-step verification](passkeys-and-two-step-verification.md)).

## Browser extension

A Manifest V3 extension that talks to the Web vault. There is no confirmed public install channel and the Desktop-linked mode is not implemented ([Use the browser extension with the Web vault](../getting-started/browser-extension.md)).

## Cloud technical limits

The same for every account, unrelated to plans: by default 10,000 credentials, 50 MB of storage, 20 devices, 10 sessions and 60 sync requests per minute. Export is never blocked. See [Technical limits and quotas](../getting-started/technical-limits-and-quotas.md).

## What does not exist (or is not yet available)

- Plans, subscriptions, licences, paid features and family management: **do not exist**.
- Voluntary support: only an external link to Buy Me a Coffee; it unlocks nothing ([Support the project](../getting-started/support-the-project.md)).
- Secure sharing between accounts: **candidate, disabled** ([Secure sharing between accounts](secure-sharing-between-accounts.md)).
- External security review: **not done**.

## Code and licence

The planned licence is AGPL-3.0, still under evaluation; publishing the repository has not been decided. This page links to no repository because none has been announced.
