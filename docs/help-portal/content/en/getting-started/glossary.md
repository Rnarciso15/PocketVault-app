---
id: PVH-ARTICLE-0026
title: Glossary
slug: getting-started/glossary
description: "Short definitions of the main PocketVault terms: vault, master password, account password, recovery kit, MFA, full backup, Cloud, passkey and others."
category: comecar
subcategory: primeiros-passos
tags: [glossary, terms, definitions]
keywords: [what is a vault, recovery kit, MFA, full backup, passkey, master password]
synonyms: [dictionary, terms, meaning]
intent: quickly understand the terms used in the app and in the Help Center
type: reference
locale: en
platforms: [Windows Desktop, Web]
feature_status: PARCIAL
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.App/Views/RecoveryKitView.xaml
    evidence: '"Kit de recuperação do cofre" and its explanatory text'
  - path: src/PocketVault.Web/Components/Pages/Account.razor
    evidence: Authenticator, "Recuperação do MFA" and single-use recovery codes
  - path: src/PocketVault.App/Presentation/BackupsViewModel.Presentation.cs
    evidence: '"Completo" backup and "Só a base de dados" backup'
  - path: docs/security-invariants.md
    evidence: technical definitions of master password, recovery kit and account password
  - path: docs/decisions/ADR-0100-partilha-segura-entre-contas-2026-12-03.md
    evidence: sharing terms, contact code and safety number
related: [PVH-ARTICLE-0004, PVH-GUIDE-0011]
prerequisites: []
limitations: ["definitions simplified for non-technical readers", "names follow the interface read in the code and may change"]
changes: ["2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0026","locale":"pt-PT","sha256":"448b563f6ba8901257ae1058746dd5dc0531489846b2608a41a6f69c84f2068d","product_version":"termos lidos no código e nos ADR a 2026-12-05"}
---

Alphabetical order. Each term links to the article with more detail. Interface names stay in Portuguese, as in the app.

## Authenticator
A phone app that shows a six-digit code that changes over time. It is the second factor of the Web **account**. It is not the same as the master password. See [Web vault and sync](web-and-sync.md).

## Candidate
A feature that exists in the code but is not yet available on the service, such as [sharing between accounts](../security/secure-sharing-between-accounts.md). We never treat it as available.

## Cloud
The optional set of encrypted sync and Web access, tied to an individual account. See [Link the Desktop to your Cloud account](link-desktop-to-cloud-account.md).

## Account
Your identity on the server (email, account password and second factor). It is for the Web and sync; the local vault does not need it. See [Master password and account password](../security/master-password-and-account-password.md).

## Account password
Identifies you to the server. It is sent to the server at sign-in (which stores a hash). It must differ from the master password.

## Demonstration
A Web vault page with made-up data that disappears on reload. It is for practice. See [First steps in the Web vault](first-steps-in-the-web-vault.md).

## Encrypt
Turn information into a format that is unreadable without the right key. The vault is encrypted on your device before it is stored or sent. See [How the vault protects your data](../security/encryption-and-recovery.md).

## Full backup
A backup that carries entries, notes, settings and the document files, all encrypted. Older backups, marked "Só a base de dados" (database only), do not include documents. See [Create and restore a backup](../local-vault/create-and-restore-a-backup.md).

## Master password
Opens the vault. It never leaves your device and nobody can reset it. If you lose it and have no recovery kit, the vault cannot be opened. See [Master password and account password](../security/master-password-and-account-password.md).

## Metadata
Information around the data, such as which account a vault belongs to, record types and sizes, and times. The server sees it even without reading the content. See [How the vault protects your data](../security/encryption-and-recovery.md).

## MFA (two-step verification)
A second factor besides the password. On the Web account it is a code from the Authenticator. The **recovery codes** (eight, single-use) restore access to the **account** if you lose the Authenticator, but **not** the vault. See [Passkeys and two-step verification](../security/passkeys-and-two-step-verification.md).

## Passkey
A device credential that lets you sign in to the account without typing the account password. It is optional. See [Passkeys and two-step verification](../security/passkeys-and-two-step-verification.md).

## Recovery kit
A full code, created in **Segurança** (Security), that lets you set a new password for the vault without email. Whoever holds it can recover the vault content, so keep it outside PocketVault, in safe places. It is not the same as the account recovery codes.

## SHA-256
A file's fingerprint. If the value you compute equals the published one, the file is the same. See [Install and activate PocketVault Desktop](../desktop/install-and-activate.md).

## Sync
Keeping the same encrypted copy of the vault between the Desktop and the Web. It is optional and needs an individual account. See [Web vault and sync](web-and-sync.md).

## Technical quota
A technical limit of the Cloud, equal for every account, that protects the service. See [Technical limits and quotas](technical-limits-and-quotas.md).

## Vault
The encrypted set of your entries, folders, notes and documents. On the Desktop it stays on your computer; on the Web, an encrypted copy sits on the server if you sync. See [What is PocketVault?](what-is-pocketvault.md).

## Back to the questions

[Essential answers](../faq/essential-answers.md)
