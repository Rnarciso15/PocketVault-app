---
id: PVH-GUIDE-0005
title: "Sync devices and resolve conflicts"
slug: sync/sync-devices
description: "Understand the local vault, encrypted replica, pending changes and backups."
category: sincronizacao
subcategory: guias
type: how-to
locale: en
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: docs/decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md
    evidence: Feature behaviour and scope
related: [PVH-GUIDE-0011]
translation_source: {"id": "PVH-GUIDE-0005", "locale": "pt-PT", "sha256": "f598d8f676d03c5aa8db5c0d988442ff8407673ad4e7410d6cb2d84eab54ac05", "product_version": "Estado público e candidato 0.5.4 em 2026-12-01"}
---

## Before connecting a second device
Sync depends on your edition, version and account rights. Check that it is available on both devices. Open the vault that contains the right data first and keep a recoverable backup. Use the same account to connect the device and check the vault identity. The service transfers encrypted data. Account authentication and the local vault key are separate.

## While the network is unavailable
If the local vault is available offline, you can keep working within your version’s rights. Changes reach other devices only once upload completes. After reconnecting, open sync status and check for pending operations. Do not reinstall the app or delete a vault to clear an error.

## If there is a conflict
1. Open the conflict list and compare the local and remote versions.
2. Keep the correct version. If both changes are useful and your version offers a keep-both option, review the copies before removing duplicates.
3. Check the result on your second device. Keep a separate backup. Deletions can sync too, and sync does not replace a recoverable backup.
