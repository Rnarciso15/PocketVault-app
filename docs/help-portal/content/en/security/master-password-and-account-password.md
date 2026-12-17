---
id: PVH-ARTICLE-0004
title: "Master password and account password: what is the difference?"
slug: security/master-password-and-account-password
description: Tells the vault's local credential apart from a PocketVault account's authentication.
category: seguranca
subcategory: modelo-de-seguranca
tags: [master password, account, authentication]
keywords: [master password, account password, vault credential]
synonyms: [password principal, vault password]
intent: know which credential opens the vault and which one authenticates an account
type: concept
locale: en
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: docs/decisions/ADR-0053-autenticacao-da-conta-web-e-passkeys.md
    evidence: account identity and the later change to the password rule
  - path: docs/decisions/ADR-0056-web-hosting-auth-and-recovery.md
    evidence: the current rule of distinct passwords and recovery limits
  - path: docs/decisions/ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md
    evidence: "decision of 2026-12-02: the local vault requires no account, activation or licence"
related: [PVH-ARTICLE-0001]
prerequisites: []
limitations: []
changes: ["2026-11-24: English translation of the updated Portuguese article", "2026-12-12: reviewed against the interface texts in the code and published"]
translation_source: {"id":"PVH-ARTICLE-0004","locale":"pt-PT","sha256":"f52a63f3722b6c7fd846841f9a28bb30c445c79d7d9cf43178c88f90c92bc9cd","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

The **master password** protects the local vault and is used to open it. Authenticating a **PocketVault account** identifies a Web account or links a commercial entitlement, when that flow is available.

The two credentials have different purposes. Signing in to an account does not replace the master password and does not decrypt the vault. The approved design keeps the local unlock independent of the network.

Since the decision of 2026-12-02, the Desktop local vault **requires no account or activation**; an account is only needed for the Cloud (sync and Web) and never decrypts the vault. On the Web, the **account password** is sent to the server to identify you, and the **master password** encrypts the vault in the browser and is never sent; that is why they must be different.

If you forget the master password, support cannot reset it: only the [recovery kit](recovery-kit.md), if you prepared it beforehand. Before following instructions about accounts, MFA or recovery, check that they match the version actually distributed.
