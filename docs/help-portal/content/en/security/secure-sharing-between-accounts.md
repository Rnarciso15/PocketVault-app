---
id: PVH-ARTICLE-0055
title: Secure sharing between accounts (candidate, disabled)
slug: security/secure-sharing-between-accounts
description: What direct sharing of one credential between two individual accounts is, how it was designed and why it is not yet available in the service.
category: seguranca
subcategory: conta-e-recuperacao
tags: [sharing, candidate, cryptography, accounts, not available]
keywords: [secure sharing, share credential, contact code, safety number, revoke share, ADR-0100]
synonyms: [share a password, send a credential to someone, sharing between accounts]
intent: know what sharing between accounts is, that it is disabled and how it is expected to work
type: concept
locale: en
platforms: [Windows Desktop, Web]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: docs/decisions/ADR-0100-partilha-segura-entre-contas-2026-12-03.md
    evidence: direct sharing of credentials between individual accounts; per-item keys, AEAD, wrapping with the recipient's public key, identity verification, revocation without promising to delete copies; no groups, families or teams
  - path: docs/current-status.md
    evidence: '"switch PocketVault:Sharing:Enabled off; not published" (2026-12-04)'
  - path: src/PocketVault.App/Views/SharingView.xaml
    evidence: texts of the Desktop "Partilha entre contas" page (contact code, 60-digit safety number, accept, reject, revoke, block sender)
related: [PVH-GUIDE-0009, PVH-ARTICLE-0054, PVH-ARTICLE-0052]
prerequisites: []
limitations: ["this feature is NOT available in the service: the server switch is off and nothing was published", "the design was implemented and tested only with fictitious accounts in disposable environments", "there was no external cryptographic review"]
changes: ["2026-12-05: English translation of the Portuguese article; marks the feature as a candidate"]
translation_source: {"id":"PVH-ARTICLE-0055","locale":"pt-PT","sha256":"969b25c529c1eef24d9c48ac1310a2eaf48985593f3eefed2ccab1ac2cdd9557","product_version":"candidata; interruptor PocketVault:Sharing:Enabled desligado; não publicada"}
---

> **Candidate feature — not available.** Sharing between accounts exists in the code, but it is **off by default** and **has not been published**. Today you cannot share credentials through PocketVault. This article explains what is planned, so you know what to expect and what we **never** promise.

## Summary

The idea is to share **one credential** directly and encrypted with **another individual account**. There are no groups, families, teams, organisations or collaborative editing: PocketVault has no family management and will not return to it.

## How it was designed (summary)

- Each shared item uses its **own key**; the content is encrypted with authenticated encryption.
- That key is wrapped with the **recipient's public key**. The server only carries encrypted data and cannot read the credential.
- Before you accept, the person's identity is **verified outside the application**: you ask for their **contact code** over a channel you already know and compare a **60-digit safety number**, which must be exactly the same on both sides.
- The recipient can **accept**, **reject** or **block the sender**. The person who shared can **revoke**.

## What revocation does not do

Revocation stops new access through PocketVault. It **does not delete what the person has already copied.** If you shared a password with someone, treat it as known to that person and change it when you stop trusting them.

## Status and limits

- The server has a switch (`PocketVault:Sharing:Enabled`) that is **off**. Without it the routes do not exist.
- There are technical limits to prevent abuse (for example a maximum of active shares and a maximum size per share), the same for every account ([Technical limits and quotas](../getting-started/technical-limits-and-quotas.md)).
- This page is not a commitment to a date. When the feature is switched on, this article and the version list will be updated.

## Meanwhile

To give someone access to a credential, do not send it by email or message. If you really must, use a channel you both control, share only what is needed and change the password afterwards. See [How to ask for help without sharing secrets](asking-for-help-safely.md).
