---
id: PVH-ARTICLE-0005
title: "Local backups: what you should know"
slug: local-vault/local-backups-explained
description: Understand what backups are for and prepare a safe test.
category: cofre-local
subcategory: copias-de-seguranca
tags: [backup, recovery, data]
keywords: [backup, restore]
synonyms: [vault backup]
intent: protect and test a local vault without exposing data
type: how-to
locale: en
platforms: [Windows Desktop]
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: docs/full-backup-design.md
    evidence: Desktop backup/restore design
  - path: src/PocketVault.App/Presentation/BackupsViewModel.cs
    evidence: operations and validation of the interface
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0009]
prerequisites: [a test vault without real data]
limitations: [visual steps and the backup destination depend on the version]
changes: ["2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0005","locale":"pt-PT","sha256":"52d81a51b231388b70bee1a53c372ac57faa1de2e1b60475e60628b67f4c584b","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Goal

Understand how to test a Desktop backup without using personal data.

## The essentials

A backup helps you recover the stored state of the vault, but it does not replace the master password. Protect the backup file the way you would protect the vault itself. If the vault includes external documents, check that your backup strategy covers the associated content too.

## A safe test

1. Create a disposable vault with made-up credentials.
2. Open the backups area and create a test backup.
3. In a disposable environment, check that the backup appears and can be validated or restored with the master password of that synthetic vault.
4. Confirm that the source vault was not replaced by mistake.

The names of the controls and the step-by-step restore are in [Create and restore a backup](create-and-restore-a-backup.md). It has not yet been rehearsed on a clean installation: do not try the restore on your main vault.
