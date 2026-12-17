---
id: "PVH-ARTICLE-0006"
title: "Backup and synchronisation: what is the difference?"
slug: "local-vault/backup-and-sync"
description: "Understand why synchronising data does not replace a recoverable backup."
category: "cofre-local"
subcategory: "copias-de-seguranca"
type: "concept"
locale: "en"
platforms: []
plans: []
feature_status: "CONCEITO"
product_version: "General concepts; no promise of a feature in a distributed release"
status: "published"
reviewed: "2026-11-08"
sources: [{"path": "docs/architecture.md", "evidence": "Security boundaries and separation of responsibilities; conceptual guidance without unverified UI instructions"}]
related: ["PVH-ARTICLE-0001"]
limitations: ["Does not replace version-specific recovery instructions or availability information"]
changes: ["2026-11-08: conceptual content reviewed for the local Help candidate"]
translation_source: {"id":"PVH-ARTICLE-0006","locale":"pt-PT","sha256":"94bbf503290a5b7751b0063fc5fb248a7a7fd70121870c90eae5b3b65fabe461","product_version":"Conceitos gerais; sem promessa de funcionalidade numa versão distribuída"}
---

## A backup lets you go back

A backup preserves an earlier state of your data. To be useful, you must be able to open it with the credentials or recovery material required by the version that created it. Saving a file without checking recovery does not establish that you have a usable backup.

Keep encrypted backups in a protected location separate from the original. Do not share your master password, keys or recovery kit when asking for help.

## Sync propagates changes

Synchronisation brings devices towards the same state. An unwanted deletion or edit can also propagate. Sync and backup history therefore solve different problems.

This article explains the concepts. It does not confirm that Cloud, sync or a restore procedure is available in your installed beta. Check your release notes before following version-specific instructions.

## Before restoring

Check the source vault, date and version of the backup. Preserve your current data before replacing it. Practise first with fictional data in a separate environment and follow the procedure documented for your version. Never delete the only copy you can open.
