---
id: PVH-GUIDE-0009
title: "How the vault protects your data"
slug: security/encryption-and-recovery
description: "Encryption, key derivation, the vault master password and recovery."
category: seguranca
subcategory: modelo-de-seguranca
type: how-to
locale: en
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: docs/security-invariants.md
    evidence: Feature behaviour and scope
related: [PVH-GUIDE-0011]
translation_source: {"id":"PVH-GUIDE-0009","locale":"pt-PT","sha256":"7b28ec393f082c1b4c185080235540da0b5bc97acb8488d43de4f8adce771224","product_version":"Estado público e candidato 0.5.4 em 2026-12-01"}
---

## What encryption protects
The vault encrypts data with AES-256-GCM. The algorithm protects confidentiality and allows the app to detect changes to encrypted content. PocketVault uses Argon2id to derive a key from the vault master password. Argon2id makes guesses more expensive, but a predictable password is still a risk.

## The two passwords
The account password lets you sign in. The **vault master password** unlocks the vault on your device or in the browser. Resetting the first does not change or recover the second. In the synced vault design, the server receives encrypted vault data. Account services can process their own metadata, such as your email address. Your device and browser are part of the security boundary too.

## If you lose access
1. Check which password the app requests and check your keyboard.
2. If you lost the vault master password, identify recovery material that applies to that vault and your version.
3. If you have a backup, keep the original and test it separately. An encrypted backup requires the appropriate credentials or recovery material.
4. Without the vault master password or a valid recovery method, support cannot open the vault for you.
